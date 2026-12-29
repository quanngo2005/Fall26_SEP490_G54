using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Resolves active employee recipients by role or department management scope for automatic notifications.</summary>
internal static class NotificationRecipients
{
    private static readonly string[] AdminRoleCodes = [RoleCodes.SystemAdmin];
    private static readonly string[] BranchManagerRoleCodes = [RoleCodes.BranchManager];
    private static readonly string[] DeptManagerRoleCodes = [RoleCodes.DeptManager];
    private static readonly string[] VerifierRoleCodes = [RoleCodes.Verifier];

    public static Task<List<Guid>> ActiveAdminsAsync(AppDbContext db, CancellationToken ct = default)
        => EmployeesInRolesAsync(db, AdminRoleCodes, departmentIds: null, ct);

    public static Task<List<Guid>> ActiveBranchManagersAsync(AppDbContext db, CancellationToken ct = default)
        => EmployeesInRolesAsync(db, BranchManagerRoleCodes, departmentIds: null, ct);

    /// <summary>Active Branch Managers scoped to the branch root that owns <paramref name="departmentId"/>.</summary>
    public static async Task<List<Guid>> ActiveBranchManagersInBranchAsync(
        AppDbContext db,
        Guid departmentId,
        CancellationToken ct = default)
    {
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), ct);
        if (!hierarchy.Nodes.ContainsKey(departmentId))
        {
            return [];
        }

        var branchRoot = hierarchy.BranchRoot(departmentId);
        var branchScope = hierarchy.Subtree(branchRoot).ToHashSet();
        return await EmployeesInRolesAsync(db, BranchManagerRoleCodes, branchScope, ct);
    }

    public static Task<List<Guid>> ActiveVerifiersAsync(AppDbContext db, CancellationToken ct = default)
        => EmployeesInRolesAsync(db, VerifierRoleCodes, departmentIds: null, ct);

    public static Task<List<Guid>> ActiveDepartmentManagersAsync(AppDbContext db, Guid departmentId, CancellationToken ct = default)
        => EmployeesInRolesAsync(db, DeptManagerRoleCodes, [departmentId], ct);

    /// <summary>
    /// Resolves active direct manager(s) for <paramref name="employee"/>: prefers an active <see cref="Employee.ManagerId"/>,
    /// otherwise falls back to active department managers of the employee's department or nearest ancestor.
    /// </summary>
    public static async Task<List<Guid>> ActiveDirectManagersOrDeptManagersAsync(
        AppDbContext db,
        Employee employee,
        CancellationToken ct = default)
    {
        if (employee.ManagerId is { } managerId && managerId != employee.Id)
        {
            var managerActive = await db.Employees.AsNoTracking()
                .AnyAsync(e => e.Id == managerId && e.Status == EmployeeStatus.Active, ct);
            if (managerActive)
            {
                return [managerId];
            }
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), ct);
        var chain = hierarchy.Nodes.ContainsKey(employee.DepartmentId)
            ? hierarchy.Ancestors(employee.DepartmentId).Select(a => a.Id).Reverse().Prepend(employee.DepartmentId)
            : [employee.DepartmentId];
        foreach (var deptId in chain)
        {
            var managers = (await ActiveDepartmentManagersAsync(db, deptId, ct))
                .Where(id => id != employee.Id)
                .ToList();
            if (managers.Count > 0)
            {
                return managers;
            }
        }

        return [];
    }

    private static async Task<List<Guid>> EmployeesInRolesAsync(
        AppDbContext db,
        IReadOnlyCollection<string> roleCodes,
        IReadOnlyCollection<Guid>? departmentIds,
        CancellationToken ct)
    {
        var query = db.UserRoles.AsNoTracking()
            .Where(ur => roleCodes.Contains(ur.Role.Code)
                && ur.Role.Status == RecordStatus.Active
                && !ur.Account.IsLocked
                && ur.Account.Employee.Status == EmployeeStatus.Active);

        if (departmentIds is not null)
        {
            query = query.Where(ur => departmentIds.Contains(ur.Account.Employee.DepartmentId));
        }

        return await query
            .Select(ur => ur.Account.EmployeeId)
            .Distinct()
            .ToListAsync(ct);
    }
}
