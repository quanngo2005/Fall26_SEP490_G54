using G54.Api.Authorization;
using G54.Api.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Customer;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>Contacts with the caller's own customers (docs/api/CUSTOMER_CARE_CONTRACT.md §4). A customer outside that scope is a 404.</summary>
[ApiController]
[Route("customers/{id:guid}")]
[Authorize]
[HasPermission("customer", "contact", PermissionScopes.Own)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
public sealed class CustomersController(ICustomerContactService contactService) : ControllerBase
{
    /// <summary>Records one contact and creates the works the customer agreed to, all or nothing.</summary>
    [HttpPost("contacts")]
    [ProducesResponseType<ApiResponse<CustomerContactDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RecordContact(Guid id, [FromBody] RecordCustomerContactDto dto, CancellationToken cancellationToken)
    {
        var result = await contactService.RecordAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(result, "Đã ghi liên hệ.", HttpContext.TraceIdentifier));
    }

    /// <summary>Takes back the caller's own latest contact, and closes the works it created.</summary>
    [HttpPost("contacts/{contactId:guid}/undo")]
    [ProducesResponseType<ApiResponse<CustomerContactDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UndoContact(Guid id, Guid contactId, CancellationToken cancellationToken)
    {
        var result = await contactService.UndoAsync(id, contactId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã hoàn tác lần liên hệ.", HttpContext.TraceIdentifier));
    }

    /// <summary>Plans, moves or clears the next step without recording a contact.</summary>
    [HttpPut("next-step")]
    [ProducesResponseType<ApiResponse<CustomerNextStepDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SetNextStep(Guid id, [FromBody] SetCustomerNextStepDto dto, CancellationToken cancellationToken)
    {
        var result = await contactService.SetNextStepAsync(id, User.GetRequiredUserId(), dto, cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã lưu lịch.", HttpContext.TraceIdentifier));
    }
}
