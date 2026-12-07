namespace G54.BLL.Services;

public static class SidebarCatalog
{
    public static IReadOnlySet<string> Routes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "",
        "/home",
        "/my-work",
        "/queue-counter",
        "/queue-lobby",
        "/my-targets",
        "/my-evaluation",
        "/evaluations",
        "/departments",
        "/department-performance",
        "/branch-performance",
        "/branch-performance/evaluations",
        "/employee-detail",
        "/employee-profile",
        "/work-types",
        "/business-objectives",
        "/evaluation-profiles",
        "/work-type-detail",
        "/review-verify",
        "/appeals",
        "/notifications",
        "/reconciliations",
        "/data-import",
        "/import-history",
        "/kpi-definitions",
        "/campaigns",
        "/target-overview",
        "/target-setup",
        "/sidebar-settings",
        "/system-parameters",
        "/ranking-studio",
        "/roles",
        "/user-accounts",
        "/audit-logs",
    };

    public static IReadOnlySet<string> AdminOnlyRoutes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "/sidebar-settings",
        "/system-parameters",
        "/ranking-studio",
        "/roles",
        "/user-accounts",
        "/audit-logs",
    };

    public static IReadOnlyDictionary<string, string[]> Defaults { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["employee"] = ["overview", "queueCounter", "myWork", "mySubmissions", "myCampaigns", "myPerformance", "myTargets", "appeals", "notifications", "myProfile"],
        ["departmentManager"] = ["overview", "queueLobby", "employees", "teamWork", "handoverDelegation", "reviewVerify", "reconciliation", "myPerformance", "teamPerformance", "departmentPerformance", "businessObjectives", "targetOverview", "targetsAndCampaigns", "appeals", "notifications", "myProfile"],
        ["branchManager"] = ["overview", "queueLobby", "organization", "departments", "jobPositions", "reportingLines", "myWork", "branchWork", "handoverDelegation", "reviewVerify", "reconciliation", "branchPerformance", "departmentPerformance", "businessObjectives", "targetPlan", "targetOverview", "targetsAndCampaigns", "kpiDefinitions", "evaluationProfiles", "workTypes", "appeals", "notifications", "myProfile"],
        ["hr"] = ["overview", "employees", "organization", "departments", "jobPositions", "reportingLines", "employeeData", "appeals", "notifications", "myProfile"],
        ["qa"] = ["overview", "dataImport", "importHistory", "reconciliation", "verificationQueue", "appeals", "riskEvents", "notifications", "myProfile"],
        ["admin"] = ["overview", "accounts", "rolesPermissions", "accessPolicies", "businessObjectives", "workTypes", "kpiDefinitions", "evaluationProfiles", "systemConfiguration", "systemParameters", "rankingStudio", "systemAudit", "dataImport", "importHistory", "notifications", "myProfile"],
    };

    public static IReadOnlySet<string> ItemIds { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "overview", "queueLobby", "queueCounter", "myWork", "mySubmissions", "myCampaigns", "myTargets", "myPerformance", "notifications", "myProfile", "employees", "organization",
        "departments", "jobPositions", "reportingLines", "employeeData", "teamWork", "handoverDelegation",
        "reviewVerify", "reconciliation", "dataImport", "importHistory", "teamPerformance", "targetsAndCampaigns", "targetPlan", "targetOverview", "branchWork", "branchPerformance", "departmentPerformance",
        "appeals", "reportingStructure", "verificationQueue", "escalatedCases", "auditReview", "riskEvents", "reportsAnalytics", "accounts",
        "rolesPermissions", "accessPolicies", "systemConfiguration", "systemParameters", "rankingStudio", "systemAudit", "tasks", "personalKpis", "review", "positions",
        "kpiDefinitions", "evaluationProfiles", "workTypes", "businessObjectives", "targets", "reports", "audit", "users", "settings",
    };

    public static IReadOnlySet<string> Children { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "departments", "jobPositions", "reportingLines",
    };

    public static string? MapRole(string code) => G54.BLL.Common.Constants.RoleCodes.Workspace(code);
}
