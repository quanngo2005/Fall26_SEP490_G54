using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.CampaignCustomer;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace G54.BLL.Services;

/// <summary>
/// Manager-side campaign customer operations: list with filters/summary, auto allocation, and manual reassignment.
/// Contract: docs/api/CAMPAIGN_CONTRACT.md §5. The allocation rule logic is shared with
/// <see cref="CampaignService.BatchGenerateWorkAsync"/> via <see cref="CampaignAllocation"/>.
/// </summary>
public sealed class CampaignCustomerService(AppDbContext db, TimeProvider time, CampaignAccess access, INotifier? notifier = null) : ICampaignCustomerService
{
    private const int MaxAllocatePerRequest = 2000;

    /// <summary>The wire values of <c>lostReason</c> (CAMPAIGN_CONTRACT.md §5.3), in display order.</summary>
    internal static readonly IReadOnlyList<string> LostReasons = ["REFUSED", "UNREACHABLE", "NOT_ELIGIBLE", "ALREADY_HAS_PRODUCT", "OTHER"];

    public async Task<CampaignCustomerListResultDto> ListAsync(
        Guid campaignId,
        string? search,
        string? status,
        Guid? assigneeId,
        bool unassignedOnly,
        int page,
        int pageSize,
        Guid currentUserId,
        string? group = null,
        CancellationToken cancellationToken = default)
    {
        await access.RequireCampaignAsync(campaignId, currentUserId, "read", cancellationToken);

        var safePage = Math.Max(page, 1);
        var safePageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.CampaignCustomers.AsNoTracking()
            .Where(c => c.BusinessCampaignId == campaignId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = LikePattern.Contains(search.Trim());
            query = query.Where(c =>
                (c.CustomerCif != null && EF.Functions.ILike(c.CustomerCif, pattern, LikePattern.Escape)) ||
                EF.Functions.ILike(c.CustomerName, pattern, LikePattern.Escape) ||
                (c.Phone != null && EF.Functions.ILike(c.Phone, pattern, LikePattern.Escape)));
        }

        var parsedStatus = TryParseStatus(status);
        if (parsedStatus.HasValue)
        {
            query = query.Where(c => c.ContactStatus == parsedStatus.Value);
        }

        if (CustomerGroups.Parse(group) is { } customerGroup)
        {
            query = query.Where(CustomerGroups.IsIn(customerGroup));
        }

        if (assigneeId.HasValue)
        {
            query = query.Where(c => c.AssigneeEmployeeId == assigneeId.Value);
        }

        if (unassignedOnly)
        {
            query = query.Where(c => c.AssigneeEmployeeId == null);
        }

        var total = await query.CountAsync(cancellationToken);

        var items = await query
            .Include(c => c.AssigneeEmployee)
            .Include(c => c.ClosedWorkType)
            .Include(c => c.Work)
            .OrderBy(c => c.CustomerCif)
            .ThenBy(c => c.Phone)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);

        var overlaps = await CampaignOverlap.LoadAsync(db, campaignId, items.Select(c => c.CustomerCif), cancellationToken);
        var dtos = items.Select(c => ToDto(c, c.AssigneeEmployee, c.ClosedWorkType) with { OtherCampaigns = OtherCampaignsOf(c, overlaps) }).ToList();
        var summary = await BuildSummaryAsync(campaignId, cancellationToken);

        return new CampaignCustomerListResultDto(
            new PagedResult<CampaignCustomerDto>(dtos, total, safePage, safePageSize),
            summary);
    }

    public async Task<AllocateCampaignCustomersResultDto> AllocateAsync(
        Guid campaignId,
        string? rule,
        IReadOnlyList<Guid>? employeeIds,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var manageable = await access.QueryAsync(currentUserId, "manage", PermissionScopes.Dept, cancellationToken);
        var campaign = await manageable.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == campaignId, cancellationToken);
        if (campaign is null)
        {
            throw new NotFoundException("Chiến dịch", campaignId);
        }

        EnsureCampaignRunning(campaign);

        var participantQuery = db.Participants
            .Where(p => p.BusinessCampaignId == campaignId)
            .Include(p => p.Employee)
            .Where(p => p.Employee.Status == EmployeeStatus.Active);

        if (employeeIds is { Count: > 0 })
        {
            participantQuery = participantQuery.Where(p => employeeIds.Contains(p.EmployeeId));
        }

        var activeParticipants = await participantQuery
            .OrderBy(p => p.Employee.EmployeeCode)
            .ToListAsync(cancellationToken);

        if (activeParticipants.Count == 0)
        {
            throw new BusinessRuleException(
                ErrorCodes.ValidationError,
                "Chiến dịch chưa có nhân sự tham gia hợp lệ ở trạng thái hoạt động để phân bổ khách hàng.");
        }

        // Locked before they are read: a customer another manager has just assigned is no longer in the list.
        await using var transaction = await RowLock.BeginAsync(
            db,
            $"SELECT 1 FROM campaign_customer WHERE business_campaign_id = {campaignId} AND assignee_employee_id IS NULL ORDER BY id FOR UPDATE",
            cancellationToken);
        var unassigned = await db.CampaignCustomers
            .Where(c => c.BusinessCampaignId == campaignId && c.AssigneeEmployeeId == null)
            .OrderBy(c => c.CustomerCif)
            .ThenBy(c => c.Phone)
            .ToListAsync(cancellationToken);

        if (unassigned.Count == 0)
        {
            return new AllocateCampaignCustomersResultDto(0, []);
        }

        if (unassigned.Count > MaxAllocatePerRequest)
        {
            throw new ValidationException(
                $"Số lượng khách hàng chưa phân bổ ({unassigned.Count}) vượt quá giới hạn {MaxAllocatePerRequest} mỗi lần phân bổ.");
        }

        var workType = await LoadActiveWorkTypeAsync(db, campaignId, cancellationToken);
        var creator = await ResolveEmployeeAsync(db, currentUserId, cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

        var participantIds = activeParticipants.Select(p => p.EmployeeId).ToList();
        var normalizedRule = (rule ?? "ROUND_ROBIN").Trim().ToUpperInvariant();

        IReadOnlyDictionary<Guid, int>? loads = null;
        if (normalizedRule == "LOAD_BALANCING")
        {
            loads = await db.CampaignCustomers
                .Where(c => c.BusinessCampaignId == campaignId
                    && c.AssigneeEmployeeId != null
                    && participantIds.Contains(c.AssigneeEmployeeId.Value)
                    && c.ContactStatus != CampaignContactStatus.Closed
                    && c.ContactStatus != CampaignContactStatus.Lost)
                .GroupBy(c => c.AssigneeEmployeeId!.Value)
                .Select(g => new { EmployeeId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.EmployeeId, x => x.Count, cancellationToken);
        }

        var assigneeIds = CampaignAllocation.PickAssignees(normalizedRule, participantIds, unassigned.Count, loads);

        var today = time.GetBusinessToday();
        var now = DateTimeOffset.UtcNow;
        var codePrefix = CampaignWorkCode.PrefixFor(campaign, today);
        var codes = await CampaignWorkCode.NextCodesAsync(db.Works, codePrefix, unassigned.Count, cancellationToken);

        var countsByEmployee = new Dictionary<Guid, int>();
        for (var i = 0; i < unassigned.Count; i++)
        {
            var customer = unassigned[i];
            var assigneeId = assigneeIds[i];
            customer.AssigneeEmployeeId = assigneeId;
            customer.AssignedAt = now;
            customer.UpdatedAt = now;
            customer.UpdatedBy = currentUserId;

            var work = CampaignLeadWork.Build(campaign, workType, customer, creator.Id, codes[i], today, now);
            db.Works.Add(work);
            customer.WorkId = work.Id;

            countsByEmployee[assigneeId] = countsByEmployee.GetValueOrDefault(assigneeId) + 1;
        }

        await SaveWithWorkCodesAsync(cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var employeeLookup = activeParticipants.ToDictionary(p => p.EmployeeId, p => p.Employee);
        var byEmployee = countsByEmployee
            .Select(kv => new CampaignCustomerAllocationCountDto(
                kv.Key,
                employeeLookup[kv.Key].EmployeeCode,
                employeeLookup[kv.Key].FullName,
                kv.Value))
            .OrderBy(x => x.EmployeeCode, StringComparer.Ordinal)
            .ToList();

        if (notifier is not null)
        {
            var drafts = AutomaticNotifications.BatchWorksAssigned(
                campaign,
                countsByEmployee.Select(kv => (kv.Key, kv.Value)),
                creator,
                "khách hàng");
            await notifier.TryPublishAsync(drafts, cancellationToken);
        }

        return new AllocateCampaignCustomersResultDto(unassigned.Count, byEmployee);
    }

    public async Task<CampaignCustomerDto> ReassignAsync(
        Guid campaignId,
        Guid customerId,
        Guid employeeId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var manageable = await access.QueryAsync(currentUserId, "manage", PermissionScopes.Dept, cancellationToken);
        var campaign = await manageable.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == campaignId, cancellationToken);
        if (campaign is null)
        {
            throw new NotFoundException("Chiến dịch", campaignId);
        }

        await using var transaction = await LockAsync(db, customerId, cancellationToken);

        // Filter on both ids: a customer id from another campaign must 404, not leak into this one (IDOR).
        var customer = await db.CampaignCustomers
            .Include(c => c.ClosedWorkType)
            .FirstOrDefaultAsync(c => c.Id == customerId && c.BusinessCampaignId == campaignId, cancellationToken);
        if (customer is null)
        {
            throw new NotFoundException("Khách hàng chiến dịch", customerId);
        }

        if (IsFinal(customer.ContactStatus))
        {
            throw new BusinessRuleException(ErrorCodes.CampaignCustomerClosed, null, 409);
        }

        EnsureCampaignRunning(campaign);

        await EnsureActiveParticipantAsync(db, campaignId, employeeId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        customer.AssigneeEmployeeId = employeeId;
        customer.AssignedAt = now;
        customer.UpdatedAt = now;
        customer.UpdatedBy = currentUserId;

        var actor = await ResolveEmployeeAsync(db, currentUserId, cancellationToken);
        if (customer.WorkId is { } workId)
        {
            var work = await db.Works.FirstOrDefaultAsync(w => w.Id == workId, cancellationToken);
            if (work is not null)
            {
                work.AssigneeEmployeeId = employeeId;
                work.AssignedAt = now;
                work.UpdatedAt = now;
                db.WorkActivities.Add(new WorkActivity
                {
                    Id = Guid.NewGuid(),
                    WorkId = work.Id,
                    ActorEmployeeId = actor?.Id,
                    Action = "ASSIGNED",
                    Message = "Chuyển người phụ trách",
                    CreatedAt = now,
                });
            }
        }
        else
        {
            // The first employee of a customer, picked by hand: the lead Work starts here, as it does when allocating by rule.
            var workType = await LoadActiveWorkTypeAsync(db, campaignId, cancellationToken);
            var creator = actor ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");
            var today = time.GetBusinessToday();
            var codes = await CampaignWorkCode.NextCodesAsync(db.Works, CampaignWorkCode.PrefixFor(campaign, today), 1, cancellationToken);
            var work = CampaignLeadWork.Build(campaign, workType, customer, creator.Id, codes[0], today, now);
            db.Works.Add(work);
            customer.WorkId = work.Id;
        }

        await SaveWithWorkCodesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var assignee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
        await db.Entry(customer).Reference(c => c.Work).LoadAsync(cancellationToken);

        return ToDto(customer, assignee, customer.ClosedWorkType);
    }

    private async Task SaveWithWorkCodesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            // A concurrent allocation/close took the same work-code sequence number; nothing was saved, so the
            // caller can retry (same message as MyCampaignService.UpdateContactAsync).
            throw new ConflictException("Có một lượt tạo công việc khác đang chạy cho chiến dịch này, vui lòng thử lại.");
        }
    }

    // ---- helpers -----------------------------------------------------------------------------------------

    // The JWT subject is the account id; legacy callers and tests may pass the employee id directly.
    internal static Task<Employee?> ResolveEmployeeAsync(AppDbContext db, Guid userId, CancellationToken cancellationToken) =>
        db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == userId || (e.Account != null && e.Account.Id == userId), cancellationToken);

    /// <summary>BR-41: a removed or inactive participant keeps their old rows but can no longer work them.</summary>
    internal static async Task EnsureActiveParticipantAsync(
        AppDbContext db, Guid campaignId, Guid employeeId, CancellationToken cancellationToken)
    {
        var isActiveParticipant = await db.Participants.AnyAsync(
            p => p.BusinessCampaignId == campaignId && p.EmployeeId == employeeId && p.Employee.Status == EmployeeStatus.Active,
            cancellationToken);
        if (!isActiveParticipant)
        {
            throw new BusinessRuleException(ErrorCodes.EmployeeNotParticipant, null, 400);
        }
    }

    /// <summary>The campaign's single product (work type); it must still be active.</summary>
    internal static async Task<WorkType> LoadActiveWorkTypeAsync(
        AppDbContext db, Guid campaignId, CancellationToken cancellationToken)
    {
        var workType = await db.CampaignWorkTypes.AsNoTracking()
            .Where(cwt => cwt.BusinessCampaignId == campaignId)
            .Select(cwt => cwt.WorkType)
            .FirstOrDefaultAsync(cancellationToken);
        return workType is { Status: RecordStatus.Active }
            ? workType
            : throw new BusinessRuleException(ErrorCodes.WorkTypeNotInCampaign, null, 400);
    }

    /// <summary>Customers are split only once the campaign is approved; importing them needs an open campaign.</summary>
    private static void EnsureCampaignRunning(BusinessCampaign campaign)
    {
        if (campaign.Status != BusinessCampaignStatus.Running)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignNotRunning, null, 409);
        }
    }

    internal static void EnsureCampaignOpen(BusinessCampaign campaign)
    {
        if (campaign.Status is not (BusinessCampaignStatus.Planned or BusinessCampaignStatus.Running))
        {
            throw new BusinessRuleException(ErrorCodes.CampaignNotRunning, null, 409);
        }
    }

    /// <summary>One employee holds a customer at a time: whoever changes the row waits here for the change before theirs.</summary>
    internal static Task<IDbContextTransaction?> LockAsync(AppDbContext db, Guid customerId, CancellationToken cancellationToken) =>
        RowLock.BeginAsync(db, $"SELECT 1 FROM campaign_customer WHERE id = {customerId} FOR UPDATE", cancellationToken);

    /// <summary>A customer with a final result: no contact update, reassignment or re-import touches it any more.</summary>
    internal static bool IsFinal(CampaignContactStatus status) =>
        status is CampaignContactStatus.Closed or CampaignContactStatus.Lost;

    internal static CampaignContactStatus? TryParseStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        foreach (var candidate in Enum.GetValues<CampaignContactStatus>())
        {
            if (string.Equals(candidate.ToEnumString(), status.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    internal static CampaignCustomerDto ToDto(CampaignCustomer c, Employee? assignee, WorkType? closedWorkType, bool viewerCanReopen = false)
    {
        return new CampaignCustomerDto(
            c.Id,
            c.CustomerCif,
            c.CustomerName,
            c.Phone,
            c.Note,
            c.AssigneeEmployeeId,
            assignee?.FullName,
            c.ContactStatus.ToEnumString(),
            c.CallAnswered,
            c.MissedCallCount,
            c.AppointmentAt,
            c.MetAt,
            c.ClosedWorkTypeId,
            closedWorkType?.Name,
            c.LostReason,
            c.LostNote,
            c.WorkId,
            c.Work?.Status.ToEnumString(),
            c.UpdatedAt,
            viewerCanReopen && c.ContactStatus == CampaignContactStatus.Lost,
            c.WorkId is null ? c.NextStepType : c.Work?.NextStepType,
            c.WorkId is null ? c.NextStepAt : c.Work?.NextStepAt,
            CustomerGroups.Of(c.ContactStatus, c.CallAnswered));
    }

    internal static IReadOnlyList<string>? OtherCampaignsOf(CampaignCustomer customer, Dictionary<string, IReadOnlyList<string>> overlaps) =>
        customer.CustomerCif is null ? null : overlaps.GetValueOrDefault(customer.CustomerCif);

    /// <summary>Customers by group, and how many agreed ones wait for Core or are confirmed; the three figures of a campaign card.</summary>
    internal static async Task<CampaignCustomerFigures> LoadFiguresAsync(
        AppDbContext db, IQueryable<CampaignCustomer> customers, CancellationToken cancellationToken)
    {
        var statuses = await customers
            .GroupBy(c => new { c.ContactStatus, c.CallAnswered })
            .Select(g => new { g.Key.ContactStatus, g.Key.CallAnswered, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return new CampaignCustomerFigures(
            CustomerGroups.All
                .Select(g => new CampaignCustomerStatusCountDto(
                    g, statuses.Where(s => CustomerGroups.Of(s.ContactStatus, s.CallAnswered) == g).Sum(s => s.Count)))
                .ToList(),
            await customers.CountAsync(CampaignService.IsWaitingCore(db), cancellationToken),
            await customers.CountAsync(CampaignService.IsVerified(db), cancellationToken));
    }

    internal sealed record CampaignCustomerFigures(
        IReadOnlyList<CampaignCustomerStatusCountDto> ByGroup, int WaitingCore, int CoreConfirmed);

    private async Task<CampaignCustomerSummaryDto> BuildSummaryAsync(Guid campaignId, CancellationToken ct)
    {
        var all = db.CampaignCustomers.AsNoTracking().Where(c => c.BusinessCampaignId == campaignId);

        var total = await all.CountAsync(ct);
        var unassigned = await all.CountAsync(c => c.AssigneeEmployeeId == null, ct);

        var statusCounts = await all
            .GroupBy(c => c.ContactStatus)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var byStatus = Enum.GetValues<CampaignContactStatus>()
            .Select(s => new CampaignCustomerStatusCountDto(
                s.ToEnumString(),
                statusCounts.FirstOrDefault(x => x.Status == s)?.Count ?? 0))
            .ToList();

        var reasonCounts = await all
            .Where(c => c.ContactStatus == CampaignContactStatus.Lost)
            .GroupBy(c => c.LostReason)
            .Select(g => new { Reason = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var byLostReason = LostReasons
            .Select(r => new CampaignCustomerStatusCountDto(
                r,
                reasonCounts.FirstOrDefault(x => x.Reason == r)?.Count ?? 0))
            .ToList();

        var byEmployeeRaw = await all
            .Where(c => c.AssigneeEmployeeId != null)
            .GroupBy(c => c.AssigneeEmployeeId!.Value)
            .Select(g => new
            {
                EmployeeId = g.Key,
                Assigned = g.Count(),
                Handled = g.AsQueryable().Count(CampaignService.IsHandled),
                Closed = g.Count(c => c.ContactStatus == CampaignContactStatus.Closed),
            })
            .ToListAsync(ct);

        var employeeIds = byEmployeeRaw.Select(x => x.EmployeeId).ToList();
        var employees = await db.Employees.AsNoTracking()
            .Where(e => employeeIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);

        var byAssignee = byEmployeeRaw
            .Select(x => new CampaignCustomerAssigneeSummaryDto(
                x.EmployeeId,
                employees.TryGetValue(x.EmployeeId, out var emp) ? emp.EmployeeCode : string.Empty,
                employees.TryGetValue(x.EmployeeId, out var emp2) ? emp2.FullName : string.Empty,
                x.Assigned,
                x.Handled,
                x.Closed))
            .OrderBy(x => x.EmployeeCode, StringComparer.Ordinal)
            .ToList();

        var figures = await LoadFiguresAsync(db, all, ct);
        return new CampaignCustomerSummaryDto(
            total, unassigned, byStatus, byLostReason, byAssignee, figures.ByGroup, figures.WaitingCore, figures.CoreConfirmed);
    }
}
