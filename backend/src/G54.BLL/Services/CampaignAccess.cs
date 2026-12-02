using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Applies effective campaign permissions to the owning department of each campaign.</summary>
public sealed class CampaignAccess(AppDbContext db, IPermissionService permissions)
{
    internal async Task<Scope> ResolveAsync(Guid accountId, string action, CancellationToken cancellationToken)
    {
        var grants = await permissions.GetEffectivePermissionsAsync(accountId, cancellationToken);
        var level = grants.Any(p => p.Code == "FULL_ACCESS" || (p.Resource == "*" && p.Action == "*"))
            ? AccessScope.AllLevel
            : AccessScope.LevelFor(grants, "campaign", action);
        if (level >= AccessScope.AllLevel || level < AccessScope.DeptLevel)
        {
            return new Scope(level, null);
        }

        var departmentId = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => (Guid?)a.Employee.DepartmentId)
            .SingleOrDefaultAsync(cancellationToken);
        if (departmentId is null)
        {
            return new Scope(level, []);
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments, cancellationToken);
        return new Scope(level, AccessScope.DepartmentsInScope(level, departmentId.Value, hierarchy));
    }

    internal async Task<IQueryable<BusinessCampaign>> QueryAsync(
        Guid accountId, string action, string minimumScope, CancellationToken cancellationToken)
    {
        var scope = await ResolveAsync(accountId, action, cancellationToken);
        scope.Require(minimumScope);
        return scope.Filter(db.BusinessCampaigns);
    }

    public async Task RequireCampaignAsync(
        Guid id, Guid accountId, string action, CancellationToken cancellationToken)
    {
        var query = await QueryAsync(accountId, action, PermissionScopes.Dept, cancellationToken);
        if (!await query.AnyAsync(c => c.Id == id, cancellationToken))
        {
            throw new NotFoundException("Chiến dịch", id);
        }
    }

    internal sealed record Scope(int Level, HashSet<Guid>? DepartmentIds)
    {
        public bool CanCreate => Level >= AccessScope.DeptLevel && DepartmentIds is not { Count: 0 };

        public bool CanReview => Level >= AccessScope.BranchLevel && DepartmentIds is not { Count: 0 };

        public void Require(string minimumScope)
        {
            if (Level < PermissionScopes.GetScopeLevel(minimumScope))
            {
                throw new ForbiddenException("Bạn không có quyền thực hiện thao tác này.");
            }
        }

        public bool Contains(Guid? departmentId) =>
            Level >= AccessScope.AllLevel || (departmentId.HasValue && DepartmentIds?.Contains(departmentId.Value) == true);

        public IQueryable<BusinessCampaign> Filter(IQueryable<BusinessCampaign> campaigns)
        {
            if (DepartmentIds is null)
            {
                return Level >= AccessScope.AllLevel ? campaigns : campaigns.Where(_ => false);
            }

            return campaigns.Where(c => c.OwnerDepartmentId.HasValue && DepartmentIds.Contains(c.OwnerDepartmentId.Value));
        }
    }
}
