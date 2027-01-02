using System.Linq.Expressions;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.CampaignCustomer;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// What the campaign detail screen needs on top of the list (docs/api/CAMPAIGN_CONTRACT.md §5.10).
public sealed partial class CampaignCustomerService
{
    private const string BlockWorkEnded = "WORK_ENDED";
    private const string BlockSubmissionPending = "SUBMISSION_PENDING";

    public async Task<IReadOnlyList<CampaignReceiverDto>> ListReceiversAsync(
        Guid campaignId, Guid currentUserId, CancellationToken cancellationToken = default)
    {
        await access.RequireCampaignAsync(campaignId, currentUserId, "manage", cancellationToken);
        var people = await db.Participants.AsNoTracking()
            .Where(p => p.BusinessCampaignId == campaignId)
            .OrderBy(p => p.Employee.EmployeeCode)
            .Select(p => new { p.EmployeeId, p.Employee.EmployeeCode, p.Employee.FullName, p.Employee.Status })
            .ToListAsync(cancellationToken);
        var inviting = await CountInvitingAsync(people.ConvertAll(p => p.EmployeeId), cancellationToken);
        return people.ConvertAll(p => new CampaignReceiverDto(
            p.EmployeeId, p.EmployeeCode, p.FullName, inviting.GetValueOrDefault(p.EmployeeId), p.Status == EmployeeStatus.Active));
    }

    /// <summary>Customers neither agreed nor lost that each employee holds, in every running campaign.</summary>
    private Task<Dictionary<Guid, int>> CountInvitingAsync(List<Guid> employeeIds, CancellationToken cancellationToken) =>
        CountByAssigneeAsync(
            db.CampaignCustomers.AsNoTracking().Where(c => c.AssigneeEmployeeId != null
                && employeeIds.Contains(c.AssigneeEmployeeId.Value)
                && c.BusinessCampaign.Status == BusinessCampaignStatus.Running),
            c => c.ContactStatus != CampaignContactStatus.Closed && c.ContactStatus != CampaignContactStatus.Lost,
            cancellationToken);

    private static Task<Dictionary<Guid, int>> CountByAssigneeAsync(
        IQueryable<CampaignCustomer> assigned, Expression<Func<CampaignCustomer, bool>> predicate, CancellationToken cancellationToken) =>
        assigned
            .Where(predicate)
            .GroupBy(c => c.AssigneeEmployeeId!.Value)
            .Select(g => new { EmployeeId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.EmployeeId, x => x.Count, cancellationToken);

    /// <summary>The five groups of the customers with an assignee.</summary>
    private static async Task<IReadOnlyList<CampaignCustomerStatusCountDto>> CountGroupsAsync(
        IQueryable<CampaignCustomer> customers, CancellationToken cancellationToken)
    {
        var statuses = await customers
            .Where(c => c.AssigneeEmployeeId != null)
            .GroupBy(c => new { c.ContactStatus, c.CallAnswered })
            .Select(g => new { g.Key.ContactStatus, g.Key.CallAnswered, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return CustomerGroups.All
            .Select(g => new CampaignCustomerStatusCountDto(
                g, statuses.Where(s => CustomerGroups.Of(s.ContactStatus, s.CallAnswered) == g).Sum(s => s.Count)))
            .ToList();
    }

    /// <summary>Still invited and the next step was planned for a day before today.</summary>
    private Expression<Func<CampaignCustomer, bool>> IsAppointmentLate()
    {
        var today = StartOfDay(time.GetBusinessToday());
        return c => c.ContactStatus != CampaignContactStatus.Closed && c.ContactStatus != CampaignContactStatus.Lost
            && (c.WorkId == null ? c.NextStepAt : c.Work!.NextStepAt) < today;
    }

    /// <summary>
    /// Still invited, nothing planned, and more than <c>customerUnattendedDays</c> since the last contact, or since the
    /// assignment when there was none.
    /// </summary>
    private Expression<Func<CampaignCustomer, bool>> IsUnattended()
    {
        var since = StartOfDay(time.GetBusinessToday().AddDays(-parameters.Value.CustomerUnattendedDays));
        return c => c.ContactStatus != CampaignContactStatus.Closed && c.ContactStatus != CampaignContactStatus.Lost
            && (c.WorkId == null ? c.NextStepAt : c.Work!.NextStepAt) == null
            && !db.CustomerContactResults.Any(r => r.CampaignCustomerId == c.Id && r.Contact.UndoneAt == null && r.Contact.ContactedAt >= since)
            && !db.WorkActivities.Any(a => a.WorkId == c.WorkId && a.ContactResult != null && a.UndoneAt == null && a.CreatedAt >= since)
            && (c.AssignedAt < since
                || db.CustomerContactResults.Any(r => r.CampaignCustomerId == c.Id && r.Contact.UndoneAt == null)
                || db.WorkActivities.Any(a => a.WorkId == c.WorkId && a.ContactResult != null && a.UndoneAt == null));
    }

    // PostgreSQL takes only UTC values for a timestamptz parameter.
    private static DateTimeOffset StartOfDay(DateOnly day) =>
        new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeProviderExtensions.BusinessUtcOffset).ToUniversalTime();

    private static string? ParseLostReason(string? lostReason)
    {
        if (string.IsNullOrWhiteSpace(lostReason))
        {
            return null;
        }

        var value = lostReason.Trim().ToUpperInvariant();
        return LostReasons.Contains(value)
            ? value
            : throw new ValidationException($"lostReason phải là một trong: {string.Join(", ", LostReasons)}.");
    }

    /// <summary>Last contact, the Work of an agreed customer, and whether the caller may move the customer, for one page.</summary>
    private async Task<List<CampaignCustomerDto>> AddScreenFieldsAsync(
        Guid campaignId, List<CampaignCustomer> items, List<CampaignCustomerDto> dtos, Guid currentUserId, CancellationToken cancellationToken)
    {
        var ids = items.ConvertAll(c => c.Id);
        var workIds = items.Select(c => c.WorkId).OfType<Guid>().ToList();
        var contacted = await db.CustomerContactResults.AsNoTracking()
            .Where(r => r.CampaignCustomerId != null && ids.Contains(r.CampaignCustomerId.Value) && r.Contact.UndoneAt == null)
            .GroupBy(r => r.CampaignCustomerId!.Value)
            .Select(g => new { Id = g.Key, At = g.Max(r => r.Contact.ContactedAt) })
            .ToDictionaryAsync(x => x.Id, x => (DateTimeOffset?)x.At, cancellationToken);
        var contactedOnWork = await db.WorkActivities.AsNoTracking()
            .Where(a => workIds.Contains(a.WorkId) && a.ContactResult != null && a.UndoneAt == null)
            .GroupBy(a => a.WorkId)
            .Select(g => new { Id = g.Key, At = g.Max(a => a.CreatedAt) })
            .ToDictionaryAsync(x => x.Id, x => (DateTimeOffset?)x.At, cancellationToken);

        var agreedWorkIds = items.Where(c => c.ContactStatus == CampaignContactStatus.Closed).Select(c => c.WorkId).OfType<Guid>().ToList();
        var kpis = await WorkKpiStatus.LoadAsync(db.Works.AsNoTracking(), db.WorkTransactions.AsNoTracking(), agreedWorkIds, cancellationToken);
        var pending = (await PendingSubmissions(agreedWorkIds)
                .Select(s => new { s.WorkId, s.Id, s.SubmissionNo })
                .ToListAsync(cancellationToken))
            .GroupBy(s => s.WorkId)
            .ToDictionary(g => g.Key, g => (Guid?)g.MaxBy(s => s.SubmissionNo)!.Id);

        var campaign = await db.BusinessCampaigns.AsNoTracking()
            .Where(c => c.Id == campaignId)
            .Select(c => new { c.Status, c.OwnerDepartmentId })
            .SingleAsync(cancellationToken);
        var manageScope = await access.ResolveAsync(currentUserId, "manage", cancellationToken);
        var canManage = campaign.Status == BusinessCampaignStatus.Running
            && manageScope.Level >= AccessScope.DeptLevel && manageScope.Contains(campaign.OwnerDepartmentId);

        return items.Zip(dtos, (customer, dto) =>
        {
            var isAgreed = customer.ContactStatus == CampaignContactStatus.Closed;
            var submissionId = customer.WorkId is { } id ? pending.GetValueOrDefault(id) : null;
            var block = isAgreed ? BlockOf(customer.Work?.Status, submissionId is not null) : null;
            return dto with
            {
                LastContactAt = Later(
                    contacted.GetValueOrDefault(customer.Id),
                    customer.WorkId is { } workId ? contactedOnWork.GetValueOrDefault(workId) : null),
                WorkCode = isAgreed ? customer.Work?.Code : null,
                WorkKpi = isAgreed && customer.WorkId is { } agreedId ? kpis.GetValueOrDefault(agreedId) : null,
                PendingSubmissionId = submissionId,
                CanReassign = canManage && customer.AssigneeEmployeeId is not null
                    && customer.ContactStatus != CampaignContactStatus.Lost && block is null,
                ReassignBlock = block,
            };
        }).ToList();
    }

    private static DateTimeOffset? Later(DateTimeOffset? first, DateTimeOffset? second) =>
        first is null || second > first ? second : first;

    private IQueryable<ResultSubmission> PendingSubmissions(List<Guid> workIds) => db.ResultSubmissions.AsNoTracking()
        .Where(s => workIds.Contains(s.WorkId) && (s.Status == SubmissionStatus.Submitted || s.Status == SubmissionStatus.UnderReview));

    private static string? BlockOf(WorkStatus? status, bool isPending) =>
        isPending ? BlockSubmissionPending
        : status is { } value && WorkStatusGroups.Open.Contains(value) ? null
        : BlockWorkEnded;

    /// <summary>Why an agreed customer cannot move to another employee; null when they can.</summary>
    private async Task<string?> BlockOfAgreedAsync(Guid? workId, CancellationToken cancellationToken)
    {
        if (workId is not { } id)
        {
            return BlockWorkEnded;
        }

        var status = await db.Works.Where(w => w.Id == id).Select(w => (WorkStatus?)w.Status).FirstOrDefaultAsync(cancellationToken);
        return BlockOf(status, await PendingSubmissions([id]).AnyAsync(cancellationToken));
    }

    /// <summary>Who each customer picked by hand goes to.</summary>
    private static Dictionary<Guid, Guid> PickedByHand(
        IReadOnlyList<Guid>? customerIds, IReadOnlyList<CampaignCustomerAssignmentDto>? assignments)
    {
        var picked = new Dictionary<Guid, Guid>();
        foreach (var assignment in assignments ?? [])
        {
            if (!picked.TryAdd(assignment.CustomerId, assignment.EmployeeId))
            {
                throw new ValidationException("Mỗi khách hàng chỉ được giao cho một người.");
            }

            if (customerIds is not null && !customerIds.Contains(assignment.CustomerId))
            {
                throw new ValidationException("Khách hàng chọn tay phải nằm trong customerIds.");
            }
        }

        return picked;
    }

    private async Task EnsureUnassignedAsync(Guid campaignId, List<Guid> customerIds, CancellationToken cancellationToken)
    {
        var found = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.BusinessCampaignId == campaignId && customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.AssigneeEmployeeId })
            .ToListAsync(cancellationToken);
        if (customerIds.Find(id => !found.Exists(c => c.Id == id)) is var missing && missing != Guid.Empty)
        {
            throw new NotFoundException("Khách hàng chiến dịch", missing);
        }

        if (found.Exists(c => c.AssigneeEmployeeId is not null))
        {
            throw new BusinessRuleException(ErrorCodes.CampaignCustomerAlreadyAssigned, null, 409);
        }
    }
}
