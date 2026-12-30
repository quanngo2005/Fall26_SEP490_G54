using G54.BLL.Common.Exceptions;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Whose Core transactions a manager may settle: the departments their <c>verification:decide</c> covers.</summary>
/// <param name="InScope">Null = every department.</param>
internal sealed record VerificationScope(Guid EmployeeId, HashSet<Guid>? InScope, DepartmentHierarchy Hierarchy)
{
    public static async Task<VerificationScope> ResolveAsync(
        AppDbContext db, IPermissionService permissions, Guid accountId, CancellationToken ct)
    {
        var caller = await db.Accounts.AsNoTracking()
            .Where(a => a.Id == accountId && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => new { a.EmployeeId, a.Employee.DepartmentId })
            .FirstOrDefaultAsync(ct)
            ?? throw new UnauthorizedException("Không xác định được nhân sự từ tài khoản hiện tại.");
        var level = AccessScope.LevelFor(await permissions.GetEffectivePermissionsAsync(accountId, ct), "verification", "decide");
        if (level < AccessScope.DeptLevel)
        {
            throw OutOfScope();
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), ct);
        return new VerificationScope(caller.EmployeeId, AccessScope.DepartmentsInScope(level, caller.DepartmentId, hierarchy), hierarchy);
    }

    public static ForbiddenException OutOfScope() => new("Giao dịch nằm ngoài phạm vi phòng ban bạn được duyệt.");
}
