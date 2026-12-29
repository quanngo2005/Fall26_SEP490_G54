using G54.Api.Authorization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>
/// Changes of employee targets waiting for the branch manager (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Change requests").
/// The service only lets someone who manages the branch read and answer them.
/// </summary>
[ApiController]
[Route("target-assignments/change-requests")]
[HasPermission("target", "manage", PermissionScopes.Dept)]
public sealed class TargetChangeRequestsController(IEmployeePeriodService periodService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ApiResponse<IReadOnlyList<TargetChangeRequestDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TargetChangeRequestDto>>>> List([FromQuery] Guid branchId, CancellationToken cancellationToken)
    {
        var result = await periodService.ListBranchRequestsAsync(branchId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<TargetChangeRequestDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{requestId:guid}")]
    [ProducesResponseType<ApiResponse<TargetChangeRequestDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<TargetChangeRequestDetailDto>>> Get(Guid requestId, CancellationToken cancellationToken)
    {
        var result = await periodService.GetRequestAsync(requestId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetChangeRequestDetailDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("{requestId:guid}/approve")]
    [ProducesResponseType<ApiResponse<TargetChangeRequestDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<ApiResponse<TargetChangeRequestDto>>> Approve(
        Guid requestId, [FromBody] DecideTargetChangeRequest request, CancellationToken cancellationToken) =>
        DecideAsync(requestId, true, request, cancellationToken);

    [HttpPost("{requestId:guid}/reject")]
    [ProducesResponseType<ApiResponse<TargetChangeRequestDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<ApiResponse<TargetChangeRequestDto>>> Reject(
        Guid requestId, [FromBody] DecideTargetChangeRequest request, CancellationToken cancellationToken) =>
        DecideAsync(requestId, false, request, cancellationToken);

    private async Task<ActionResult<ApiResponse<TargetChangeRequestDto>>> DecideAsync(
        Guid requestId, bool approve, DecideTargetChangeRequest request, CancellationToken cancellationToken)
    {
        var result = await periodService.DecideRequestAsync(requestId, approve, request.Note, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetChangeRequestDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
