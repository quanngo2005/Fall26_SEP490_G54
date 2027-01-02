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
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

/// <summary>
/// Manager-side campaign customer operations: list with filters/summary, auto allocation, and manual reassignment.
/// Contract: docs/api/CAMPAIGN_CONTRACT.md §5. The allocation rule logic is shared with
/// <see cref="CampaignService.BatchGenerateWorkAsync"/> via <see cref="CampaignAllocation"/>.
/// </summary>
public sealed partial class CampaignCustomerService(
    AppDbContext db,
    CampaignAccess access,
    TimeProvider time,
    IOptions<SystemParametersOptions> parameters,
    INotifier? notifier = null) : ICampaignCustomerService
{
    private const int MaxAllocatePerRequest = 2000;

    internal const string LostUnreachable = "UNREACHABLE";

    /// <summary>The wire values of <c>lostReason</c> (CAMPAIGN_CONTRACT.md §5.3), in display order.</summary>
    internal static readonly IReadOnlyList<string> LostReasons = ["REFUSED", LostUnreachable, "NOT_ELIGIBLE", "ALREADY_HAS_PRODUCT", "OTHER"];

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
        Guid? departmentId = null,
        string? lostReason = null,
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

        if (ParseLostReason(lostReason) is { } reason)
        {
            query = query.Where(c => c.ContactStatus == CampaignContactStatus.Lost && c.LostReason == reason);
        }

        if (departmentId.HasValue)
        {
            query = query.Where(c => c.AssigneeEmployee!.DepartmentId == departmentId.Value);
        }

        if (assigneeId.HasValue)
        {
            query = query.Where(c => c.AssigneeEmployeeId == assigneeId.Value);
        }

        if (unassignedOnly)
        {
            query = query.Where(c => c.AssigneeEmployeeId == null);
        }

        var filtered = new CampaignCustomerFilteredDto(
            await query.CountAsync(cancellationToken), await CountGroupsAsync(query, cancellationToken));

        var parsedStatus = TryParseStatus(status);
        if (parsedStatus.HasValue)
        {
            query = query.Where(c => c.ContactStatus == parsedStatus.Value);
        }

        if (CustomerGroups.Parse(group) is { } customerGroup)
        {
            // A customer nobody is assigned to yet belongs to no group.
            query = query.Where(c => c.AssigneeEmployeeId != null).Where(CustomerGroups.IsIn(customerGroup));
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
        dtos = await AddScreenFieldsAsync(campaignId, items, dtos, currentUserId, cancellationToken);
        var summary = await BuildSummaryAsync(campaignId, cancellationToken) with { Filtered = filtered };

        return new CampaignCustomerListResultDto(
            new PagedResult<CampaignCustomerDto>(dtos, total, safePage, safePageSize),
            summary);
    }

    public async Task<AllocateCampaignCustomersResultDto> AllocateAsync(
        Guid campaignId,
        string? rule,
        IReadOnlyList<Guid>? employeeIds,
        Guid currentUserId,
        IReadOnlyList<Guid>? customerIds = null,
        IReadOnlyList<CampaignCustomerAssignmentDto>? assignments = null,
        CancellationToken cancellationToken = default)
    {
        var picked = PickedByHand(customerIds, assignments);
        var manageable = await access.QueryAsync(currentUserId, "manage", PermissionScopes.Dept, cancellationToken);
        var campaign = await manageable.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == campaignId, cancellationToken);
        if (campaign is null)
        {
            throw new NotFoundException("Chiến dịch", campaignId);
        }

        EnsureCampaignRunning(campaign);

        var activeParticipants = await db.Participants
            .Where(p => p.BusinessCampaignId == campaignId)
            .Include(p => p.Employee)
            .Where(p => p.Employee.Status == EmployeeStatus.Active)
            .OrderBy(p => p.Employee.EmployeeCode)
            .ToListAsync(cancellationToken);
        if (picked.Values.Any(employeeId => !activeParticipants.Exists(p => p.EmployeeId == employeeId)))
        {
            throw new BusinessRuleException(ErrorCodes.EmployeeNotParticipant, null, 400);
        }

        var participantIds = activeParticipants
            .Select(p => p.EmployeeId)
            .Where(id => employeeIds is not { Count: > 0 } || employeeIds.Contains(id))
            .ToList();
        if (participantIds.Count == 0)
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
        if (customerIds is not null || picked.Count > 0)
        {
            await EnsureUnassignedAsync(campaignId, [.. (customerIds ?? []).Union(picked.Keys)], cancellationToken);
        }

        var unassigned = await db.CampaignCustomers
            .Where(c => c.BusinessCampaignId == campaignId && c.AssigneeEmployeeId == null
                && (customerIds == null || customerIds.Contains(c.Id)))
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

        // The Work starts when the customer agrees (CUSTOMER_CARE_CONTRACT.md §1); a product nobody can sell stops here already.
        await LoadActiveWorkTypeAsync(db, campaignId, cancellationToken);
        var actor = await ResolveEmployeeAsync(db, currentUserId, cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

        var normalizedRule = (rule ?? "ROUND_ROBIN").Trim().ToUpperInvariant();

        IReadOnlyDictionary<Guid, int>? loads = null;
        if (normalizedRule == "LOAD_BALANCING")
        {
            var inviting = await CountInvitingAsync(participantIds, cancellationToken);
            loads = participantIds.ToDictionary(
                id => id, id => inviting.GetValueOrDefault(id) + picked.Values.Count(employeeId => employeeId == id));
        }

        var byRule = new Queue<Guid>(CampaignAllocation.PickAssignees(
            normalizedRule, participantIds, unassigned.Count - picked.Count, loads));

        var now = DateTimeOffset.UtcNow;
        var countsByEmployee = new Dictionary<Guid, int>();
        foreach (var customer in unassigned)
        {
            var assigneeId = picked.TryGetValue(customer.Id, out var chosen) ? chosen : byRule.Dequeue();
            customer.AssigneeEmployeeId = assigneeId;
            customer.AssignedAt = now;
            customer.UpdatedAt = now;
            customer.UpdatedBy = currentUserId;
            countsByEmployee[assigneeId] = countsByEmployee.GetValueOrDefault(assigneeId) + 1;
        }

        await CustomerIdentity.EnsureOwnerAsync(
            db,
            unassigned.Where(c => c.CustomerId is not null)
                .GroupBy(c => c.CustomerId!.Value)
                .ToDictionary(g => g.Key, g => g.First().AssigneeEmployeeId!.Value),
            cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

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
                actor,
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

        // The codes already matched stay credited to the previous employee; only the customer and the open Work move.
        if (customer.ContactStatus == CampaignContactStatus.Lost
            || (customer.ContactStatus == CampaignContactStatus.Closed && await BlockOfAgreedAsync(customer.WorkId, cancellationToken) is not null))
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

        if (customer.CustomerId is { } sharedId)
        {
            await CustomerIdentity.EnsureOwnerAsync(db, new Dictionary<Guid, Guid> { [sharedId] = employeeId }, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var assignee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
        await db.Entry(customer).Reference(c => c.Work).LoadAsync(cancellationToken);

        return ToDto(customer, assignee, customer.ClosedWorkType);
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
        return new CampaignCustomerFigures(
            await CountGroupsAsync(customers, cancellationToken),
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

        var assigned = all.Where(c => c.AssigneeEmployeeId != null);
        var byEmployeeRaw = await assigned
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
            .Include(e => e.Department)
            .Where(e => employeeIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);

        var reached = await CountByAssigneeAsync(assigned, CampaignService.IsReached(db), ct);
        var confirmed = await CountByAssigneeAsync(assigned, CampaignService.IsVerified(db), ct);
        var late = await CountByAssigneeAsync(assigned, IsAppointmentLate(), ct);
        var unattended = await CountByAssigneeAsync(assigned, IsUnattended(), ct);

        var byAssignee = byEmployeeRaw
            .Select(x => new CampaignCustomerAssigneeSummaryDto(
                x.EmployeeId,
                employees.TryGetValue(x.EmployeeId, out var emp) ? emp.EmployeeCode : string.Empty,
                employees.TryGetValue(x.EmployeeId, out var emp2) ? emp2.FullName : string.Empty,
                x.Assigned,
                x.Handled,
                x.Closed,
                employees.GetValueOrDefault(x.EmployeeId)?.DepartmentId,
                employees.GetValueOrDefault(x.EmployeeId)?.Department?.Name,
                reached.GetValueOrDefault(x.EmployeeId),
                confirmed.GetValueOrDefault(x.EmployeeId),
                late.GetValueOrDefault(x.EmployeeId),
                unattended.GetValueOrDefault(x.EmployeeId)))
            .OrderBy(x => x.EmployeeCode, StringComparer.Ordinal)
            .ToList();

        var figures = await LoadFiguresAsync(db, all, ct);
        return new CampaignCustomerSummaryDto(
            total, unassigned, byStatus, byLostReason, byAssignee, figures.ByGroup, figures.WaitingCore, figures.CoreConfirmed);
    }
}
