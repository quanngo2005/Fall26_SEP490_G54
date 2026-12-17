namespace G54.BLL.Dtos.Admin;

/// <summary>Operational summary returned by <c>GET /admin-dashboard</c> (docs/api/ADMIN_DASHBOARD_CONTRACT.md).</summary>
public sealed record AdminDashboardDto(
    DateTimeOffset AsOf,
    AdminAccountOverviewDto Accounts,
    AdminCatalogOverviewDto Catalog,
    AdminImportOverviewDto Imports,
    IReadOnlyList<AdminAuditLogItemDto> RecentAuditLogs);

public sealed record AdminAccountOverviewDto(
    int TotalCount,
    int ActiveCount,
    int LockedCount,
    int TerminatedCount,
    int EmployeesWithoutAccountCount,
    IReadOnlyList<AdminBranchAccountCountDto> ByBranch,
    IReadOnlyList<AdminRoleAccountCountDto> ByRole);

public sealed record AdminBranchAccountCountDto(
    Guid? BranchId,
    string? BranchCode,
    string? BranchName,
    int ActiveCount,
    int LockedCount);

public sealed record AdminRoleAccountCountDto(
    Guid RoleId,
    string RoleCode,
    string RoleName,
    int AccountCount,
    IReadOnlyList<AdminRoleBranchCountDto> ByBranch);

public sealed record AdminRoleBranchCountDto(
    Guid BranchId,
    int AccountCount);

public sealed record AdminCatalogOverviewDto(
    AdminApprovalStatusCountsDto Kpis,
    AdminApprovalStatusCountsDto EvaluationProfiles,
    AdminWorkTypeOverviewDto WorkTypes);

public sealed record AdminApprovalStatusCountsDto(
    int TotalCount,
    int ActiveCount,
    int DraftCount,
    int PendingApprovalCount,
    int RejectedCount);

public sealed record AdminWorkTypeOverviewDto(
    int TotalCount,
    int ActiveCount,
    int UnassignedPositionCount);

public sealed record AdminImportOverviewDto(
    int TotalBatches,
    int BatchesWithErrors,
    int TotalErrorRows,
    AdminLatestImportBatchDto? LatestBatch);

public sealed record AdminLatestImportBatchDto(
    Guid Id,
    string FileType,
    string FileName,
    int TotalRows,
    int ImportedRows,
    int ErrorRows,
    DateTimeOffset ImportedAt);

public sealed record AdminAuditLogItemDto(
    Guid Id,
    string EntityName,
    string EntityId,
    string Action,
    string? ActorName,
    DateTimeOffset OccurredAt,
    IReadOnlyList<string>? ChangedColumns);
