using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TransactionReview;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class TransactionReviewService(
    AppDbContext db,
    TimeProvider time,
    IPermissionService permissions,
    IWorkTransactionService workTransactions) : ITransactionReviewService
{
    private const string ActionCredit = "CREDIT";
    private const string ActionDismiss = "DISMISS";
    private const int MaxNoteLength = 500;
    private const int MaxPageSize = 100;

    public async Task<PagedResult<TransactionReviewDto>> ListAsync(
        Guid accountId, TransactionReviewFilterDto filter, CancellationToken ct = default)
    {
        var status = OneOf(filter.Status, "status", TransactionReviewStatus.Waiting, TransactionReviewStatus.Credited, TransactionReviewStatus.Dismissed)
            ?? TransactionReviewStatus.Waiting;
        var reason = OneOf(filter.Reason, "reason", TransactionReviewReason.LockedPeriod, TransactionReviewReason.FinalEvaluation,
            TransactionReviewReason.WorkClosed, TransactionReviewReason.EmployeeMismatch);
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, MaxPageSize);
        var (_, inScope, hierarchy) = await ResolveScopeAsync(accountId, ct);

        var query = Reviews().Where(r => r.Row.ReviewStatus == status);
        if (reason is not null)
        {
            query = query.Where(r => r.Row.ReviewReason == reason);
        }

        if (inScope is not null)
        {
            query = query.Where(r => inScope.Contains(r.Row.Employee.DepartmentId)
                && (r.Code == null || inScope.Contains(r.Code.Work.AssigneeEmployee.DepartmentId)));
        }

        if (filter.DepartmentId is { } departmentId)
        {
            if (!hierarchy.Nodes.ContainsKey(departmentId))
            {
                throw new NotFoundException("Phòng ban", departmentId);
            }

            if (inScope is not null && !inScope.Contains(departmentId))
            {
                throw OutOfScope();
            }

            var subtree = hierarchy.Subtree(departmentId);
            query = query.Where(r => subtree.Contains(r.Row.Employee.DepartmentId)
                || (r.Code != null && subtree.Contains(r.Code.Work.AssigneeEmployee.DepartmentId)));
        }

        var total = await query.CountAsync(ct);
        var offset = (long)(page - 1) * pageSize;
        var items = offset >= total
            ? []
            : await ToDtosAsync(
                query.OrderBy(r => r.Row.TransactionDate).ThenBy(r => r.Row.TransactionCode).Skip((int)offset).Take(pageSize), ct);
        return new PagedResult<TransactionReviewDto>(items, total, page, pageSize);
    }

    public async Task<TransactionReviewDto> ResolveAsync(
        Guid importedTransactionId, Guid accountId, ResolveTransactionReviewDto request, CancellationToken ct = default)
    {
        var action = OneOf(request.Action, "action", ActionCredit, ActionDismiss)
            ?? throw new ValidationException($"action must be {ActionCredit} or {ActionDismiss}.");
        var note = request.Note?.Trim();
        if (note is null or { Length: 0 or > MaxNoteLength })
        {
            throw new ValidationException($"note is required, at most {MaxNoteLength} characters.");
        }

        var (callerId, inScope, _) = await ResolveScopeAsync(accountId, ct);

        // Work row before Core row, the order the reconcile takes them in. The row is read after both locks, so of two
        // managers resolving it at once the second one sees it resolved.
        await using var transaction = await RowLock.BeginAsync(
            db,
            $"""
            SELECT 1 FROM work WHERE id IN (
                SELECT t.work_id FROM work_transaction t
                JOIN imported_transaction i ON upper(i.transaction_code) = upper(t.transaction_code)
                WHERE i.id = {importedTransactionId}) FOR UPDATE
            """,
            ct);
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM imported_transaction WHERE id = {importedTransactionId} FOR UPDATE", ct);
        }

        var review = await Reviews().Where(r => r.Row.Id == importedTransactionId)
            .Select(r => new
            {
                r.Row,
                r.Code,
                CoreDepartmentId = r.Row.Employee.DepartmentId,
                AssigneeId = r.Code == null ? (Guid?)null : r.Code.Work.AssigneeEmployeeId,
                AssigneeDepartmentId = r.Code == null ? (Guid?)null : r.Code.Work.AssigneeEmployee.DepartmentId,
            })
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Giao dịch cần kiểm tra", importedTransactionId);
        if (inScope is not null
            && (!inScope.Contains(review.CoreDepartmentId)
                || (review.AssigneeDepartmentId is { } assigneeDepartmentId && !inScope.Contains(assigneeDepartmentId))))
        {
            throw OutOfScope();
        }

        if (callerId == review.Row.EmployeeId || callerId == review.AssigneeId || callerId == request.EmployeeId)
        {
            throw new ForbiddenException("Bạn không thể tự xử lý giao dịch của chính mình.");
        }

        if (review.Row.ReviewStatus != TransactionReviewStatus.Waiting)
        {
            throw new BusinessRuleException(ErrorCodes.TransactionReviewResolved, statusCode: StatusCodes.Status409Conflict);
        }

        var now = time.GetUtcNow();
        if (action == ActionCredit)
        {
            if (request.EmployeeId is not { } beneficiaryId || (beneficiaryId != review.Row.EmployeeId && beneficiaryId != review.AssigneeId))
            {
                throw new ValidationException("employeeId must be the Core employee or the assignee of the work.");
            }

            if (review.Row.ReviewReason is TransactionReviewReason.LockedPeriod or TransactionReviewReason.FinalEvaluation || review.Code is null)
            {
                throw new BusinessRuleException(ErrorCodes.PeriodLocked, statusCode: StatusCodes.Status409Conflict);
            }

            await workTransactions.CreditReviewedAsync(review.Code, review.Row, beneficiaryId, ct);
            review.Row.ReviewStatus = TransactionReviewStatus.Credited;
        }
        else
        {
            review.Row.ReviewStatus = TransactionReviewStatus.Dismissed;
            if (review.Code is not null)
            {
                review.Code.Status = WorkTransactionStatus.NotMatched;
                review.Code.Reason = WorkTransactionService.ReasonReviewDismissed;
                review.Code.UpdatedAt = now;
            }
        }

        review.Row.ResolvedBy = callerId;
        review.Row.ResolvedAt = now;
        review.Row.ResolutionNote = note;
        await db.SaveChangesAsync(ct);
        var result = (await ToDtosAsync(Reviews().Where(r => r.Row.Id == importedTransactionId), ct))[0];
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return result;
    }

    // Core rows that have, or had, a review, each with the work code claiming it.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    private IQueryable<Review> Reviews() =>
        from row in db.ImportedTransactions
        where row.ReviewStatus != null
        join code in db.WorkTransactions on row.TransactionCode.ToUpper() equals code.TransactionCode.ToUpper() into codes
        from code in codes.DefaultIfEmpty()
        select new Review { Row = row, Code = code };

    private async Task<List<TransactionReviewDto>> ToDtosAsync(IQueryable<Review> page, CancellationToken ct)
    {
        var rows = await page.AsNoTracking().Select(r => new
        {
            r.Row,
            CoreEmployee = new ReviewEmployeeDto(r.Row.EmployeeId, r.Row.Employee.EmployeeCode, r.Row.Employee.FullName),
            Work = r.Code == null ? null : new ReviewWorkDto(
                r.Code.WorkId,
                r.Code.Work.Code,
                new ReviewEmployeeDto(r.Code.Work.AssigneeEmployeeId, r.Code.Work.AssigneeEmployee.EmployeeCode, r.Code.Work.AssigneeEmployee.FullName)),
            ResolvedByName = r.Row.ResolvedByNavigation == null ? null : r.Row.ResolvedByNavigation.FullName,
        }).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var from = rows.Min(r => r.Row.TransactionDate);
        var to = rows.Max(r => r.Row.TransactionDate);
        var periods = await db.EvaluationPeriods.AsNoTracking()
            .Where(p => p.StartDate <= to && p.EndDate >= from && p.PeriodType != PeriodType.Day && p.PeriodType != PeriodType.Week)
            .ToListAsync(ct);
        return rows.Select(r =>
        {
            // The locked period is the one that explains the review; otherwise the shortest one, the month.
            var period = periods.Where(p => p.StartDate <= r.Row.TransactionDate && p.EndDate >= r.Row.TransactionDate)
                .OrderByDescending(IsLocked)
                .ThenBy(p => p.EndDate.DayNumber - p.StartDate.DayNumber)
                .FirstOrDefault();
            return new TransactionReviewDto(
                r.Row.Id,
                r.Row.TransactionCode,
                r.Row.TransactionDate,
                r.Row.Amount,
                r.Row.ProductCode,
                r.Row.CustomerCode,
                r.CoreEmployee,
                r.Work,
                period is null ? null : new ReviewPeriodDto(period.Id, period.Name, period.Status.ToEnumString()),
                r.Row.ReviewReason!,
                r.Row.ReviewStatus!,
                r.Row.ReviewStatus == TransactionReviewStatus.Waiting
                    && r.Row.ReviewReason is TransactionReviewReason.WorkClosed or TransactionReviewReason.EmployeeMismatch
                    && (period is null || !IsLocked(period)),
                r.ResolvedByName,
                r.Row.ResolvedAt,
                r.Row.ResolutionNote);
        }).ToList();

        static bool IsLocked(EvaluationPeriod period) => period.Status is PeriodStatus.Locked or PeriodStatus.Closed;
    }

    /// <summary>The caller's employee and the departments their <c>verification:decide</c> covers (null = every department).</summary>
    private async Task<(Guid EmployeeId, HashSet<Guid>? InScope, DepartmentHierarchy Hierarchy)> ResolveScopeAsync(Guid accountId, CancellationToken ct)
    {
        var caller = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => new { a.EmployeeId, a.Employee.DepartmentId })
            .FirstOrDefaultAsync(ct)
            ?? throw new UnauthorizedException("Không xác định được nhân sự từ tài khoản hiện tại.");
        var level = AccessScope.LevelFor(await permissions.GetEffectivePermissionsAsync(accountId, ct), "verification", "decide");
        if (level < AccessScope.DeptLevel)
        {
            throw OutOfScope();
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), ct);
        return (caller.EmployeeId, AccessScope.DepartmentsInScope(level, caller.DepartmentId, hierarchy), hierarchy);
    }

    private static string? OneOf(string? value, string field, params string[] allowed)
    {
        var normalized = value?.Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(normalized) ? null
            : allowed.Contains(normalized) ? normalized
            : throw new ValidationException($"{field} must be one of {string.Join(", ", allowed)}.");
    }

    private static ForbiddenException OutOfScope() => new("Giao dịch nằm ngoài phạm vi phòng ban bạn được duyệt.");

    private sealed class Review
    {
        public ImportedTransaction Row { get; init; } = null!;
        public WorkTransaction? Code { get; init; }
    }
}
