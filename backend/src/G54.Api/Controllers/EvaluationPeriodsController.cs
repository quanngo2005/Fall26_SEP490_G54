using G54.Api.Authorization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.EvaluationPeriod;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>
/// Evaluation period lifecycle: create (OPEN), close (OPEN → IN_REVIEW), lock by hand (LOCKED), and listing/detail queries.
/// Contract: docs/api/EVALUATION_PERIOD_CONTRACT.md.
/// </summary>
[ApiController]
[Route("evaluation-periods")]
[Authorize]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
public sealed class EvaluationPeriodsController(IEvaluationPeriodService service) : ControllerBase
{
    [HttpGet]
    [HasPermission("evaluation", "read", PermissionScopes.Branch)]
    [ProducesResponseType<ApiResponse<PagedResult<EvaluationPeriodItemDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<PagedResult<EvaluationPeriodItemDto>>>> GetPeriods(
        [FromQuery] EvaluationPeriodFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await service.GetPeriodsAsync(filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{id:guid}")]
    [HasPermission("evaluation", "read", PermissionScopes.Branch)]
    [ProducesResponseType<ApiResponse<EvaluationPeriodItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<EvaluationPeriodItemDto>>> GetPeriodById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await service.GetByIdAsync(id, cancellationToken);
        if (result is null)
        {
            return NotFound(ApiResponse.Fail(
                ErrorCodes.NotFound,
                "Không tìm thấy kỳ đánh giá yêu cầu.",
                traceId: HttpContext.TraceIdentifier,
                status: StatusCodes.Status404NotFound));
        }

        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost]
    [HasPermission("evaluation", "finalize", PermissionScopes.Branch)]
    [ProducesResponseType<ApiResponse<EvaluationPeriodStatusDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<EvaluationPeriodStatusDto>>> CreatePeriod(
        [FromBody] CreateEvaluationPeriodRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        var response = new ApiResponse<EvaluationPeriodStatusDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            Message = SuccessMessages.GetMessage(SuccessMessages.Created),
            TraceId = HttpContext.TraceIdentifier,
        };
        return StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>Creates the full period tree of a year (year, 2 half-years, 4 quarters) so its targets can be imported.</summary>
    [HttpPost("years")]
    [HasPermission("target", "manage", "Branch")]
    [ProducesResponseType<ApiResponse<CreateYearPeriodsResultDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<CreateYearPeriodsResultDto>>> CreateYear(
        [FromBody] CreateYearPeriodsRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await service.CreateYearAsync(request, cancellationToken);
        var response = new ApiResponse<CreateYearPeriodsResultDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            Message = SuccessMessages.GetMessage(SuccessMessages.Created),
            TraceId = HttpContext.TraceIdentifier,
        };
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPost("{id:guid}/close")]
    [HasPermission("evaluation", "finalize", PermissionScopes.Branch)]
    [ProducesResponseType<ApiResponse<ClosePeriodResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ClosePeriodResultDto>>> ClosePeriod(Guid id, CancellationToken cancellationToken)
    {
        var result = await service.CloseAsync(id, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>Locks an ended period before the system does, once every branch sharing it is done.</summary>
    [HttpPost("{id:guid}/lock")]
    [HasPermission("evaluation", "finalize", PermissionScopes.Branch)]
    [ProducesResponseType<ApiResponse<LockPeriodResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<LockPeriodResultDto>>> LockPeriod(
        Guid id,
        [FromServices] IEvaluationService evaluations,
        CancellationToken cancellationToken)
    {
        var result = await evaluations.LockPeriodAsync(id, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{id:guid}/focus-kpis")]
    [HasPermission("evaluation", "read", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<PeriodFocusKpisDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<PeriodFocusKpisDto>>> GetFocusKpis(Guid id, CancellationToken cancellationToken)
    {
        var result = await service.GetFocusKpisAsync(id, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("{id:guid}/focus-kpis")]
    [HasPermission("evaluation", "finalize", PermissionScopes.Branch)]
    [ProducesResponseType<ApiResponse<PeriodFocusKpisDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<PeriodFocusKpisDto>>> UpdateFocusKpis(
        Guid id,
        [FromBody] UpdatePeriodFocusKpisRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await service.UpdateFocusKpisAsync(id, request, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Cập nhật KPI trọng tâm cho kỳ đánh giá thành công.", traceId: HttpContext.TraceIdentifier));
    }
}
