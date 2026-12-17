using G54.Api.Authorization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Admin;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>System Administrator home dashboard API. Contract: docs/api/ADMIN_DASHBOARD_CONTRACT.md.</summary>
[ApiController]
[Authorize]
[Route("admin-dashboard")]
[HasPermission("role", "update", PermissionScopes.All)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
public sealed class AdminDashboardController(IAdminDashboardService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ApiResponse<AdminDashboardDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<AdminDashboardDto>>> GetSummary(CancellationToken cancellationToken)
    {
        var summary = await service.GetSummaryAsync(cancellationToken);
        return Ok(ApiResponse.Ok(summary, traceId: HttpContext.TraceIdentifier));
    }
}
