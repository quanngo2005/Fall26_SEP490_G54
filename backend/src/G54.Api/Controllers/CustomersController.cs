using G54.Api.Authorization;
using G54.Api.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Work;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>Customers and the contacts with them (docs/api/CUSTOMER_CARE_CONTRACT.md §4). A customer outside the caller's scope is a 404.</summary>
[ApiController]
[Route("customers")]
[Authorize]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
public sealed class CustomersController(ICustomerContactService contactService, ICustomerCareService careService) : ControllerBase
{
    [HttpGet("{id:guid}")]
    [HasPermission("customer", "read", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<CustomerDetailDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken) =>
        Ok(ApiResponse.Ok(await careService.GetAsync(id, User.GetRequiredUserId(), cancellationToken), null, HttpContext.TraceIdentifier));

    /// <summary>Contacts, created works and submitted results, the latest first.</summary>
    [HttpGet("{id:guid}/timeline")]
    [HasPermission("customer", "read", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<PagedResult<CustomerTimelineItemDto>>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTimeline(
        Guid id, CancellationToken cancellationToken, [FromQuery] int page = 1, [FromQuery] int pageSize = 10)
    {
        var result = await careService.GetTimelineAsync(id, User.GetRequiredUserId(), page, pageSize, cancellationToken);
        return Ok(ApiResponse.Ok(result, null, HttpContext.TraceIdentifier));
    }

    /// <summary>What the bank has done for the customer; codes and KPI only for works the caller may read.</summary>
    [HttpGet("{id:guid}/service-history")]
    [HasPermission("customer", "read", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<ServiceHistoryDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetServiceHistory(Guid id, CancellationToken cancellationToken) =>
        Ok(ApiResponse.Ok(await careService.GetServiceHistoryAsync(id, User.GetRequiredUserId(), cancellationToken), null, HttpContext.TraceIdentifier));

    /// <summary>What the caller may record for this customer now, and why the rest is locked.</summary>
    [HttpGet("{id:guid}/contact-form")]
    [HasPermission("customer", "contact", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<CustomerContactFormDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetContactForm(Guid id, CancellationToken cancellationToken) =>
        Ok(ApiResponse.Ok(await careService.GetContactFormAsync(id, User.GetRequiredUserId(), cancellationToken), null, HttpContext.TraceIdentifier));

    /// <summary>Whether somebody already looks after the customer. A POST, so that the CIF and the phone stay out of the URL.</summary>
    [HttpPost("lookup")]
    [HasPermission("work", "create", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse<CustomerLookupResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Lookup([FromBody] CustomerLookupDto dto, CancellationToken cancellationToken) =>
        Ok(ApiResponse.Ok(await careService.LookupAsync(User.GetRequiredUserId(), dto, cancellationToken), null, HttpContext.TraceIdentifier));

    /// <summary>Records one contact and creates the works the customer agreed to, all or nothing.</summary>
    [HttpPost("{id:guid}/contacts")]
    [HasPermission("customer", "contact", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse<CustomerContactDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RecordContact(Guid id, [FromBody] RecordCustomerContactDto dto, CancellationToken cancellationToken)
    {
        var result = await contactService.RecordAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(result, "Đã ghi liên hệ.", HttpContext.TraceIdentifier));
    }

    /// <summary>Takes back the caller's own latest contact, and closes the works it created.</summary>
    [HttpPost("{id:guid}/contacts/{contactId:guid}/undo")]
    [HasPermission("customer", "contact", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse<CustomerContactDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UndoContact(Guid id, Guid contactId, CancellationToken cancellationToken)
    {
        var result = await contactService.UndoAsync(id, contactId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã hoàn tác lần liên hệ.", HttpContext.TraceIdentifier));
    }

    /// <summary>Plans, moves or clears the next step without recording a contact.</summary>
    [HttpPut("{id:guid}/next-step")]
    [HasPermission("customer", "contact", PermissionScopes.Own)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse<CustomerNextStepDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetNextStep(Guid id, [FromBody] SetCustomerNextStepDto dto, CancellationToken cancellationToken)
    {
        var result = await contactService.SetNextStepAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã lưu lịch.", HttpContext.TraceIdentifier));
    }
}
