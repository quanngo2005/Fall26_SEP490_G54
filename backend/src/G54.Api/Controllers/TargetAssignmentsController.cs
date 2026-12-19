using G54.Api.Authorization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAssignment;
using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>Branch / department / employee target allocation. Contract: docs/api/TARGET_ASSIGNMENT_CONTRACT.md.</summary>
[ApiController]
[Route("target-assignments")]
[HasPermission("target", "manage", PermissionScopes.Dept)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
public sealed class TargetAssignmentsController(ITargetAssignmentService service) : ControllerBase
{
    /// <summary>Lists target assignments with optional filters.</summary>
    [HttpGet]
    [ProducesResponseType<ApiResponse<IReadOnlyList<TargetAssignmentDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TargetAssignmentDto>>>> List([FromQuery] TargetAssignmentQueryDto query, CancellationToken cancellationToken)
    {
        var result = await service.ListAsync(User.GetRequiredUserId(), query, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
