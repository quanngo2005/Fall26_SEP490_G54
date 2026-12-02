using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;

namespace G54.UnitTests;

internal static class CampaignTestAccess
{
    public static CampaignAccess All(AppDbContext db) =>
        new(db, new FakePermissionService(null, new UserPermissionDto("*", "*", "All", "FULL_ACCESS")));
}
