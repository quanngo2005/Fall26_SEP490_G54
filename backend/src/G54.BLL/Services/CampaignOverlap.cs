using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Finds customers also worked by another running campaign with the same product (docs/api/CAMPAIGN_CONTRACT.md §5.9). A
/// warning only. Campaigns of another branch are left out, so it never tells who else knows the customer.
/// </summary>
internal static class CampaignOverlap
{
    /// <summary>Campaign names by CIF; a CIF without another campaign has no entry.</summary>
    public static async Task<Dictionary<string, IReadOnlyList<string>>> LoadAsync(
        AppDbContext db, Guid campaignId, IEnumerable<string?> cifs, CancellationToken cancellationToken)
    {
        var wanted = cifs.OfType<string>().Distinct().ToList();
        var ownerId = await db.BusinessCampaigns.Where(c => c.Id == campaignId).Select(c => c.OwnerDepartmentId).FirstOrDefaultAsync(cancellationToken);
        if (wanted.Count == 0 || ownerId is not { } owner)
        {
            return [];
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var branch = hierarchy.Subtree(hierarchy.BranchRoot(owner));
        var products = db.CampaignWorkTypes.Where(t => t.BusinessCampaignId == campaignId).Select(t => t.WorkTypeId);
        var rows = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.CustomerCif != null && wanted.Contains(c.CustomerCif)
                && c.BusinessCampaignId != campaignId
                && c.ContactStatus != CampaignContactStatus.Lost
                && c.BusinessCampaign.Status == BusinessCampaignStatus.Running
                && c.BusinessCampaign.OwnerDepartmentId != null && branch.Contains(c.BusinessCampaign.OwnerDepartmentId.Value)
                && c.BusinessCampaign.CampaignWorkTypes.Any(t => products.Contains(t.WorkTypeId)))
            .Select(c => new { Cif = c.CustomerCif!, c.BusinessCampaign.Name })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.Cif)
            .ToDictionary(g => g.Key, IReadOnlyList<string> (g) => g.Select(r => r.Name).Distinct().Order(StringComparer.Ordinal).ToList());
    }
}
