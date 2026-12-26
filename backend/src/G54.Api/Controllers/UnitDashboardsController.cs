using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.UnitDashboard;
using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>
/// Read-only management dashboard of a department or a branch (home page of DM and BM).
/// Contract: docs/api/UNIT_DASHBOARD_CONTRACT.md. The service limits the caller to their own unit.
/// </summary>
[ApiController]
[Route("unit-dashboards")]
[HasPermission("evaluation", "read", "Dept")]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
public sealed class UnitDashboardsController(IUnitDashboardService service) : ControllerBase
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>The caller's own unit: the branch for a branch-wide role, else the department.</summary>
    [HttpGet("me")]
    [ProducesResponseType<ApiResponse<UnitDashboardDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<UnitDashboardDto>>> GetMine([FromQuery] string? period, CancellationToken cancellationToken)
    {
        var result = await service.GetAsync(User.GetRequiredUserId(), null, period, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{unitId:guid}")]
    [ProducesResponseType<ApiResponse<UnitDashboardDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<UnitDashboardDto>>> Get(
        Guid unitId, [FromQuery] string? period, CancellationToken cancellationToken)
    {
        var result = await service.GetAsync(User.GetRequiredUserId(), unitId, period, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{unitId:guid}/trend")]
    [ProducesResponseType<ApiResponse<UnitDashboardTrendDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<UnitDashboardTrendDto>>> GetTrend(
        Guid unitId, [FromQuery] string? period, CancellationToken cancellationToken)
    {
        var result = await service.GetTrendAsync(User.GetRequiredUserId(), unitId, period, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>The same figures as the screen, as an Excel workbook (`.xlsx`).</summary>
    [HttpGet("{unitId:guid}/export")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, ExcelContentType)]
    public async Task<IActionResult> Export(Guid unitId, [FromQuery] string? period, CancellationToken cancellationToken)
    {
        var file = await service.ExportAsync(User.GetRequiredUserId(), unitId, period, cancellationToken);
        return File(file.Content, ExcelContentType, file.FileName);
    }
}
