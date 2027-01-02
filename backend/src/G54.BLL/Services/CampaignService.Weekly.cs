using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Campaign;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// Progress by week, read from the contact history (docs/api/CAMPAIGN_CONTRACT.md §3.6).
public sealed partial class CampaignService
{
    private const int DaysPerWeek = 7;

    public async Task<CampaignWeeklyProgressDto> GetWeeklyProgressAsync(
        Guid id, Guid currentUserId, CancellationToken cancellationToken = default)
    {
        await access.RequireCampaignAsync(id, currentUserId, "read", cancellationToken);
        var campaign = await db.BusinessCampaigns.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new
            {
                c.StartDate,
                c.EndDate,
                Total = c.CampaignCustomers.Count,
                Assigned = c.CampaignCustomers.Count(x => x.AssigneeEmployeeId != null),
            })
            .SingleAsync(cancellationToken);
        var handledIds = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.BusinessCampaignId == id)
            .Where(IsHandled)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
        var contacts = await LoadContactsAsync(id, cancellationToken);

        var today = time.GetBusinessToday();
        var last = today < campaign.EndDate ? today : campaign.EndDate;
        var weeks = new List<CampaignWeekDto>();
        for (var from = campaign.StartDate; from <= last; from = from.AddDays(DaysPerWeek))
        {
            var weekEnd = from.AddDays(DaysPerWeek - 1);
            var to = weekEnd < campaign.EndDate ? weekEnd : campaign.EndDate;

            // Contacts outside the campaign's dates belong to its first or last week, so the last total matches today.
            var isLastWeek = weekEnd >= last;
            var soFar = contacts.Where(c => isLastWeek || DayOf(c.At) <= to).ToList();
            var results = soFar.GroupBy(c => c.CustomerId).ToList();
            weeks.Add(new CampaignWeekDto(
                from,
                to,
                soFar.Count(c => from == campaign.StartDate || DayOf(c.At) >= from),
                results.Count(g => g.Any(c => c.Result != ContactResult.NoAnswer)),
                results.Count(g => g.Last().Result == ContactResult.Agreed),
                TimeElapsedPercent(campaign.StartDate, campaign.EndDate, to),
                results.Count(g => g.Any(c => c.IsTalk))));
        }

        var known = contacts.Where(c => c.Result != ContactResult.NoAnswer).Select(c => c.CustomerId).ToHashSet();
        return new CampaignWeeklyProgressDto(campaign.Total, handledIds.Count(c => !known.Contains(c)), weeks, campaign.Assigned);
    }

    /// <summary>
    /// Contacts about the campaign's customers, oldest first. Those recorded from a Work are still kept on the Work only; a
    /// contact copied from there keeps its id, so it is read once.
    /// </summary>
    private async Task<List<LeadContact>> LoadContactsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        var ofCustomers = await db.CustomerContactResults.AsNoTracking()
            .Where(r => r.Contact.UndoneAt == null && r.CampaignCustomer!.BusinessCampaignId == campaignId)
            .Select(r => new LeadContact(r.CampaignCustomerId!.Value, r.Result, r.LostReason, r.Contact.ContactedAt))
            .ToListAsync(cancellationToken);
        var ofWorks = await (
                from activity in db.WorkActivities.AsNoTracking()
                join customer in db.CampaignCustomers on activity.WorkId equals customer.WorkId
                where customer.BusinessCampaignId == campaignId && activity.ContactResult != null && activity.UndoneAt == null
                    && !db.CustomerContacts.Any(c => c.Id == activity.Id)
                select new LeadContact(
                    customer.Id,
                    activity.ContactResult!,
                    activity.ContactResult == ContactResult.Lost ? customer.LostReason : null,
                    activity.CreatedAt))
            .ToListAsync(cancellationToken);
        return [.. ofCustomers.Concat(ofWorks).OrderBy(c => c.At)];
    }

    private sealed record LeadContact(Guid CustomerId, string Result, string? LostReason, DateTimeOffset At)
    {
        public bool IsTalk => Result != ContactResult.NoAnswer && LostReason != CampaignCustomerService.LostUnreachable;
    }

    private static DateOnly DayOf(DateTimeOffset moment) => DateOnly.FromDateTime(moment.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime);
}
