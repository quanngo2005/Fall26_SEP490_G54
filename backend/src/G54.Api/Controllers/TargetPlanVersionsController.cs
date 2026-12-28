using G54.Api.Authorization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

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

    /// <summary>Gives KPIs, or departments of a KPI, that the plan in effect does not have, or takes them out of the draft again.</summary>
    [HttpPut("{versionId:guid}/kpis")]
    [ProducesResponseType<ApiResponse<TargetPlanVersionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionDetailDto>>> SaveKpis(
        Guid versionId, [FromBody] SaveTargetPlanVersionKpisRequest request, CancellationToken cancellationToken)
    {
        var result = await versions.SaveKpisAsync(versionId, request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanVersionDetailDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>Puts the file of the issued document (<c>file</c>) on a draft, in place of the one it had.</summary>
    [HttpPut("{versionId:guid}/document")]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<ApiResponse<TargetPlanVersionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionDetailDto>>> SaveDocument(
        Guid versionId, IFormFile? file, CancellationToken cancellationToken)
    {
        var result = await versions.SaveDocumentAsync(versionId, file, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanVersionDetailDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpDelete("{versionId:guid}/document")]
    [ProducesResponseType<ApiResponse<TargetPlanVersionDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<TargetPlanVersionDetailDto>>> DeleteDocument(Guid versionId, CancellationToken cancellationToken)
    {
        var result = await versions.DeleteDocumentAsync(versionId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanVersionDetailDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>The file itself: inline for a PDF or an image, a download for an Office file.</summary>
    [HttpGet("{versionId:guid}/document")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDocument(Guid versionId, CancellationToken cancellationToken)
    {
        var file = await versions.OpenDocumentAsync(versionId, User.GetRequiredUserId(), cancellationToken);
        Response.Headers.CacheControl = "private, no-store";
        // an inline document can never run script in the API origin
        Response.Headers.ContentSecurityPolicy = "sandbox";
        var disposition = new ContentDispositionHeaderValue(file.CanPreview ? "inline" : "attachment");
        disposition.SetHttpFileName(file.FileName);
        Response.Headers.ContentDisposition = disposition.ToString();
        return File(file.Content, file.ContentType, enableRangeProcessing: true);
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
