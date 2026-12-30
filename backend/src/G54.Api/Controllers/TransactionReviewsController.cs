using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TransactionReview;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>Core rows waiting for a manager. Contract: docs/api/WORK_LIFECYCLE_CONTRACT.md §4.</summary>
[ApiController]
[Route("transaction-reviews")]
[Authorize]
[HasPermission("verification", "decide", "Dept")]
[ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
public sealed class TransactionReviewsController(ITransactionReviewService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ApiResponse<PagedResult<TransactionReviewDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<TransactionReviewDto>>>> List(
        [FromQuery] TransactionReviewFilterDto filter, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(User.GetRequiredUserId(), filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("{importedTransactionId:guid}/resolve")]
    [ProducesResponseType<ApiResponse<TransactionReviewDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<TransactionReviewDto>>> Resolve(
        Guid importedTransactionId, [FromBody] ResolveTransactionReviewDto request, CancellationToken cancellationToken)
    {
        var result = await service.ResolveAsync(importedTransactionId, User.GetRequiredUserId(), request, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
