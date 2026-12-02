using G54.BLL.Common.Constants;

namespace G54.BLL.Services.Import.EmployeeOrganization;

/// <summary>
/// Maps a template "Vị trí" code to the <c>job_position.code</c> and the role code its account must hold.
/// The role of an account always follows its job position through this mapping.
/// </summary>
public static class PositionMapping
{
    private static readonly Dictionary<string, (string JobPositionCode, string RoleCode)> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TELLER"] = (JobPositionCodes.Teller, RoleCodes.Employee),
        ["SALES_OFFICER"] = (JobPositionCodes.Sales, RoleCodes.Employee),
        ["TELLER_MANAGER"] = (JobPositionCodes.TellerManager, RoleCodes.DeptManager),
        ["SALES_MANAGER"] = (JobPositionCodes.SalesManager, RoleCodes.DeptManager),
        ["PGD_DIRECTOR"] = (JobPositionCodes.PgdDirector, RoleCodes.DeptManager),
        ["BRANCH_MANAGER"] = (JobPositionCodes.BranchManager, RoleCodes.BranchManager),
        ["QA"] = (JobPositionCodes.Qa, RoleCodes.Verifier),
        ["HR_OFFICER"] = (JobPositionCodes.HrOfficer, RoleCodes.HrOfficer),
        ["SYS_ADMIN"] = (JobPositionCodes.SysAdmin, RoleCodes.SystemAdmin),
    };

    /// <summary>Template codes in dropdown order.</summary>
    public static IReadOnlyList<string> Codes { get; } = [.. Map.Keys];

    public static bool IsKnown(string code) => Map.ContainsKey(code);

    public static (string JobPositionCode, string RoleCode) Resolve(string code) => Map[code];

    /// <summary>The role an account gets for a <c>job_position.code</c>, or null when the position has no mapping.</summary>
    public static string? RoleCodeFor(string jobPositionCode)
    {
        // Employees still on the retired generic manager position keep the manager role until they are moved.
        if (string.Equals(jobPositionCode, JobPositionCodes.DeptManager, StringComparison.OrdinalIgnoreCase))
        {
            return RoleCodes.DeptManager;
        }

        foreach (var (position, role) in Map.Values)
        {
            if (string.Equals(position, jobPositionCode, StringComparison.OrdinalIgnoreCase))
            {
                return role;
            }
        }

        return null;
    }
}
