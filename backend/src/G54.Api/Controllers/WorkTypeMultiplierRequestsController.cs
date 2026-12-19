using G54.Api.Authorization;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.WorkType;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

[ApiController]
[Route("work-types")]
[Authorize]
public sealed class WorkTypeMultiplierRequestsController(IWorkTypeMultiplierRequestService service) : ControllerBase
{
    [HttpGet("{workTypeId:guid}/multiplier-requests")]
    [HasPermission("work-type", "manage|approve", "All")]
    [ProducesResponseType<ApiResponse<List<MultiplierRequestDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<List<MultiplierRequestDto>>>> History(Guid workTypeId, CancellationToken ct)
    {
        var result = await service.HistoryAsync(workTypeId, User.GetRequiredUserId(), ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("multiplier-requests")]
    [HasPermission("work-type", "approve", "All")]
    [ProducesResponseType<ApiResponse<List<MultiplierRequestDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<List<MultiplierRequestDto>>>> Queue([FromQuery] string? status, CancellationToken ct)
    {
        var result = await service.QueueAsync(status, ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("{workTypeId:guid}/multiplier-requests")]
    [HasPermission("work-type", "manage", "All")]
    [ProducesResponseType<ApiResponse<MultiplierRequestDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<MultiplierRequestDto>>> Create(Guid workTypeId, CreateMultiplierRequestDto dto, CancellationToken ct)
    {
        var result = await service.CreateAsync(workTypeId, User.GetRequiredUserId(), dto, ct);
        return CreatedAtAction(nameof(History), new { workTypeId }, new ApiResponse<MultiplierRequestDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            TraceId = HttpContext.TraceIdentifier,
        });
    }

    [HttpPost("{workTypeId:guid}/multiplier-requests/{requestId:guid}/approve")]
    [HasPermission("work-type", "approve", "All")]
    [ProducesResponseType<ApiResponse<MultiplierRequestDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<MultiplierRequestDto>>> Approve(Guid workTypeId, Guid requestId, CancellationToken ct)
    {
        var result = await service.DecideAsync(workTypeId, requestId, User.GetRequiredUserId(), true, null, ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("{workTypeId:guid}/multiplier-requests/{requestId:guid}/reject")]
    [HasPermission("work-type", "approve", "All")]
    [ProducesResponseType<ApiResponse<MultiplierRequestDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<MultiplierRequestDto>>> Reject(Guid workTypeId, Guid requestId, RejectMultiplierRequestDto dto, CancellationToken ct)
    {
        var result = await service.DecideAsync(workTypeId, requestId, User.GetRequiredUserId(), false, dto.Reason, ct);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
