using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.LedgerAdjustment;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

// KPI-CALC F5: docs/api/LEDGER_ADJUSTMENT_CONTRACT.md
[ApiController]
[Authorize]
[Route("verified-results")]
public sealed class LedgerAdjustmentsController(ILedgerAdjustmentService service) : ControllerBase
{
    [HttpPost("{resultId:guid}/adjustments")]
    [HasPermission("verification", "decide", "Dept")]
    [ProducesResponseType<ApiResponse<LedgerAdjustmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<LedgerAdjustmentDto>>> Adjust(
        Guid resultId, [FromBody] LedgerAdjustmentRequestDto request, CancellationToken ct)
    {
        var result = await service.AdjustAsync(resultId, request, User.GetRequiredUserId(), ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
