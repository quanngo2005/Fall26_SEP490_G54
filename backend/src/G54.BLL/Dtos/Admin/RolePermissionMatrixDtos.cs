namespace G54.BLL.Dtos.Admin;

public sealed record RoleAccountDto(
    Guid Id,
    string Username,
    string EmployeeCode,
    string FullName,
    string? DepartmentName,
    string Status);

public sealed record RolePermissionItemDto(
    Guid PermissionId,
    string Code,
    string Name,
    string Resource,
    string Action,
    string? Scope,
    bool Locked,
    string? LockReasonCode,
    IReadOnlyList<string> AllowedScopes);

public sealed record RolePermissionModuleDto(
    string Module,
    IReadOnlyList<RolePermissionItemDto> Permissions);

public sealed record RolePermissionMatrixDto(
    Guid RoleId,
    string RoleCode,
    string RoleName,
    long Version,
    IReadOnlyList<RolePermissionModuleDto> Modules);

public sealed record RolePermissionChangeRequestDto(
    Guid PermissionId,
    string? Scope);

public sealed record UpdateRolePermissionMatrixRequestDto(
    long Version,
    IReadOnlyList<RolePermissionChangeRequestDto> Changes);

public sealed record RoleAuditHistoryChangeDto(
    string PermissionCode,
    string PermissionName,
    string? OldScope,
    string? NewScope);

public sealed record RoleAuditHistoryItemDto(
    Guid Id,
    string Action,
    string ActorName,
    DateTimeOffset OccurredAt,
    IReadOnlyList<RoleAuditHistoryChangeDto> Changes);
