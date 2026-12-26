using G54.Api.Authorization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>Department manager's employee plan and its saved versions (contract "Employee plan").</summary>
[ApiController]
[Route("target-assignments")]
[HasPermission("target", "manage", PermissionScopes.Dept)]
public sealed class EmployeePlanController(
    IEmployeePlanService planService, IEmployeePeriodService periodService, ITargetPlanVersionService versionService) : ControllerBase
{
    [HttpGet("employee-plan/period")]
    [ProducesResponseType<ApiResponse<EmployeePeriodDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<EmployeePeriodDto>>> GetEmployeePlanPeriod(
        [FromQuery] Guid departmentId, [FromQuery] int year, [FromQuery] string period, CancellationToken cancellationToken)
    {
        var result = await periodService.GetAsync(departmentId, year, period, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeePeriodDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("employee-plan/adjustment")]
    [ProducesResponseType<ApiResponse<EmployeeAdjustmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<EmployeeAdjustmentDto>>> GetEmployeePlanAdjustment(
        [FromQuery] Guid departmentId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var result = await periodService.GetAdjustmentAsync(departmentId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeeAdjustmentDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("employee-plan/changes")]
    [ProducesResponseType<ApiResponse<EmployeeChangesResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<EmployeeChangesResultDto>>> SaveEmployeePlanChanges(
        [FromBody] SaveEmployeeChangesRequest request, CancellationToken cancellationToken)
    {
        var result = await periodService.ChangeAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeeChangesResultDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("employee-plan/requests")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<TargetChangeRequestDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TargetChangeRequestDto>>>> ListEmployeePlanRequests(
        [FromQuery] Guid departmentId, CancellationToken cancellationToken)
    {
        var result = await periodService.ListDepartmentRequestsAsync(departmentId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<TargetChangeRequestDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpDelete("employee-plan/requests/{requestId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> WithdrawEmployeePlanRequest(Guid requestId, CancellationToken cancellationToken)
    {
        await periodService.WithdrawRequestAsync(requestId, User.GetRequiredUserId(), cancellationToken);
        return NoContent();
    }

    [HttpGet("employee-plans")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<EmployeePlanSummaryDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EmployeePlanSummaryDto>>>> ListEmployeePlans(
        [FromQuery] Guid departmentId, CancellationToken cancellationToken)
    {
        var result = await planService.ListAsync(departmentId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<EmployeePlanSummaryDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("employee-plan")]
    [ProducesResponseType<ApiResponse<EmployeePlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<EmployeePlanDto>>> GetEmployeePlan(
        [FromQuery] Guid departmentId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var result = await planService.GetAsync(departmentId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeePlanDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("employee-plan/cells")]
    [ProducesResponseType<ApiResponse<EmployeePlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<EmployeePlanDto>>> SaveEmployeePlanCells(
        [FromBody] SaveEmployeePlanCellsRequest request, CancellationToken cancellationToken)
    {
        var result = await planService.SaveCellsAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeePlanDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("employee-plan/quarters")]
    [ProducesResponseType<ApiResponse<EmployeePlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<EmployeePlanDto>>> SaveEmployeePlanQuarters(
        [FromBody] SaveEmployeePlanQuartersRequest request, CancellationToken cancellationToken)
    {
        var result = await planService.SaveQuartersAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeePlanDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("employee-plan/secondary")]
    [ProducesResponseType<ApiResponse<EmployeePlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<EmployeePlanDto>>> SaveEmployeePlanSecondary(
        [FromBody] SaveEmployeePlanSecondaryRequest request, CancellationToken cancellationToken)
    {
        var result = await planService.SaveSecondaryAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeePlanDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("employee-plan/revision")]
    [ProducesResponseType<ApiResponse<EmployeeRevisionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<EmployeeRevisionDto?>>> GetEmployeePlanRevision(
        [FromQuery] Guid departmentId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var result = await versionService.GetRevisionAsync(departmentId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeeRevisionDto?>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("employee-plan/revision")]
    [ProducesResponseType<ApiResponse<EmployeeRevisionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<EmployeeRevisionDto>>> ConfirmEmployeePlanRevision(
        [FromBody] ConfirmEmployeeRevisionRequest request, CancellationToken cancellationToken)
    {
        var result = await versionService.ConfirmRevisionAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeeRevisionDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("employee-plan/transfer")]
    [ProducesResponseType<ApiResponse<EmployeeTransferDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<EmployeeTransferDto>>> GetEmployeePlanTransfer(
        [FromQuery] Guid departmentId, [FromQuery] int year, [FromQuery] Guid? fromEmployeeId, [FromQuery] int? fromMonth,
        [FromQuery] string? reasonType, CancellationToken cancellationToken)
    {
        var result = await periodService.GetTransferAsync(departmentId, year, fromEmployeeId, fromMonth, reasonType, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeeTransferDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("employee-plan/transfer")]
    [ProducesResponseType<ApiResponse<EmployeeTransferDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<EmployeeTransferDto>>> SaveEmployeePlanTransfer(
        [FromBody] SaveEmployeeTransferRequest request, CancellationToken cancellationToken)
    {
        var result = await periodService.SaveTransferAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeeTransferDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("employee-plan/transfers")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<EmployeeTransferHistoryDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EmployeeTransferHistoryDto>>>> GetEmployeePlanTransfers(
        [FromQuery] Guid departmentId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var result = await periodService.GetTransferHistoryAsync(departmentId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<EmployeeTransferHistoryDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpDelete("employee-plan")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteEmployeePlan([FromQuery] Guid departmentId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        await planService.DeleteAsync(departmentId, year, User.GetRequiredUserId(), cancellationToken);
        return NoContent();
    }

    [HttpGet("employee-plan/drafts")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<EmployeePlanDraftItemDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<EmployeePlanDraftItemDto>>>> ListEmployeePlanDrafts(
        [FromQuery] Guid departmentId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var result = await planService.ListDraftsAsync(departmentId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<EmployeePlanDraftItemDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("employee-plan/drafts/{draftId:guid}")]
    [ProducesResponseType<ApiResponse<EmployeePlanDraftDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<EmployeePlanDraftDto>>> GetEmployeePlanDraft(Guid draftId, CancellationToken cancellationToken)
    {
        var result = await planService.GetDraftAsync(draftId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeePlanDraftDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("employee-plan/drafts")]
    [ProducesResponseType<ApiResponse<EmployeePlanDraftDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<EmployeePlanDraftDto>>> CreateEmployeePlanDraft(
        [FromBody] CreateEmployeePlanDraftRequest request, CancellationToken cancellationToken)
    {
        var result = await planService.CreateDraftAsync(request, User.GetRequiredUserId(), cancellationToken);
        var response = new ApiResponse<EmployeePlanDraftDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            Message = SuccessMessages.GetMessage(SuccessMessages.Created),
            TraceId = HttpContext.TraceIdentifier,
        };
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPut("employee-plan/drafts/{draftId:guid}")]
    [ProducesResponseType<ApiResponse<EmployeePlanDraftDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<EmployeePlanDraftDto>>> UpdateEmployeePlanDraft(
        Guid draftId, [FromBody] UpdateEmployeePlanDraftRequest request, CancellationToken cancellationToken)
    {
        var result = await planService.UpdateDraftAsync(draftId, request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<EmployeePlanDraftDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpDelete("employee-plan/drafts/{draftId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteEmployeePlanDraft(Guid draftId, CancellationToken cancellationToken)
    {
        await planService.DeleteDraftAsync(draftId, User.GetRequiredUserId(), cancellationToken);
        return NoContent();
    }
}
