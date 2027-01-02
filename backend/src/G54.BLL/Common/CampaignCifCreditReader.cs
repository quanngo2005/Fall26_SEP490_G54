using G54.BLL.Common.Extensions;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

internal sealed record CampaignCifCredit(Guid CampaignId, Guid KpiDefinitionId, Guid EmployeeId, decimal Value);

/// <summary>
/// The campaign a new-customer credit belongs to (CAMPAIGN_CONTRACT.md §3.2). The credit comes from a CIF event, not from
/// Work, so it is matched to the campaign customer with the same CIF, assigned to the credited employee no later than the
/// opening day, in a campaign running that day. With several such campaigns the latest assignment wins, so one credit
/// counts once.
/// </summary>
internal static class CampaignCifCreditReader
{
    public static async Task<List<CampaignCifCredit>> LoadAsync(
        AppDbContext db, IQueryable<CustomerKpiCredit> credits, CancellationToken ct)
    {
        var matches = await (
            from credit in credits.AsNoTracking()
            join customer in db.Customers on credit.CustomerId equals customer.Id
            join lead in db.CampaignCustomers on customer.Cif equals lead.CustomerCif
            join target in db.TargetAssignments on credit.TargetAssignmentId equals target.Id
            where credit.Status == CustomerKpiCreditStatus.Recorded
                && lead.AssigneeEmployeeId == credit.EmployeeId && lead.AssignedAt != null
                && lead.BusinessCampaign.StartDate <= credit.ProgressDate && lead.BusinessCampaign.EndDate >= credit.ProgressDate
            select new { credit.Id, credit.EmployeeId, credit.ProgressDate, credit.Value, target.KpiDefinitionId, lead.BusinessCampaignId, AssignedAt = lead.AssignedAt!.Value })
            .ToListAsync(ct);

        return matches
            .Where(m => DateOnly.FromDateTime(m.AssignedAt.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime) <= m.ProgressDate)
            .GroupBy(m => m.Id)
            .Select(g => g.OrderByDescending(m => m.AssignedAt).ThenBy(m => m.BusinessCampaignId).First())
            .Select(m => new CampaignCifCredit(m.BusinessCampaignId, m.KpiDefinitionId, m.EmployeeId, m.Value))
            .ToList();
    }
}
