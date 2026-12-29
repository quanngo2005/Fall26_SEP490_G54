using G54.Api.Authorization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Work;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

[ApiController]
[Route("works")]
[Authorize]
public sealed class WorksController(IWorkService workService, IWorkContactService contactService) : ControllerBase
{
    /// <summary>Creates and assigns work; the assignee must be inside the caller's <c>work:create</c> scope.</summary>
    [HttpPost]
    [HasPermission("work", "create", "Own")]
    [ProducesResponseType<ApiResponse<WorkDetailDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<WorkDetailDto>>> Create(
        [FromBody] CreateWorkRequestDto request,
        CancellationToken cancellationToken)
    {
        var result = await workService.CreateWorkAsync(request, User.GetRequiredUserId(), cancellationToken);
        var response = ApiResponse.Ok(
            result,
            "Khởi tạo và phân công công việc thành công.",
            HttpContext.TraceIdentifier);

        return CreatedAtAction(
            nameof(GetById),
            new { id = result.Id },
            response);
    }

    /// <summary>Filtered, paged work list (status / assignee / department ...) limited to the caller's <c>work:read</c> scope.</summary>
    [HttpGet]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<PagedResult<WorkListItemDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<PagedResult<WorkListItemDto>>>> GetWorks(
        [FromQuery] WorkFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await workService.GetWorksAsync(User.GetRequiredUserId(), filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>Works by status and open works by employee, with the filters of the list except its statuses.</summary>
    [HttpGet("summary")]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<WorkSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<WorkSummaryDto>>> GetSummary([FromQuery] WorkFilterDto filter, CancellationToken cancellationToken)
    {
        var result = await workService.GetSummaryAsync(User.GetRequiredUserId(), filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>The customers of the caller's own works, one row for each customer.</summary>
    [HttpGet("my-customers")]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<MyCustomerListDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<MyCustomerListDto>>> GetMyCustomers(
        [FromQuery] MyCustomerFilterDto filter,
        CancellationToken cancellationToken)
    {
        var result = await workService.GetMyCustomersAsync(User.GetRequiredUserId(), filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>What the bank has done for the customer of this work; codes and KPI only for works the caller may read.</summary>
    [HttpGet("{id:guid}/service-history")]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<ServiceHistoryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<ServiceHistoryDto>>> GetServiceHistory(Guid id, CancellationToken cancellationToken)
    {
        var result = await workService.GetServiceHistoryAsync(id, User.GetRequiredUserId(), cancellationToken)
            ?? throw new NotFoundException("Công việc", id);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>Returns 404 for works outside the caller's <c>work:read</c> scope (assignee, direct manager, department).</summary>
    [HttpGet("{id:guid}")]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<WorkDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<WorkDetailDto>>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await workService.GetByIdAsync(id, User.GetRequiredUserId(), cancellationToken);
        if (result is null)
        {
            return NotFound(ApiResponse.Fail(
                errorCode: ErrorCodes.NotFound,
                message: "Không tìm thấy công việc yêu cầu.",
                errors: null,
                traceId: HttpContext.TraceIdentifier,
                status: StatusCodes.Status404NotFound));
        }

        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>The activity log of a work, newest first; 404 outside the caller's <c>work:read</c> scope.</summary>
    [HttpGet("{id:guid}/activities")]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<WorkActivityDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<WorkActivityDto>>>> GetActivities(
        Guid id,
        CancellationToken cancellationToken)
    {
        var result = await workService.GetActivitiesAsync(id, User.GetRequiredUserId(), cancellationToken);
        if (result is null)
        {
            return NotFound(ApiResponse.Fail(
                errorCode: ErrorCodes.NotFound,
                message: "Không tìm thấy công việc yêu cầu.",
                errors: null,
                traceId: HttpContext.TraceIdentifier,
                status: StatusCodes.Status404NotFound));
        }

        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    /// <summary>The assignee ticks or unticks one checklist item; the work's progress follows.</summary>
    [HttpPatch("{id:guid}/checklist-items/{itemId:guid}")]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<WorkDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<WorkDetailDto>>> SetChecklistItem(
        Guid id,
        Guid itemId,
        [FromBody] WorkChecklistItemStateDto dto,
        CancellationToken cancellationToken)
    {
        var result = await workService.SetChecklistItemAsync(id, itemId, User.GetRequiredUserId(), dto, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Cập nhật danh mục kiểm tra thành công.", HttpContext.TraceIdentifier));
    }

    /// <summary>The assignee's manager edits the deadline, priority and checklist of an open work (SCR-WRK-03-M1).</summary>
    [HttpPut("{id:guid}/plan")]
    [HasPermission("work", "read", "Own")]
    [ProducesResponseType<ApiResponse<WorkDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<WorkDetailDto>>> UpdatePlan(
        Guid id,
        [FromBody] UpdateWorkPlanDto dto,
        CancellationToken cancellationToken)
    {
        var result = await workService.UpdatePlanAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Cập nhật kế hoạch công việc thành công.", HttpContext.TraceIdentifier));
    }

    [HttpPatch("{id:guid}/status")]
    [ProducesResponseType<ApiResponse<WorkDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<WorkDetailDto>>> ChangeWorkStatus(
        Guid id,
        [FromBody] WorkStatusDto dto,
        CancellationToken cancellationToken)
    {
        var result = await workService.ChangeStatusAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Cập nhật trạng thái công việc thành công.", HttpContext.TraceIdentifier));
    }

    /// <summary>Records one contact with the customer of the caller's own work.</summary>
    [HttpPost("{id:guid}/contacts")]
    [HasPermission("work", "update", "Own")]
    [ProducesResponseType<ApiResponse<WorkContactDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<WorkContactDto>>> RecordContact(
        Guid id,
        [FromBody] RecordWorkContactDto dto,
        CancellationToken cancellationToken)
    {
        var result = await contactService.RecordAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã ghi liên hệ.", HttpContext.TraceIdentifier));
    }

    /// <summary>Takes back the caller's own latest contact.</summary>
    [HttpPost("{id:guid}/contacts/{contactId:guid}/undo")]
    [HasPermission("work", "update", "Own")]
    [ProducesResponseType<ApiResponse<WorkContactDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<WorkContactDto>>> UndoContact(
        Guid id,
        Guid contactId,
        CancellationToken cancellationToken)
    {
        var result = await contactService.UndoAsync(id, contactId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã hoàn tác lần liên hệ.", HttpContext.TraceIdentifier));
    }

    /// <summary>A manager agrees that a stopped work does not count against its assignee's on-time rate.</summary>
    [HttpPost("{id:guid}/exclusion-confirmation")]
    [HasPermission("verification", "decide", "Dept")]
    [ProducesResponseType<ApiResponse<WorkDetailDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<WorkDetailDto>>> ConfirmExclusion(
        Guid id,
        [FromBody] ConfirmWorkExclusionDto dto,
        CancellationToken cancellationToken)
    {
        var result = await workService.ConfirmExclusionAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã xác nhận không tính công việc vào tỷ lệ đúng hạn.", HttpContext.TraceIdentifier));
    }
}
