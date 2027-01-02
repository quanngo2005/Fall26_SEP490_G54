using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;

namespace G54.UnitTests;

internal static class CampaignTestAccess
{
    public static CampaignAccess All(AppDbContext db) =>
        new(db, new FakePermissionService(null, new UserPermissionDto("*", "*", "All", "FULL_ACCESS")));

    /// <summary>A department manager: reads and manages the campaigns of their own department.</summary>
    public static CampaignAccess Dept(AppDbContext db) => new(db, new FakePermissionService(
        null,
        new UserPermissionDto("campaign", "read", "Dept", "CAMPAIGN_READ"),
        new UserPermissionDto("campaign", "manage", "Dept", "CAMPAIGN_MANAGE")));
}
