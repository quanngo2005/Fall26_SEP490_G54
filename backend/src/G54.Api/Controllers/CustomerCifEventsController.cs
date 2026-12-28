using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.CustomerCifEvent;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

// KPI-CALC P3D-06: accept opening evidence under verification decision scope.
[ApiController]
[Authorize]
[Route("customer-cif-events")]
public sealed class CustomerCifEventsController(ICustomerKpiCreditService service) : ControllerBase
{
    [HttpPost]
    [HasPermission("verification", "decide", "Dept")]
    [ProducesResponseType<ApiResponse<CustomerCifEventResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CustomerCifEventResultDto>>> RecordCifOpening(
        [FromBody] RecordCifOpeningRequestDto request, CancellationToken ct)
    {
        var result = await service.RecordCifOpeningAsync(request, User.GetRequiredUserId(), ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    // KPI-CALC CT14: revoke opening evidence and reverse its NEW_CUST credit.
    [HttpPost("credits/{creditId:guid}/reversal")]
    [HasPermission("verification", "decide", "Dept")]
    [ProducesResponseType<ApiResponse<CustomerCifEventResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CustomerCifEventResultDto>>> ReverseCredit(
        Guid creditId, [FromBody] ReverseCifCreditRequestDto request, CancellationToken ct)
    {
        var result = await service.ReverseCreditAsync(creditId, request, User.GetRequiredUserId(), ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
