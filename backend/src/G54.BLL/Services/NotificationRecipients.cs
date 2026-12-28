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
        => EmployeesInRolesAsync(db.UserRoles, AdminRoleCodes, null, ct);

    public static Task<List<Guid>> ActiveBranchManagersAsync(AppDbContext db, CancellationToken ct = default)
        => EmployeesInRolesAsync(db.UserRoles, BranchManagerRoleCodes, null, ct);

    public static Task<List<Guid>> ActiveVerifiersAsync(AppDbContext db, CancellationToken ct = default)
        => EmployeesInRolesAsync(db.UserRoles, VerifierRoleCodes, null, ct);

    public static Task<List<Guid>> ActiveDepartmentManagersAsync(AppDbContext db, Guid departmentId, CancellationToken ct = default)
        => ManagersOfDepartmentAsync(db.UserRoles, departmentId, ct);

    public static Task<List<Guid>> ManagersOfDepartmentAsync(IQueryable<UserRole> userRoles, Guid departmentId, CancellationToken ct = default)
        => EmployeesInRolesAsync(userRoles, DeptManagerRoleCodes, departmentId, ct);

    /// <summary>The managers of one branch. The account role follows the job position, so the position is enough.</summary>
    public static Task<List<Guid>> ManagersOfBranchAsync(IQueryable<Employee> employees, Guid branchId, CancellationToken ct = default)
        => employees.AsNoTracking()
            .Where(e => e.DepartmentId == branchId
                && e.Status == EmployeeStatus.Active
                && e.JobPosition != null
                && e.JobPosition.Code == JobPositionCodes.BranchManager)
            .Select(e => e.Id)
            .ToListAsync(ct);

    private static async Task<List<Guid>> EmployeesInRolesAsync(
        IQueryable<UserRole> userRoles,
        IReadOnlyCollection<string> roleCodes,
        Guid? departmentId,
        CancellationToken ct)
    {
        var query = userRoles.AsNoTracking()
            .Where(ur => roleCodes.Contains(ur.Role.Code)
                && ur.Role.Status == RecordStatus.Active
                && !ur.Account.IsLocked
                && ur.Account.Employee.Status == EmployeeStatus.Active);

        if (departmentId.HasValue)
        {
            query = query.Where(ur => ur.Account.Employee.DepartmentId == departmentId.Value);
        }

        return await query
            .Select(ur => ur.Account.EmployeeId)
            .Distinct()
            .ToListAsync(ct);
    }
}
