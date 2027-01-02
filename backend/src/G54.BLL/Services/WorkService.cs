using System.Security.Cryptography;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Work;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed partial class WorkService(
    AppDbContext db,
    IUnitOfWork unitOfWork,
    ILogger<WorkService> logger,
    TimeProvider time,
    IPermissionService permissions,
    INotifier notifier,
    IOptions<SystemParametersOptions> parameters) : IWorkService
{
    private const int MaxStatusReasonLength = 500;

    private static readonly string[] ManualTargetNames =
        [WorkStatus.InProgress.ToEnumString(), WorkStatus.Done.ToEnumString(), WorkStatus.Cancelled.ToEnumString()];

    private static readonly Action<ILogger, string, Guid, Exception?> LogWorkCreated =
        LoggerMessage.Define<string, Guid>(LogLevel.Information, new EventId(1, "WorkCreated"), "Created work {WorkCode} for assignee {AssigneeId}");

    private static readonly Action<ILogger, string, Guid, WorkStatus, WorkStatus, Guid?, Exception?> LogWorkStatusChanged =
        LoggerMessage.Define<string, Guid, WorkStatus, WorkStatus, Guid?>(
            LogLevel.Information,
            new EventId(2, "WorkStatusChanged"),
            "Work {WorkCode} ({WorkId}) changed status {FromStatus} -> {ToStatus} by {ActorId}");

    public async Task<WorkDetailDto> CreateWorkAsync(
        CreateWorkRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length < 5 || request.Title.Trim().Length > 255)
        {
            throw new ValidationException("Tiêu đề công việc là bắt buộc và phải từ 5 đến 255 ký tự.");
        }

        var startDate = request.PlannedStartDate ?? time.GetBusinessToday();
        if (request.PlannedEndDate.HasValue && request.PlannedEndDate.Value < startDate)
        {
            throw new ValidationException("Hạn hoàn thành công việc không được nhỏ hơn ngày bắt đầu.");
        }

        if (request.EstimatedHours.HasValue && request.EstimatedHours.Value < 0)
        {
            throw new ValidationException("Số giờ dự kiến không được âm.");
        }

        var checklistTitles = NormalizeChecklistTitles(request.ChecklistItems);
        var customerName = NormalizeOptional(request.CustomerName, 200, "Tên khách hàng");
        var customerCif = NormalizeOptional(request.CustomerCif, 50, "Mã CIF");

        var customerPhone = CampaignCustomerImportService.NormalizePhone(request.CustomerPhone);
        if (customerPhone is not null && !CampaignCustomerImportService.IsValidPhone(customerPhone))
        {
            throw new ValidationException("Số điện thoại khách hàng không hợp lệ.");
        }

        var workType = await unitOfWork.WorkTypes.GetByIdAsync(request.WorkTypeId, cancellationToken);
        if (workType is null || workType.Status != RecordStatus.Active)
        {
            throw new ValidationException("Loại công việc không tồn tại hoặc đã bị vô hiệu hóa.");
        }

        var assignee = await unitOfWork.Employees.GetByIdAsync(request.AssigneeEmployeeId, cancellationToken);
        if (assignee is null || assignee.Status != EmployeeStatus.Active)
        {
            throw new ValidationException("Nhân viên được phân công không tồn tại hoặc không ở trạng thái hoạt động.");
        }

        // The work type must be one of the types assigned to the assignee's job position (job_position_work_type).
        var typeAllowedForPosition = await unitOfWork.Repository<JobPositionWorkType>().AnyAsync(
            link => link.JobPositionId == assignee.JobPositionId && link.WorkTypeId == workType.Id,
            cancellationToken);
        if (!typeAllowedForPosition)
        {
            throw new ValidationException("Loại công việc không hợp lệ với chức danh của nhân viên được phân công.");
        }

        BusinessCampaign? campaign = null;
        if (request.BusinessCampaignId.HasValue)
        {
            var campaignId = request.BusinessCampaignId.Value;
            campaign = await unitOfWork.BusinessCampaigns.GetByIdAsync(campaignId, cancellationToken);
            if (campaign is null)
            {
                throw new NotFoundException("Chiến dịch", campaignId);
            }

            if (campaign.Status != BusinessCampaignStatus.Running && campaign.Status != BusinessCampaignStatus.Planned)
            {
                throw new ConflictException("Chiến dịch được gắn không trong trạng thái hoạt động.");
            }

            if (request.PlannedEndDate.HasValue && request.PlannedEndDate.Value > campaign.EndDate)
            {
                throw new ValidationException(
                    $"Hạn hoàn thành công việc ({request.PlannedEndDate.Value}) vượt quá ngày kết thúc chiến dịch ({campaign.EndDate}).");
            }

            var isParticipant = await unitOfWork.Participants.AnyAsync(
                p => p.BusinessCampaignId == campaign.Id && p.EmployeeId == request.AssigneeEmployeeId,
                cancellationToken);

            if (!isParticipant)
            {
                throw new BusinessRuleException(
                    ErrorCodes.ValidationError,
                    "Nhân viên được giao việc chưa được đăng ký tham gia (Participant) trong chiến dịch này.");
            }
        }

        var creator = await unitOfWork.Employees.FirstOrDefaultAsync(
            e => e.Id == currentUserId || (e.Account != null && e.Account.Id == currentUserId),
            cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự khởi tạo công việc.");

        // The assignee must sit inside the creator's work:create scope (Own = the creator, Dept = own department subtree,
        // Branch = nearest branch subtree, All = anyone).
        var granted = await permissions.GetEffectivePermissionsAsync(currentUserId, cancellationToken);
        var createLevel = AccessScope.LevelFor(granted, "work", "create");
        if (createLevel < AccessScope.DeptLevel)
        {
            if (createLevel < AccessScope.OwnLevel || creator.Id != assignee.Id)
            {
                throw new ForbiddenException("Bạn chỉ được tạo công việc cho chính mình.");
            }
        }
        else if (createLevel < AccessScope.AllLevel)
        {
            var hierarchy = await DepartmentHierarchy.LoadAsync(unitOfWork.Departments.Query(), cancellationToken);
            var inScope = AccessScope.DepartmentsInScope(createLevel, creator.DepartmentId, hierarchy);
            if (inScope is not null && !inScope.Contains(assignee.DepartmentId))
            {
                throw new ForbiddenException("Chỉ được phân công công việc cho nhân viên trong phạm vi phòng ban của bạn.");
            }
        }

        var code = await GenerateUniqueWorkCodeAsync(cancellationToken);
        var priority = ParsePriority(request.Priority);

        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            WorkTypeId = workType.Id,
            BusinessCampaignId = campaign?.Id,
            AssigneeEmployeeId = assignee.Id,
            CreatedBy = creator.Id,
            Priority = priority,
            Status = WorkStatus.New,
            EstimatedHours = request.EstimatedHours,
            PlannedStartDate = startDate,
            PlannedEndDate = request.PlannedEndDate,
            UpdatedAt = time.GetUtcNow(),
            AssignedAt = time.GetUtcNow(),
            CreationSource = campaign is not null ? WorkCreationSource.Campaign
                : creator.Id == assignee.Id ? WorkCreationSource.Self
                : WorkCreationSource.Assigned,
            CustomerName = customerName,
            CustomerCif = customerCif,
            CustomerId = customerCif is null ? null : await FindCustomerIdAsync(customerCif, cancellationToken),
            CustomerPhone = customerPhone,
        };

        await unitOfWork.Works.AddAsync(work, cancellationToken);
        for (var index = 0; index < checklistTitles.Count; index++)
        {
            await unitOfWork.Repository<WorkChecklistItem>().AddAsync(
                new WorkChecklistItem { Id = Guid.NewGuid(), WorkId = work.Id, Title = checklistTitles[index], SortOrder = index, CreatedAt = work.AssignedAt },
                cancellationToken);
        }

        await AddActivityAsync(work.Id, creator.Id, "ASSIGNED", "Việc được giao", cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        LogWorkCreated(logger, work.Code, assignee.Id, null);
        if (AutomaticNotifications.WorkAssigned(work, assignee, creator) is { } assignedDraft)
        {
            await notifier.TryPublishAsync([assignedDraft], cancellationToken);
        }

        var saved = await unitOfWork.Works.GetWithDetailsAsync(work.Id, cancellationToken) ?? work;
        return await BuildDetailAsync(saved, currentUserId, creator.Id, creator.DepartmentId, cancellationToken);
    }

    /// <summary>
    /// Null when the work does not exist or lies outside the caller's work:read scope. Visible to: All (everything),
    /// the assignee, the assignee's direct manager, and Dept/Branch scopes over the assignee's department.
    /// </summary>
    public async Task<WorkDetailDto?> GetByIdAsync(Guid id, Guid accountId, CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(accountId, cancellationToken);
        var work = await FindVisibleWorkAsync(id, caller, cancellationToken);
        return work is null
            ? null
            : await BuildDetailAsync(work, accountId, caller.EmployeeId, caller.DepartmentId, cancellationToken);
    }

    public async Task<WorkDetailDto> ChangeStatusAsync(
        Guid id,
        Guid userId,
        WorkStatusDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var (action, target) = ParseManualAction(dto);
        // Read after the lock, so a submission, a decision or a close made meanwhile is seen.
        await using var transaction = await RowLock.BeginAsync(db, $"SELECT 1 FROM work WHERE id = {id} FOR UPDATE", cancellationToken);
        var work = await unitOfWork.Works.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("Công việc", id);
        var actor = await ResolveActorAsync(userId, cancellationToken);
        await EnsureCanChangeStatusAsync(work, actor, target, dto.Outcome is not null, cancellationToken);

        var leadStatus = await CampaignLeadWork.LeadStatusAsync(unitOfWork.Repository<CampaignCustomer>().Query(), work.Id, cancellationToken);
        var hasResult = leadStatus == CampaignContactStatus.Closed && await CampaignLeadWork.HasResultAsync(db, work.Id, cancellationToken);
        if (!LeadAllows(leadStatus, hasResult, work.Status, action, dto.Outcome))
        {
            throw new BusinessRuleException(ErrorCodes.CampaignWorkLocked, null, StatusCodes.Status409Conflict);
        }

        var fromStatus = work.Status;
        if (dto.Outcome is not null)
        {
            await CloseAsync(work, actor, dto, target, cancellationToken);
        }
        else if (action == WorkAction.Resume)
        {
            Reopen(work, actor, dto);
        }
        else
        {
            if (!WorkStateMachine.TryGetNextStatus(work.Status, action, out var nextStatus))
            {
                throw InvalidTransition(work.Status, target);
            }

            var now = time.GetUtcNow();
            work.Status = nextStatus;
            work.UpdatedAt = now;
            await SetCompletedAtAsync(work, now, cancellationToken);
            await AddActivityAsync(work.Id, actor.Id, "STATUS_CHANGED", DescribeStatusChange(action, dto.Reason), cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        LogWorkStatusChanged(logger, work.Code, work.Id, fromStatus, work.Status, actor.Id, null);

        return await LoadDetailForAsync(work.Id, userId, actor, cancellationToken);
    }

    public async Task<int> MarkOverdueAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        var late = unitOfWork.Works.Query(asNoTracking: false)
            .Where(w => WorkStatusGroups.OverdueEligible.Contains(w.Status))
            .WithDeadline()
            .Where(w => w.Deadline < today);
        var lateIds = await late.Select(w => w.Work.Id).ToListAsync(cancellationToken);
        if (lateIds.Count == 0)
        {
            return 0;
        }

        // Read again under the lock, so a work submitted or closed in the meantime keeps its new status.
        await using var transaction = await RowLock.BeginAsync(
            db, $"SELECT 1 FROM work WHERE id = ANY({lateIds}) ORDER BY id FOR UPDATE", cancellationToken);
        var candidates = await late
            .Where(w => lateIds.Contains(w.Work.Id))
            .Select(w => new { w.Work, w.Work.AssigneeEmployee, w.Deadline })
            .ToListAsync(cancellationToken);

        var now = time.GetUtcNow();
        var drafts = new List<NotificationDraft>();
        var marked = 0;
        foreach (var candidate in candidates)
        {
            var work = candidate.Work;
            if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.MarkOverdue, out var nextStatus))
            {
                continue;
            }

            var fromStatus = work.Status;
            work.Status = nextStatus;
            work.UpdatedAt = now;
            marked++;
            await AddActivityAsync(work.Id, null, "STATUS_CHANGED", "Công việc quá hạn", cancellationToken);
            LogWorkStatusChanged(logger, work.Code, work.Id, fromStatus, nextStatus, null, null);
            drafts.AddRange(AutomaticNotifications.WorkOverdue(work, candidate.AssigneeEmployee, candidate.Deadline!.Value));
        }

        if (marked > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            await notifier.TryPublishAsync(drafts, cancellationToken);
        }

        return marked;
    }

    /// <summary>Maps the requested status to the action it needs; only the manual targets are accepted.</summary>
    private static (WorkAction Action, WorkStatus Target) ParseManualAction(WorkStatusDto dto)
    {
        var target = EnumApiFormat.ParseRequiredEnum<WorkStatus>(NormalizeStatusInput(dto.Status), "status");
        var action = target switch
        {
            WorkStatus.InProgress => dto.ReasonCode is null ? WorkAction.Start : WorkAction.Resume,
            WorkStatus.Done => WorkAction.Complete,
            WorkStatus.Cancelled => WorkAction.Cancel,
            _ => throw new ValidationException(
                $"Không thể đặt thủ công trạng thái '{target.ToEnumString()}'. Chỉ cho phép {string.Join(", ", ManualTargetNames)}."),
        };

        var reason = dto.Reason?.Trim();
        if (reason is { Length: > MaxStatusReasonLength })
        {
            throw new ValidationException($"Lý do không được vượt quá {MaxStatusReasonLength} ký tự.");
        }

        if (action == WorkAction.Cancel && string.IsNullOrWhiteSpace(reason))
        {
            throw new ValidationException("Lý do là bắt buộc khi hủy công việc.");
        }

        if (action == WorkAction.Resume && !ReopenReasons.Contains(dto.ReasonCode))
        {
            throw new ValidationException($"reasonCode khi mở lại phải là một trong: {string.Join(", ", ReopenReasons)}.");
        }

        if (dto.Outcome is null && dto.MistakenTransactionIds is { Count: > 0 })
        {
            throw new ValidationException("mistakenTransactionIds chỉ dùng khi đóng việc có outcome.");
        }

        return (action, target);
    }
    private async Task<Employee> ResolveActorAsync(Guid userId, CancellationToken cancellationToken)
    {
        var actor = await unitOfWork.Employees.Query()
            .Include(e => e.Account)
            .FirstOrDefaultAsync(e => e.Id == userId || e.Account!.Id == userId, cancellationToken);

        if (actor is null || actor.Status != EmployeeStatus.Active)
        {
            throw new UnauthorizedException("Không tìm thấy thông tin nhân viên hợp lệ hoặc tài khoản đã bị khóa.");
        }

        return actor;
    }

    /// <summary>The assignee starts or reopens work; the assignee's direct manager completes or cancels it.</summary>
    private async Task EnsureCanChangeStatusAsync(
        Work work,
        Employee actor,
        WorkStatus target,
        bool hasOutcome,
        CancellationToken cancellationToken)
    {
        if (hasOutcome && work.AssigneeEmployeeId == actor.Id)
        {
            return;
        }

        if (target == WorkStatus.InProgress)
        {
            if (work.AssigneeEmployeeId != actor.Id)
            {
                throw new ForbiddenException("Chỉ người được giao việc mới có quyền bắt đầu hoặc mở lại công việc.");
            }

            return;
        }

        var assignee = await unitOfWork.Employees.GetByIdAsync(work.AssigneeEmployeeId, cancellationToken);
        if (assignee?.ManagerId != actor.Id)
        {
            throw new ForbiddenException("Chỉ quản lý trực tiếp của người được giao việc mới có quyền hoàn tất hoặc hủy công việc.");
        }
    }

    private static WorkDetailDto MapToDetail(
        Work work,
        string? workTypeName,
        string? campaignName,
        string? assigneeName,
        string? assigneeCode,
        DetailExtras? extras = null) =>
        new(
            Id: work.Id,
            Code: work.Code,
            Title: work.Title,
            Description: work.Description,
            WorkTypeId: work.WorkTypeId,
            WorkTypeName: workTypeName,
            BusinessCampaignId: work.BusinessCampaignId,
            BusinessCampaignName: campaignName,
            AssigneeEmployeeId: work.AssigneeEmployeeId,
            AssigneeEmployeeName: assigneeName,
            AssigneeEmployeeCode: assigneeCode,
            Priority: work.Priority.ToString(),
            Status: work.Status.ToEnumString(),
            PlannedStartDate: work.PlannedStartDate,
            PlannedEndDate: work.PlannedEndDate,
            EstimatedHours: work.EstimatedHours,
            UpdatedAt: work.UpdatedAt,
            CustomerName: work.CustomerName,
            CustomerCif: work.CustomerCif,
            AssignedAt: work.AssignedAt == default ? null : work.AssignedAt,
            AssignedByEmployeeId: work.CreatedBy,
            AssignedByName: extras?.AssignedByName,
            AssignedByPositionTitle: extras?.AssignedByPosition,
            ChecklistItems: extras?.Checklist,
            ProgressPercent: ProgressOf(work, extras),
            RelatedKpis: extras?.Kpis,
            CanEditPlan: extras?.CanEditPlan ?? false,
            CanUpdateChecklist: extras?.CanUpdateChecklist ?? false,
            Kpi: extras?.Kpi,
            EffectiveDeadline: extras is null ? work.PlannedEndDate : extras.EffectiveDeadline,
            Outcome: work.Outcome,
            CompletedAt: work.CompletedAt,
            CreationSource: work.CreationSource,
            ExclusionConfirmedAt: work.ExclusionConfirmedAt,
            CanClose: extras?.CanClose ?? false,
            CanReopen: extras?.CanReopen ?? false,
            CustomerPhone: work.CustomerPhone,
            NextStepType: work.NextStepType,
            NextStepAt: work.NextStepAt,
            UndoableContactId: extras?.UndoableContactId,
            UndoUntil: extras?.UndoUntil,
            BusinessCampaignCode: work.BusinessCampaign?.Code,
            Closing: extras?.View.Closing,
            CoreDataThrough: extras?.View.CoreDataThrough,
            Transactions: extras?.View.Transactions,
            RiskEvents: extras?.View.RiskEvents);

    /// <summary>The share of done checklist items; a work without a checklist is 100% once done and unknown before.</summary>
    private static int? ProgressOf(Work work, DetailExtras? extras)
    {
        if (extras is { Checklist.Count: > 0 })
        {
            return (int)Math.Round(extras.Checklist.Count(c => c.IsDone) * 100.0 / extras.Checklist.Count, MidpointRounding.AwayFromZero);
        }

        return work.Status is WorkStatus.Done or WorkStatus.Verified ? 100 : null;
    }

    private static string DescribeStatusChange(WorkAction action, string? reason) => action switch
    {
        WorkAction.Start => "Chuyển sang Đang thực hiện",
        WorkAction.Complete => "Hoàn tất công việc",
        WorkAction.Cancel => string.IsNullOrWhiteSpace(reason) ? "Hủy công việc" : $"Hủy công việc: {reason.Trim()}",
        _ => "Cập nhật trạng thái",
    };

    private static List<string> NormalizeChecklistTitles(IReadOnlyList<string>? titles)
    {
        var result = new List<string>();
        foreach (var title in titles ?? [])
        {
            var trimmed = title?.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                continue;
            }

            if (trimmed.Length > MaxChecklistTitleLength)
            {
                throw new ValidationException($"Tên mục kiểm tra tối đa {MaxChecklistTitleLength} ký tự.");
            }

            result.Add(trimmed);
        }

        if (result.Count > MaxChecklistItems)
        {
            throw new ValidationException($"Danh mục kiểm tra tối đa {MaxChecklistItems} mục.");
        }

        return result;
    }

    // The work only points to a customer already on record; a new CIF is registered when a transaction or a CIF opening proves it.
    private Task<Guid?> FindCustomerIdAsync(string cif, CancellationToken cancellationToken)
    {
        var normalized = cif.ToUpperInvariant();
        return db.Customers.Where(c => c.Cif == normalized).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(cancellationToken);
    }

    private static string? NormalizeOptional(string? value, int maxLength, string field)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > maxLength
            ? throw new ValidationException($"{field} tối đa {maxLength} ký tự.")
            : trimmed;
    }

    private static string? NormalizeStatusInput(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return status;
        }

        // Accept PascalCase (InProgress) as well as UPPER_SNAKE (IN_PROGRESS).
        var trimmed = status.Trim();
        var snake = string.Concat(trimmed.Select((c, i) =>
            i > 0 && char.IsUpper(c) && char.IsLower(trimmed[i - 1]) ? "_" + c : c.ToString()));
        return snake.ToUpperInvariant();
    }

    private Task<string> GenerateUniqueWorkCodeAsync(CancellationToken cancellationToken) =>
        NewWorkCodeAsync(unitOfWork.Works.Query(), time.GetBusinessToday(), cancellationToken);

    /// <summary>A free <c>WRK-yyyyMMdd-nnnn</c> code for a work outside campaigns.</summary>
    internal static async Task<string> NewWorkCodeAsync(IQueryable<Work> works, DateOnly today, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var randomSuffix = RandomNumberGenerator.GetInt32(1000, 9999);
            var candidate = $"WRK-{today:yyyyMMdd}-{randomSuffix}";
            var exists = await works.AnyAsync(w => w.Code == candidate, cancellationToken);
            if (!exists)
            {
                return candidate;
            }
        }

        return $"WRK-{today:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
    }

    private static WorkPriority ParsePriority(string? priority)
    {
        if (string.IsNullOrWhiteSpace(priority))
        {
            return WorkPriority.Medium;
        }

        if (priority.Equals("P1", StringComparison.OrdinalIgnoreCase)
            || priority.Equals("Critical", StringComparison.OrdinalIgnoreCase))
        {
            return WorkPriority.Critical;
        }

        if (priority.Equals("P2", StringComparison.OrdinalIgnoreCase)
            || priority.Equals("High", StringComparison.OrdinalIgnoreCase))
        {
            return WorkPriority.High;
        }

        if (priority.Equals("Low", StringComparison.OrdinalIgnoreCase))
        {
            return WorkPriority.Low;
        }

        return WorkPriority.Medium;
    }
}
