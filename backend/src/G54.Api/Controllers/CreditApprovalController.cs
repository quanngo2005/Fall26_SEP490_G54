using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.CreditApproval;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

// KPI-CALC P3D-01: read as assignee, maintain within verification scope.
[ApiController]
[Authorize]
[Route("works/{workId:guid}/credit-approval")]
[ProducesResponseType<ApiResponse<CreditApprovalDto>>(StatusCodes.Status200OK)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
public sealed class CreditApprovalController(ICreditApprovalService service) : ControllerBase
{
    [HttpGet]
    [HasPermission("work", "read", "Own")]
    public async Task<ActionResult<ApiResponse<CreditApprovalDto>>> Get(Guid workId, CancellationToken ct)
    {
        var result = await service.GetAsync(workId, User.GetRequiredUserId(), ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut]
    [HasPermission("verification", "decide", "Dept")]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CreditApprovalDto>>> Put(
        Guid workId, [FromBody] PutCreditApprovalRequestDto request, CancellationToken ct)
    {
        var result = await service.PutAsync(workId, User.GetRequiredUserId(), request, ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("close")]
    [HasPermission("verification", "decide", "Dept")]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CreditApprovalDto>>> Close(
        Guid workId, [FromBody] CloseCreditApprovalRequestDto request, CancellationToken ct)
    {
        var result = await service.CloseAsync(workId, User.GetRequiredUserId(), request, ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
