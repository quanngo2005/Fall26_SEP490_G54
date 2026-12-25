using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.CreditApproval;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public interface ICreditApprovalService
{
    Task<CreditApprovalDto> GetAsync(Guid workId, Guid userId, CancellationToken ct = default);
    Task<CreditApprovalDto> PutAsync(Guid workId, Guid userId, PutCreditApprovalRequestDto request, CancellationToken ct = default);
    Task<CreditApprovalDto> CloseAsync(Guid workId, Guid userId, CloseCreditApprovalRequestDto request, CancellationToken ct = default);
}

public sealed class CreditApprovalService(AppDbContext db, TimeProvider time, IPermissionService permissions)
    : ICreditApprovalService
{
    private const string MissingApproval = "Không tìm thấy hạn mức tín dụng đã duyệt của công việc.";

    // KPI-CALC P3D-01: same active assignee check as WorkTransactionService.ListAsync.
    public async Task<CreditApprovalDto> GetAsync(Guid workId, Guid userId, CancellationToken ct = default)
    {
        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == userId || e.Account!.Id == userId, ct);
        if (employee is null || employee.Status != EmployeeStatus.Active)
        {
            throw new UnauthorizedException("Không tìm thấy nhân viên đang hoạt động.");
        }

        var work = await LoadWorkAsync(workId, ct);
        if (work.AssigneeEmployeeId != employee.Id)
        {
            throw new ForbiddenException("Chỉ nhân viên được giao công việc mới có thể xem hạn mức tín dụng.");
        }

        var approval = await db.CreditApprovals.AsNoTracking().SingleOrDefaultAsync(a => a.WorkId == workId, ct)
            ?? throw new NotFoundException(MissingApproval);
        return ToDto(approval, await TranchesAsync(workId, ct));
    }

    public Task<CreditApprovalDto> PutAsync(
        Guid workId, Guid userId, PutCreditApprovalRequestDto request, CancellationToken ct = default) =>
        SaveAsync(workId, userId, request, default, ct);

    public Task<CreditApprovalDto> CloseAsync(
        Guid workId, Guid userId, CloseCreditApprovalRequestDto request, CancellationToken ct = default) =>
        SaveAsync(workId, userId, null, request.ClosedOn, ct);

    private async Task<CreditApprovalDto> SaveAsync(
        Guid workId, Guid userId, PutCreditApprovalRequestDto? request, DateOnly closedOn, CancellationToken ct)
    {
        // KPI-CALC P3D-02: the same lock as tranche crediting, so an edit or closure and a tranche never interleave.
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await VerifiedResultRecorder.AdvisoryLockAsync(db, $"credit_approval:{workId:N}", ct);

        var work = await LoadWorkAsync(workId, ct);
        await EnsureManagerScopeAsync(userId, work.AssigneeEmployeeId, ct);
        var approval = await db.CreditApprovals.SingleOrDefaultAsync(a => a.WorkId == workId, ct);
        if (approval?.Status == CreditApprovalStatus.Closed)
        {
            throw new BusinessRuleException(ErrorCodes.CreditDossierClosed, statusCode: StatusCodes.Status409Conflict);
        }

        var today = time.GetBusinessToday();
        var now = time.GetUtcNow();
        var tranches = await TranchesAsync(workId, ct);
        if (request is null)
        {
            if (approval is null)
            {
                throw new NotFoundException(MissingApproval);
            }

            if (closedOn == default || closedOn < approval.ApprovedOn || closedOn > today)
            {
                throw new ValidationException("Ngày kết thúc hồ sơ phải từ ngày phê duyệt đến hôm nay.");
            }

            approval.Status = CreditApprovalStatus.Closed;
            approval.ClosedOn = closedOn;
            approval.ClosedBy = userId;
        }
        else
        {
            if (!await db.WorkTypeKpis.AsNoTracking().AnyAsync(
                m => m.WorkTypeId == work.WorkTypeId && m.KpiDefinition.RequiresCreditApproval, ct))
            {
                throw new BusinessRuleException(ErrorCodes.Conflict,
                    "Công việc này không thuộc nghiệp vụ tín dụng.", StatusCodes.Status409Conflict);
            }

            if (string.IsNullOrWhiteSpace(request.DossierCode) || request.DossierCode.Trim().Length > 100 ||
                string.IsNullOrWhiteSpace(request.ConfirmationSource) || request.ConfirmationSource.Trim().Length > 100)
            {
                throw new ValidationException("Mã hồ sơ và nguồn xác nhận phải có từ 1 đến 100 ký tự.");
            }

            if (request.ApprovedOn == default || request.ApprovedOn > today)
            {
                throw new ValidationException("Ngày phê duyệt là bắt buộc và không được sau hôm nay.");
            }

            if (request.ApprovedLimit is <= 0 or >= 10_000_000_000_000_000m ||
                decimal.Round(request.ApprovedLimit, 4) != request.ApprovedLimit)
            {
                throw new ValidationException("Hạn mức phải dương, tối đa 16 chữ số phần nguyên và 4 chữ số thập phân.");
            }

            if (request.ApprovedLimit < tranches.Sum(t => t.Amount))
            {
                throw new BusinessRuleException(ErrorCodes.CreditLimitExceeded,
                    "Hạn mức được duyệt không được thấp hơn tổng số tiền đã giải ngân.", StatusCodes.Status409Conflict);
            }

            if (approval is null)
            {
                approval = new CreditApproval { Id = Guid.NewGuid(), WorkId = workId, CreatedBy = userId, CreatedAt = now };
                db.CreditApprovals.Add(approval);
            }

            approval.DossierCode = request.DossierCode.Trim();
            approval.ApprovedLimit = request.ApprovedLimit;
            approval.ApprovedOn = request.ApprovedOn;
            approval.ConfirmationSource = request.ConfirmationSource.Trim();
        }

        approval.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return ToDto(approval, tranches);
    }

    private async Task<Work> LoadWorkAsync(Guid workId, CancellationToken ct) =>
        await db.Works.AsNoTracking().SingleOrDefaultAsync(w => w.Id == workId, ct)
        ?? throw new NotFoundException("Không tìm thấy công việc.");

    private async Task EnsureManagerScopeAsync(Guid userId, Guid assigneeId, CancellationToken ct)
    {
        var grants = await permissions.GetEffectivePermissionsAsync(userId, ct);
        var level = AccessScope.LevelFor(grants, "verification", "decide");
        if (level >= AccessScope.AllLevel)
        {
            return;
        }

        var manager = await db.Accounts.AsNoTracking().Where(a => a.Id == userId)
            .Select(a => a.Employee).SingleOrDefaultAsync(ct)
            ?? throw new UnauthorizedException("Không xác định được nhân viên từ tài khoản hiện tại.");
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), ct);
        var covered = AccessScope.DepartmentsInScope(level, manager.DepartmentId, hierarchy);
        var department = await db.Employees.AsNoTracking().Where(e => e.Id == assigneeId)
            .Select(e => (Guid?)e.DepartmentId).SingleOrDefaultAsync(ct);
        if (department is null || covered is null || !covered.Contains(department.Value))
        {
            throw new ForbiddenException("Công việc nằm ngoài phạm vi phòng ban được phân quyền.");
        }
    }

    private Task<List<CreditTrancheDto>> TranchesAsync(Guid workId, CancellationToken ct) =>
        db.WorkTransactions.AsNoTracking()
            .Where(t => t.WorkId == workId && t.Status == WorkTransactionStatus.Matched && t.ImportedTransactionId != null)
            .OrderBy(t => t.ImportedTransaction!.TransactionDate).ThenBy(t => t.TransactionCode)
            .Select(t => new CreditTrancheDto(t.TransactionCode, t.ImportedTransaction!.TransactionDate, t.ImportedTransaction!.Amount))
            .ToListAsync(ct);

    private static CreditApprovalDto ToDto(CreditApproval approval, List<CreditTrancheDto> tranches)
    {
        var disbursed = tranches.Sum(t => t.Amount);
        return new(approval.WorkId, approval.DossierCode, approval.ApprovedLimit, approval.ApprovedOn,
            approval.ConfirmationSource, approval.Status, approval.ClosedOn, disbursed, approval.ApprovedLimit - disbursed, tranches);
    }
}
