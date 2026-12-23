using System;
using System.Threading;
using System.Threading.Tasks;
using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Dashboard;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>
/// Operational Personal / Home Dashboard endpoints (SCR-HOME-01).
/// Serves KPI progress cards for employee roles.
/// Contract: docs/api/MY_DASHBOARD_PROGRESS_CARD_CONTRACT.md.
/// </summary>
[ApiController]
[Route("my-dashboard")]
[Authorize]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
public sealed class MyDashboardController(IMyDashboardService service) : ControllerBase
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>
    /// Gets the operational monthly or quarterly KPI progress card for the calling employee.
    /// </summary>
    [HttpGet("progress-card")]
    [ProducesResponseType<ApiResponse<MyProgressCardDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<MyProgressCardDto>>> GetProgressCard(
        [FromQuery] MyProgressCardQueryDto query,
        CancellationToken cancellationToken)
    {
        var result = await service.GetMyProgressCardAsync(User.GetRequiredUserId(), query, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("sales")]
    [ProducesResponseType<ApiResponse<MySalesDashboardDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<MySalesDashboardDto>>> GetSales(
        [FromQuery] Guid? periodId, CancellationToken cancellationToken)
    {
        var result = await service.GetSalesAsync(User.GetRequiredUserId(), periodId, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>
    /// Exports the caller's own sales dashboard (KPIs per scope and the 6-month trend) to an Excel workbook (`.xlsx`).
    /// </summary>
    [HttpGet("sales/export")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, ExcelContentType)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ExportSales([FromQuery] Guid? periodId, CancellationToken cancellationToken)
    {
        var file = await service.ExportSalesAsync(User.GetRequiredUserId(), periodId, cancellationToken);
        return File(file.Content, ExcelContentType, file.FileName);
    }

    [HttpGet("sales/kpis/{kpiId:guid}")]
    [ProducesResponseType<ApiResponse<MySalesKpiDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<MySalesKpiDetailDto>>> GetSalesKpi(
        [FromRoute] Guid kpiId, [FromQuery] Guid? periodId, CancellationToken cancellationToken)
    {
        var result = await service.GetSalesKpiAsync(User.GetRequiredUserId(), periodId, kpiId, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}

