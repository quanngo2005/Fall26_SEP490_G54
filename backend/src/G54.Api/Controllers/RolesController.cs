using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Admin;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

[ApiController]
[Authorize]
[Route("roles")]
[HasPermission("role", "update", "System")]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
public sealed class RolesController(IRolePermissionService service) : ControllerBase
{
    [HttpGet("{roleId:guid}/accounts")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<RoleAccountDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<RoleAccountDto>>>> GetRoleAccounts(
        Guid roleId,
        CancellationToken cancellationToken)
    {
        var accounts = await service.GetRoleAccountsAsync(roleId, cancellationToken);
        return Ok(ApiResponse.Ok(accounts, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{roleId:guid}/permission-matrix")]
    [ProducesResponseType<ApiResponse<RolePermissionMatrixDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<RolePermissionMatrixDto>>> GetPermissionMatrix(
        Guid roleId,
        CancellationToken cancellationToken)
    {
        var matrix = await service.GetPermissionMatrixAsync(roleId, cancellationToken);
        return Ok(ApiResponse.Ok(matrix, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("{roleId:guid}/permission-matrix")]
    [ProducesResponseType<ApiResponse<RolePermissionMatrixDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<RolePermissionMatrixDto>>> UpdatePermissionMatrix(
        Guid roleId,
        [FromBody] UpdateRolePermissionMatrixRequestDto request,
        CancellationToken cancellationToken)
    {
        var matrix = await service.UpdatePermissionMatrixAsync(roleId, request, cancellationToken);
        return Ok(ApiResponse.Ok(matrix, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{roleId:guid}/history")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<RoleAuditHistoryItemDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<RoleAuditHistoryItemDto>>>> GetRoleHistory(
        Guid roleId,
        CancellationToken cancellationToken)
    {
        var history = await service.GetRoleHistoryAsync(roleId, cancellationToken);
        return Ok(ApiResponse.Ok(history, traceId: HttpContext.TraceIdentifier));
    }
}
