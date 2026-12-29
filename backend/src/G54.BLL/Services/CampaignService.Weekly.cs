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
            .Select(c => new { c.StartDate, c.EndDate, Total = c.CampaignCustomers.Count })
            .SingleAsync(cancellationToken);
        var handledWorkIds = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.BusinessCampaignId == id)
            .Where(IsHandled)
            .Select(c => c.WorkId)
            .ToListAsync(cancellationToken);
        var contacts = await db.WorkActivities.AsNoTracking()
            .Where(a => a.ContactResult != null && a.UndoneAt == null
                && db.CampaignCustomers.Any(c => c.WorkId == a.WorkId && c.BusinessCampaignId == id))
            .OrderBy(a => a.CreatedAt)
            .Select(a => new { a.WorkId, Result = a.ContactResult!, a.CreatedAt })
            .ToListAsync(cancellationToken);

        var today = time.GetBusinessToday();
        var last = today < campaign.EndDate ? today : campaign.EndDate;
        var weeks = new List<CampaignWeekDto>();
        for (var from = campaign.StartDate; from <= last; from = from.AddDays(DaysPerWeek))
        {
            var weekEnd = from.AddDays(DaysPerWeek - 1);
            var to = weekEnd < campaign.EndDate ? weekEnd : campaign.EndDate;

            // Contacts outside the campaign's dates belong to its first or last week, so the last total matches today.
            var isLastWeek = weekEnd >= last;
            var soFar = contacts.Where(c => isLastWeek || DayOf(c.CreatedAt) <= to).ToList();
            var results = soFar.GroupBy(c => c.WorkId).ToList();
            weeks.Add(new CampaignWeekDto(
                from,
                to,
                soFar.Count(c => from == campaign.StartDate || DayOf(c.CreatedAt) >= from),
                results.Count(g => g.Any(c => c.Result != ContactResult.NoAnswer)),
                results.Count(g => g.Last().Result == ContactResult.Agreed),
                TimeElapsedPercent(campaign.StartDate, campaign.EndDate, to)));
        }

        var known = contacts.Where(c => c.Result != ContactResult.NoAnswer).Select(c => (Guid?)c.WorkId).ToHashSet();
        return new CampaignWeeklyProgressDto(campaign.Total, handledWorkIds.Count(w => !known.Contains(w)), weeks);
    }

    private static DateOnly DayOf(DateTimeOffset moment) => DateOnly.FromDateTime(moment.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime);
}
