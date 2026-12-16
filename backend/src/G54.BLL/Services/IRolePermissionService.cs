using G54.BLL.Dtos.Admin;

namespace G54.BLL.Services;

public interface IRolePermissionService
{
    Task<IReadOnlyList<RoleAccountDto>> GetRoleAccountsAsync(
        Guid roleId,
        CancellationToken cancellationToken = default);

    Task<RolePermissionMatrixDto> GetPermissionMatrixAsync(
        Guid roleId,
        CancellationToken cancellationToken = default);

    Task<RolePermissionMatrixDto> UpdatePermissionMatrixAsync(
        Guid roleId,
        UpdateRolePermissionMatrixRequestDto request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RoleAuditHistoryItemDto>> GetRoleHistoryAsync(
        Guid roleId,
        CancellationToken cancellationToken = default);
}
