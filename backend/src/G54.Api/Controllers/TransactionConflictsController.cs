using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TransactionConflict;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>Transaction codes that came again with another amount or date. Contract: docs/api/LEDGER_ADJUSTMENT_CONTRACT.md.</summary>
[ApiController]
[Route("transaction-conflicts")]
[Authorize]
[HasPermission("verification", "decide", "Dept")]
[ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
public sealed class TransactionConflictsController(ITransactionConflictService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ApiResponse<PagedResult<TransactionConflictDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<TransactionConflictDto>>>> List(
        [FromQuery] TransactionConflictFilterDto filter, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(User.GetRequiredUserId(), filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("{id:guid}/resolve")]
    [ProducesResponseType<ApiResponse<TransactionConflictDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<TransactionConflictDto>>> Resolve(
        Guid id, [FromBody] ResolveTransactionConflictDto request, CancellationToken cancellationToken)
    {
        var result = await service.ResolveAsync(id, User.GetRequiredUserId(), request, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
