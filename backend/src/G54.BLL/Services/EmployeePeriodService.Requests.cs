using System.Linq.Expressions;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Requests waiting for the branch manager (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Change requests"). Approving writes the
/// numbers only when they are still the ones the request was sent with; a request is void once its period ends.
/// </summary>
public sealed partial class EmployeePeriodService
{
    private const int RequestLimit = 300;

    public async Task<IReadOnlyList<TargetChangeRequestDto>> ListDepartmentRequestsAsync(Guid departmentId, Guid userId, CancellationToken cancellationToken)
    {
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, cancellationToken);
        return await ListRequestsAsync(r => r.DepartmentId == departmentId, cancellationToken);
    }

    public async Task<IReadOnlyList<TargetChangeRequestDto>> ListBranchRequestsAsync(Guid branchId, Guid userId, CancellationToken cancellationToken)
    {
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, branchId, cancellationToken);
        return await ListRequestsAsync(r => r.BranchId == branchId, cancellationToken);
    }

    public async Task<TargetChangeRequestDetailDto> GetRequestAsync(Guid requestId, Guid userId, CancellationToken cancellationToken)
    {
        var request = await LoadBranchRequestAsync(requestId, false, userId, cancellationToken);
        var m = await LoadAsync(request.DepartmentId, request.Year, userId, false, cancellationToken, anyStatus: true, onlyKpi: request.KpiDefinitionId);
        var dto = (await ListRequestsAsync(r => r.Id == requestId, cancellationToken)).Single();
        return new TargetChangeRequestDetailDto(dto, await BuildAdjustmentAsync(m, cancellationToken));
    }

    public async Task WithdrawRequestAsync(Guid requestId, Guid userId, CancellationToken cancellationToken)
    {
        var request = await uow.Repository<TargetChangeRequest>().Query(false)
            .Include(r => r.EvaluationPeriod)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu.");
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, request.DepartmentId, cancellationToken);
        EnsurePending(request);
        await CloseAsync(request, TargetChangeStatuses.Withdrawn, null, userId, cancellationToken);
    }

    public async Task<TargetChangeRequestDto> DecideRequestAsync(Guid requestId, bool approve, string? note, Guid userId, CancellationToken cancellationToken)
    {
        var answer = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (answer?.Length > MaxReasonLength || (!approve && answer is null))
        {
            throw new ValidationException($"Ý kiến là bắt buộc khi từ chối, tối đa {MaxReasonLength} ký tự.");
        }

        var request = await LoadBranchRequestAsync(requestId, true, userId, cancellationToken);
        EnsurePending(request);
        if (request.CreatedBy == userId)
        {
            throw new ForbiddenException("Không tự duyệt yêu cầu của chính mình.");
        }

        if (approve)
        {
            await ApproveAsync(request, answer, userId, cancellationToken);
        }
        else
        {
            await CloseAsync(request, TargetChangeStatuses.Rejected, answer, userId, cancellationToken);
        }

        await TellRequesterAsync(request, approve, answer, cancellationToken);
        return (await ListRequestsAsync(r => r.Id == requestId, cancellationToken)).Single();
    }

    // ---------------------------------------------------------------- answering

    private async Task ApproveAsync(TargetChangeRequest request, string? note, Guid userId, CancellationToken cancellationToken)
    {
        var m = await LoadAsync(request.DepartmentId, request.Year, userId, true, cancellationToken, anyStatus: true, onlyKpi: request.KpiDefinitionId);
        var secondary = await LoadSecondaryTargetsAsync(m, true, cancellationToken);
        var scope = request.Kind == TargetChangeKinds.Month
            ? PeriodScope.Month(m.Months.FindIndex(p => p.Id == request.EvaluationPeriodId))
            : PeriodScope.Quarter(m.Quarters.FindIndex(p => p.Id == request.EvaluationPeriodId));
        var deptYear = m.DeptYears.SingleOrDefault();
        var lines = request.Lines.Select(l => new ChangeLine(l.EmployeeId, l.OldValue, l.NewValue)).ToList();
        if (deptYear is null || lines.Any(l => CurrentOf(m, secondary, request.Kind, deptYear, scope, l.Employee) != l.From))
        {
            throw new ConflictException(
                "Chỉ tiêu đã thay đổi sau khi gửi yêu cầu. Từ chối để Trưởng phòng gửi lại theo số mới.", ErrorCodes.TargetInvalidState);
        }

        // whoever takes more may have left since
        CheckLines(m, request.Kind, deptYear.KpiDefinition, scope, lines);
        var change = new KpiChange(request.Kind, deptYear, scope, lines);
        var now = clock.GetUtcNow();
        var employees = await uow.ExecuteInTransactionAsync(async ct =>
        {
            var numbers = await ApplyChangeAsync(m, secondary, change, request.Reason, now, ct);
            var whose = await RecordChangesAsync(m, scope, request.Reason, numbers, userId, now, ct);
            await CloseAsync(request, TargetChangeStatuses.Approved, note, userId, ct);
            return whose;
        }, cancellationToken);
        await TellEmployeesAsync(employees, PeriodText(m, scope), request.Reason, cancellationToken);
    }

    private async Task CloseAsync(TargetChangeRequest request, string status, string? note, Guid userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        request.Status = status;
        request.DecidedBy = userId;
        request.DecidedAt = now;
        request.DecisionNote = note;
        request.UpdatedAt = now;
        request.UpdatedBy = userId;
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Yêu cầu vừa được xử lý ở nơi khác. Tải lại danh sách.", ErrorCodes.TargetInvalidState);
        }
    }

    private void EnsurePending(TargetChangeRequest request)
    {
        switch (StatusOf(request))
        {
            case TargetChangeStatuses.Pending:
                return;
            case TargetChangeStatuses.Expired:
                throw new ConflictException($"{request.EvaluationPeriod.Name} đã kết thúc hoặc đã khoá: yêu cầu hết hiệu lực.", ErrorCodes.PeriodLocked);
            default:
                throw new ConflictException("Yêu cầu đã được xử lý.", ErrorCodes.TargetInvalidState);
        }
    }

    /// <summary>A pending request is void once its period ended or was locked.</summary>
    private string StatusOf(TargetChangeRequest request) =>
        request.Status == TargetChangeStatuses.Pending
        && (request.EvaluationPeriod.Status != PeriodStatus.Open || request.EvaluationPeriod.EndDate < DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime))
            ? TargetChangeStatuses.Expired
            : request.Status;

    /// <summary>A request for a branch manager: a department manager cannot see the branch, so cannot answer.</summary>
    private async Task<TargetChangeRequest> LoadBranchRequestAsync(Guid requestId, bool tracked, Guid userId, CancellationToken ct)
    {
        var query = uow.Repository<TargetChangeRequest>().Query(false);
        var request = await (tracked ? query : query.AsNoTracking())
            .Include(r => r.EvaluationPeriod)
            .Include(r => r.KpiDefinition)
            .Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new NotFoundException("Không tìm thấy yêu cầu.");
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, request.BranchId, ct);
        return request;
    }

    private async Task TellRequesterAsync(TargetChangeRequest request, bool approved, string? note, CancellationToken ct)
    {
        var requester = await uow.Repository<Account>().Query(false).AsNoTracking()
            .Where(a => a.Id == request.CreatedBy).Select(a => (Guid?)a.EmployeeId).FirstOrDefaultAsync(ct);
        if (requester is { } employeeId)
        {
            await notifier.TryPublishAsync(
                [new NotificationDraft(
                    employeeId, NotificationType.TargetChangeDecided,
                    approved ? "Yêu cầu điều chỉnh chỉ tiêu đã được duyệt" : "Yêu cầu điều chỉnh chỉ tiêu bị từ chối",
                    $"{KindText(request.Kind)}: {request.KpiDefinition.Name}, {PeriodText(request.EvaluationPeriod.Name)}.{(note is null ? string.Empty : $" {note}")}",
                    NotificationSeverity.Important, NotificationRelatedType.Target, request.DepartmentId)],
                ct);
        }
    }

    private static TargetChangeRequest NewRequest(
        PeriodModel m, KpiChange change, string reasonType, string reason, Guid userId, DateTimeOffset now) => new()
        {
            BranchId = m.Department.ParentDepartmentId ?? throw new ConflictException("Phòng chưa thuộc chi nhánh nào.", ErrorCodes.TargetInvalidState),
            DepartmentId = m.Department.Id,
            Year = m.Year,
            Kind = change.Kind,
            KpiDefinitionId = change.Kpi.Id,
            EvaluationPeriodId = m.PeriodOf(change.Scope).Id,
            ReasonType = reasonType,
            Reason = reason,
            CreatedAt = now,
            CreatedBy = userId,
            Lines = change.Lines.Select(l => new TargetChangeRequestLine { EmployeeId = l.Employee, OldValue = l.From, NewValue = l.To }).ToList(),
        };

    // ---------------------------------------------------------------- listing

    /// <summary>The latest requests, newest first.</summary>
    private async Task<List<TargetChangeRequestDto>> ListRequestsAsync(Expression<Func<TargetChangeRequest, bool>> filter, CancellationToken ct)
    {
        var rows = await uow.Repository<TargetChangeRequest>().Query(false).AsNoTracking().AsSplitQuery()
            .Where(filter)
            .Include(r => r.Department)
            .Include(r => r.KpiDefinition)
            .Include(r => r.EvaluationPeriod)
            .Include(r => r.Lines).ThenInclude(l => l.Employee)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Take(RequestLimit)
            .ToListAsync(ct);
        var accounts = rows.SelectMany(r => new[] { r.CreatedBy, r.DecidedBy }).OfType<Guid>().Distinct().ToList();
        var names = await uow.Repository<Account>().Query(false).AsNoTracking()
            .Where(a => accounts.Contains(a.Id))
            .Select(a => new { a.Id, a.Employee.FullName })
            .ToDictionaryAsync(a => a.Id, a => a.FullName, ct);
        string? NameOf(Guid? account) => account is { } id ? names.GetValueOrDefault(id) : null;

        return rows.Select(r => new TargetChangeRequestDto(
            r.Id, r.DepartmentId, r.Department.Name, r.Year, r.Kind,
            r.Kind == TargetChangeKinds.Month ? $"M{r.EvaluationPeriod.StartDate.Month}" : $"Q{((r.EvaluationPeriod.StartDate.Month - 1) / 3) + 1}",
            r.KpiDefinitionId, r.KpiDefinition.Code, r.KpiDefinition.Name, r.KpiDefinition.Unit, r.KpiDefinition.Direction.ToEnumString(),
            StatusOf(r), r.ReasonType, r.Reason, NameOf(r.CreatedBy), r.CreatedAt, NameOf(r.DecidedBy), r.DecidedAt, r.DecisionNote,
            r.Lines.OrderBy(l => l.Employee.EmployeeCode)
                .Select(l => new TargetChangeRequestLineDto(l.EmployeeId, l.Employee.EmployeeCode, l.Employee.FullName, l.OldValue, l.NewValue)).ToList()))
            .ToList();
    }
}
