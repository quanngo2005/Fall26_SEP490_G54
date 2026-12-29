using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Handover;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace G54.BLL.Services;

/// <summary>
/// Handover requests. A request whose amount is above <c>SystemParameters:HandoverAmountThreshold</c> (SCR-ADM-04) (BR-01) is rejected.
/// </summary>
public sealed partial class HandoverService(
    AppDbContext db,
    IPermissionService permissions,
    INotifier notifier,
    IEmployeePeriodService targets,
    IOptions<SystemParametersOptions> parameters,
    ILogger<HandoverService> logger,
    TimeProvider time) : IHandoverService
{
    private const int MaxReasonLength = 2000;

    /// <summary>Referrer share when none is set: the recipient receives 100%.</summary>
    private const decimal DefaultReferrerSharePercent = 0m;

    private static readonly Action<ILogger, Guid, Guid, Guid, Guid, Exception?> LogHandoverRequested =
        LoggerMessage.Define<Guid, Guid, Guid, Guid>(
            LogLevel.Information,
            new EventId(3, "HandoverRequested"),
            "Handover audit: Action=REQUEST, HandoverId={HandoverId}, WorkId={WorkId}, FromEmployeeId={FromEmployeeId}, ToEmployeeId={ToEmployeeId}");

    private static readonly Action<ILogger, Guid, int, int, Exception?> LogTargetsMoved =
        LoggerMessage.Define<Guid, int, int>(
            LogLevel.Information,
            new EventId(1, "HandoverTargetsMoved"),
            "Handover audit: Action=MOVE_TARGETS, HandoverId={HandoverId}, MovedKpiMonths={MovedKpiMonths}, RequestedKpiMonths={RequestedKpiMonths}");

    private static readonly Action<ILogger, Guid, DateOnly, Exception?> LogTargetsKept =
        LoggerMessage.Define<Guid, DateOnly>(
            LogLevel.Warning,
            new EventId(4, "HandoverTargetsKept"),
            "Handover audit: Action=KEEP_TARGETS, HandoverId={HandoverId}, Month={Month}");

    private static readonly Action<ILogger, string, Guid, Guid, Guid, Guid, Exception?> LogHandoverDecided =
        LoggerMessage.Define<string, Guid, Guid, Guid, Guid>(
            LogLevel.Information,
            new EventId(2, "HandoverDecided"),
            "Handover audit: Action={Action}, HandoverId={HandoverId}, WorkId={WorkId}, FromEmployeeId={FromEmployeeId}, ToEmployeeId={ToEmployeeId}");

    public async Task<HandoverDetailDto> CreateHandoverAsync(
        Guid workId,
        Guid userId,
        CreateHandoverRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var caller = await ResolveCallerAsync(userId, cancellationToken);
        var input = Validate(request);
        var isManager = await HasSetSharePermissionAsync(caller, cancellationToken);
        if (request.ReferrerSharePercent is not null && !isManager)
        {
            throw new ForbiddenException("Chỉ quản lý hoặc quản trị viên mới được đặt tỷ lệ chia điểm cho người giới thiệu.");
        }

        var work = await db.Works
            .FirstOrDefaultAsync(w => w.Id == workId, cancellationToken)
            ?? throw new NotFoundException("Công việc", workId);

        // The assignee asks and their direct manager settles it (approve, reassign or reject); the recipient has no say.
        // The direct manager may also transfer the work outright, which is accepted at once.
        var transfer = work.AssigneeEmployeeId != caller.Id;
        var from = caller;
        if (transfer)
        {
            var assignee = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => e.Id == work.AssigneeEmployeeId, cancellationToken)
                ?? throw new NotFoundException("Nhân viên được giao công việc", work.AssigneeEmployeeId);
            if (assignee.ManagerId != caller.Id || !isManager)
            {
                throw new ForbiddenException("Chỉ người đang được giao công việc hoặc quản lý trực tiếp của họ mới có quyền bàn giao công việc.");
            }

            from = assignee;
        }

        var leadStatus = await CampaignLeadWork.LeadStatusAsync(db.CampaignCustomers, work.Id, cancellationToken);
        if (leadStatus is not null)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignWorkLocked, statusCode: StatusCodes.Status409Conflict);
        }

        if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Handover, out var handedOverStatus))
        {
            throw new ConflictException(
                $"Không thể bàn giao công việc đang ở trạng thái {work.Status.ToEnumString()}.",
                ErrorCodes.WorkInvalidState);
        }

        var threshold = parameters.Value.HandoverAmountThreshold;
        if (input.Amount > threshold)
        {
            throw new BusinessRuleException(
                ErrorCodes.HandoverAmountExceedsThreshold,
                $"{ErrorCodes.GetDefaultMessage(ErrorCodes.HandoverAmountExceedsThreshold)} Ngưỡng hiện tại: {threshold:0.##}.",
                StatusCodes.Status422UnprocessableEntity);
        }

        if (input.ToEmployeeId == work.AssigneeEmployeeId)
        {
            throw new ValidationException("Không thể bàn giao công việc cho người đang phụ trách nó.");
        }

        var recipient = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == input.ToEmployeeId, cancellationToken)
            ?? throw new NotFoundException("Nhân viên nhận bàn giao", input.ToEmployeeId);
        if (recipient.Status != EmployeeStatus.Active)
        {
            throw new ValidationException("Nhân viên nhận bàn giao không còn hoạt động.");
        }

        var hasPending = await db.TaskHandovers.AnyAsync(
            h => h.WorkId == workId && h.Status == HandoverStatus.Pending,
            cancellationToken);
        if (hasPending)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.HandoverAlreadyPending),
                ErrorCodes.HandoverAlreadyPending);
        }

        var now = time.GetUtcNow();
        var handover = new TaskHandover
        {
            Id = Guid.NewGuid(),
            WorkId = workId,
            FromEmployeeId = from.Id,
            ToEmployeeId = recipient.Id,
            Reason = input.Reason,
            ReferrerSharePercent = input.ReferrerSharePercent,
            Status = transfer ? HandoverStatus.Accepted : HandoverStatus.Pending,
            HandoverAt = now,
            AcceptedAt = transfer ? now : null,
            ApprovedBy = transfer ? caller.Id : null,
            UpdatedAt = now,
        };
        db.TaskHandovers.Add(handover);
        if (transfer)
        {
            MoveWork(handover, work, handedOverStatus, caller.Id, now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent request created the pending handover between the check above and this insert.
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.HandoverAlreadyPending),
                ErrorCodes.HandoverAlreadyPending);
        }

        if (transfer)
        {
            LogHandoverDecided(logger, "TRANSFER", handover.Id, workId, from.Id, recipient.Id, null);
            await notifier.TryPublishAsync(AutomaticNotifications.HandoverDecided(handover, work, from, recipient, caller.Id), cancellationToken);
            return Map(handover, work, from, recipient) with { Targets = await MoveTargetsAsync(handover, work, from, caller) };
        }
        else
        {
            LogHandoverRequested(logger, handover.Id, workId, from.Id, recipient.Id, null);
            await notifier.TryPublishAsync(AutomaticNotifications.HandoverRequested(handover, work, from, recipient), cancellationToken);
        }

        return Map(handover, work, from, recipient);
    }

    /// <summary>The work is the recipient's from now on and becomes HANDED_OVER.</summary>
    private static void MoveWork(TaskHandover handover, Work work, WorkStatus nextStatus, Guid decidedBy, DateTimeOffset now)
    {
        handover.Status = HandoverStatus.Accepted;
        handover.AcceptedAt = now;
        handover.ApprovedBy = decidedBy;
        handover.UpdatedAt = now;
        work.AssigneeEmployeeId = handover.ToEmployeeId;
        work.Status = nextStatus;
        work.UpdatedAt = now;
    }

    /// <summary>
    /// The expected result of the work (<see cref="Work.TargetValue"/>) goes with it, from the giver's target of this month
    /// and the next to the recipient's, for every SUM KPI its type has then. The work has changed hands already: a target
    /// that cannot follow stays where it is, and a caller who closes the page does not stop the rest.
    /// </summary>
    private async Task<EmployeeChangesResultDto> MoveTargetsAsync(TaskHandover handover, Work work, Employee giver, Employee caller)
    {
        var cancellationToken = CancellationToken.None;
        var (applied, requested) = (new List<string>(), new List<string>());
        if (work.TargetValue is not > 0 || work.WorkTypeId is null || caller.Account is null)
        {
            return new EmployeeChangesResultDto(applied, requested);
        }

        var type = await db.WorkTypes.AsNoTracking()
            .Include(w => w.WorkTypeKpis).ThenInclude(k => k.KpiDefinition)
            .FirstOrDefaultAsync(w => w.Id == work.WorkTypeId, cancellationToken);
        var department = DepartmentHandover.UnitOf(await DepartmentHierarchy.LoadAsync(db.Departments, cancellationToken), giver.DepartmentId);
        var today = time.GetBusinessToday();
        foreach (var date in new[] { today, new DateOnly(today.Year, today.Month, 1).AddMonths(1) })
        {
            var kpis = (type?.WorkTypeKpis.Select(k => k.KpiDefinitionId).Distinct() ?? [])
                .Where(id => VerifiedResultRecorder.SelectInEffectMapping(type, date, id) is not null)
                .ToList();
            if (kpis.Count == 0)
            {
                continue;
            }

            try
            {
                var result = await targets.MoveWithWorkAsync(
                    new WorkTargetMove(department, date, giver.Id, handover.ToEmployeeId, kpis, work.TargetValue.Value, $"Bàn giao công việc {work.Code}"),
                    caller.Account.Id, cancellationToken);
                applied.AddRange(result.Applied);
                requested.AddRange(result.Requested);
            }
            catch (Exception ex) when (ex is AppException or DbUpdateException)
            {
                // nothing half-changed may be saved with what comes next
                db.ChangeTracker.Clear();
                LogTargetsKept(logger, handover.Id, date, ex);
            }
        }

        LogTargetsMoved(logger, handover.Id, applied.Count, requested.Count, null);
        return new EmployeeChangesResultDto(applied.Distinct().ToList(), requested.Distinct().ToList());
    }

    private async Task SaveDecisionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request decided this handover first.
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.HandoverNotPending),
                ErrorCodes.HandoverNotPending);
        }
    }

    private static HandoverDetailDto Map(TaskHandover handover, Work work, Employee from, Employee to) => new(
        handover.Id,
        work.Id,
        work.Code,
        work.Title,
        from.Id,
        from.FullName,
        to.Id,
        to.FullName,
        handover.Reason,
        handover.ReferrerSharePercent,
        handover.Status.ToEnumString(),
        handover.HandoverAt,
        handover.AcceptedAt,
        handover.UpdatedAt);

    private static ValidInput Validate(CreateHandoverRequestDto request)
    {
        var errors = new List<string>();

        if (request.ToEmployeeId is null || request.ToEmployeeId == Guid.Empty)
        {
            errors.Add("Người nhận là bắt buộc.");
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            errors.Add("Lí do là bắt buộc.");
        }
        else if (reason.Length > MaxReasonLength)
        {
            errors.Add($"Lí do tối đa {MaxReasonLength} ký tự.");
        }

        if (request.Amount is null)
        {
            errors.Add("Số lượng là bắt buộc.");
        }
        else if (request.Amount < 0)
        {
            errors.Add("Số lượng không được âm.");
        }

        var share = request.ReferrerSharePercent ?? DefaultReferrerSharePercent;
        if (share is < 0 or > 100)
        {
            errors.Add("Phần trăm điểm chia sẻ phải nằm trong khoảng 0-100.");
        }

        if (errors.Count > 0)
        {
            throw new ValidationException(errors);
        }

        return new ValidInput(request.ToEmployeeId!.Value, reason!, request.Amount!.Value, share);
    }

    /// <summary>Manager/Admin (<c>handover:set_share</c>): may choose the referrer share and transfer a subordinate's work.</summary>
    private async Task<bool> HasSetSharePermissionAsync(Employee caller, CancellationToken cancellationToken)
        => caller.Account is not null
            && await permissions.HasPermissionAsync(caller.Account.Id, "handover", "set_share", PermissionScopes.Own, cancellationToken);

    public async Task<IReadOnlyList<HandoverRecipientDto>> GetRecipientsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(userId, cancellationToken);
        return await db.Employees.AsNoTracking()
            .Where(e => e.DepartmentId == caller.DepartmentId
                && e.Id != caller.Id
                && e.Status == EmployeeStatus.Active)
            .OrderBy(e => e.FullName)
            .Select(e => new HandoverRecipientDto(e.Id, e.EmployeeCode, e.FullName, e.JobPosition.Title))
            .ToListAsync(cancellationToken);
    }

    private async Task<Employee> ResolveCallerAsync(Guid userId, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.AsNoTracking()
            .Include(e => e.Account)
            .FirstOrDefaultAsync(e => e.Id == userId || (e.Account != null && e.Account.Id == userId), cancellationToken);

        if (employee is null || employee.Status != EmployeeStatus.Active)
        {
            throw new UnauthorizedException("Không tìm thấy thông tin nhân viên hợp lệ hoặc tài khoản đã bị khóa.");
        }

        return employee;
    }

    private sealed record ValidInput(Guid ToEmployeeId, string Reason, decimal Amount, decimal ReferrerSharePercent);
}
