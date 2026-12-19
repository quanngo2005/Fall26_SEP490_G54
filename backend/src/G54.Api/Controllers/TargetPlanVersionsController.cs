using G54.Api.Authorization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>
/// Versions of a published year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan: new version, edit, impact,
/// apply"): the BM copies the version in effect, edits it, previews the impact and applies it.
/// </summary>
[ApiController]
[Route("target-assignments/year-plan/versions")]
[HasPermission("target", "manage", PermissionScopes.Dept)]
public sealed class TargetPlanVersionsController(ITargetPlanVersionService versions) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ApiResponse<TargetPlanVersionDetailDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionDetailDto>>> Create(
        [FromBody] CreateTargetPlanVersionRequest request, CancellationToken cancellationToken)
    {
        var result = await versions.CreateAsync(request, User.GetRequiredUserId(), cancellationToken);
        var response = new ApiResponse<TargetPlanVersionDetailDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            Message = SuccessMessages.GetMessage(SuccessMessages.Created),
            TraceId = HttpContext.TraceIdentifier,
        };
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpGet("{versionId:guid}")]
    [ProducesResponseType<ApiResponse<TargetPlanVersionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionDetailDto>>> Get(Guid versionId, CancellationToken cancellationToken)
    {
        var result = await versions.GetAsync(versionId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanVersionDetailDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("{versionId:guid}/cells")]
    [ProducesResponseType<ApiResponse<TargetPlanVersionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionDetailDto>>> SaveCells(
        Guid versionId, [FromBody] SaveTargetPlanVersionCellsRequest request, CancellationToken cancellationToken)
    {
        var result = await versions.SaveCellsAsync(versionId, request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanVersionDetailDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpDelete("{versionId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid versionId, CancellationToken cancellationToken)
    {
        await versions.DeleteAsync(versionId, User.GetRequiredUserId(), cancellationToken);
        return NoContent();
    }

    [HttpGet("{versionId:guid}/impact")]
    [ProducesResponseType<ApiResponse<TargetPlanVersionImpactDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionImpactDto>>> GetImpact(Guid versionId, CancellationToken cancellationToken)
    {
        var result = await versions.GetImpactAsync(versionId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanVersionImpactDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("{versionId:guid}/apply")]
    [ProducesResponseType<ApiResponse<TargetPlanVersionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionDetailDto>>> Apply(
        Guid versionId, [FromBody] ApplyTargetPlanVersionRequest request, CancellationToken cancellationToken)
    {
        var result = await versions.ApplyAsync(versionId, request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanVersionDetailDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
