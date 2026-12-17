using G54.Api.Authorization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Appeal;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>
/// Appeal API (2-type, 2-level workflow: Employee -> DM -> BM / QA). Contract: docs/api/APPEAL_CONTRACT.md.
/// Errors are raised as AppException by the service and mapped by GlobalExceptionHandler.
/// </summary>
[ApiController]
[Authorize]
[Route("")]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
public sealed class AppealsController(IAppealService appealService) : ControllerBase
{
    /// <summary>10 files of up to 25 MB plus room for the other form fields; raised only for appeal uploads.</summary>
    private const long MaxAppealRequestBytes = (10 * StorageService.DefaultMaxFileSizeBytes) + (1024 * 1024);

    [HttpGet("evaluations/{evaluationId:guid}/appeals/eligible-works")]
    [HasPermission("evaluation", "read", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<EligibleAppealWorkDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EligibleAppealWorkDto>>>> GetEligibleWorks(
        Guid evaluationId,
        [FromQuery] string? search,
        CancellationToken cancellationToken)
    {
        var result = await appealService.GetEligibleWorksAsync(evaluationId, User.GetRequiredUserId(), search, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("evaluations/{evaluationId:guid}/appeals/eligible-risk-events")]
    [HasPermission("evaluation", "read", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<IReadOnlyList<AppealRiskEventDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AppealRiskEventDto>>>> GetEligibleRiskEvents(
        Guid evaluationId,
        CancellationToken cancellationToken)
    {
        var result = await appealService.GetEligibleRiskEventsAsync(evaluationId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("evaluations/{evaluationId:guid}/appeals")]
    [HasPermission("evaluation", "read", PermissionScopes.Own)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxAppealRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxAppealRequestBytes)]
    [ProducesResponseType<ApiResponse<AppealDetailDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<AppealDetailDto>>> CreateEvaluationAppeal(
        Guid evaluationId,
        [FromForm] CreateEvaluationAppealRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await appealService.CreateEvaluationAppealAsync(evaluationId, User.GetRequiredUserId(), request, cancellationToken);
        var response = ApiResponse.Ok(
            result,
            SuccessMessages.GetMessage(SuccessMessages.Created),
            HttpContext.TraceIdentifier);

        return CreatedAtAction(nameof(GetAppealById), new { id = result.Id }, response);
    }

    [HttpPost("appeals/{id:guid}/withdraw")]
    [ProducesResponseType<ApiResponse<AppealDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AppealDetailDto>>> WithdrawAppeal(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await appealService.WithdrawAppealAsync(id, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("appeals/{id:guid}/dm-review")]
    [HasPermission("verification", "decide", PermissionScopes.Dept)]
    [ProducesResponseType<ApiResponse<AppealDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<AppealDetailDto>>> DmReviewAppeal(
        Guid id,
        [FromBody] DmReviewAppealRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await appealService.DmReviewAppealAsync(id, User.GetRequiredUserId(), request, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("appeals/{id:guid}/qa-decision")]
    [HasPermission("risk_event", "reverse", PermissionScopes.All)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxAppealRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxAppealRequestBytes)]
    [ProducesResponseType<ApiResponse<AppealDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<AppealDetailDto>>> QaDecideAppeal(
        Guid id,
        [FromForm] QaDecideAppealRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await appealService.QaDecideAppealAsync(id, User.GetRequiredUserId(), request, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("appeals/{id:guid}/bm-reject")]
    [HasPermission("verification", "decide", PermissionScopes.Branch)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxAppealRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxAppealRequestBytes)]
    [ProducesResponseType<ApiResponse<AppealDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<AppealDetailDto>>> BmRejectAppeal(
        Guid id,
        [FromForm] BmRejectAppealRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await appealService.BmRejectAppealAsync(id, User.GetRequiredUserId(), request, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("appeals/work/submit-to-head-office")]
    [HasPermission("verification", "decide", PermissionScopes.Branch)]
    [ProducesResponseType<ApiResponse<HeadOfficeSyncResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<HeadOfficeSyncResultDto>>> SubmitWorkAppealsToHeadOffice(
        [FromBody] SubmitWorkAppealsToHeadOfficeRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await appealService.SubmitWorkAppealsToHeadOfficeAsync(User.GetRequiredUserId(), request, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("appeals")]
    [ProducesResponseType<ApiResponse<PagedResult<AppealListItemDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<PagedResult<AppealListItemDto>>>> GetAppeals(
        [FromQuery] AppealFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await appealService.GetAppealsAsync(User.GetRequiredUserId(), filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("appeals/{id:guid}")]
    [ProducesResponseType<ApiResponse<AppealDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<AppealDetailDto>>> GetAppealById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await appealService.GetAppealByIdAsync(id, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }
}
