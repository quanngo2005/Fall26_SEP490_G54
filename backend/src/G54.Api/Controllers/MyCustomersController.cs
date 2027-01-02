using G54.Api.Authorization;
using G54.Api.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Customer;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace G54.Api.Controllers;

/// <summary>The caller's own customers and who to contact today (docs/api/CUSTOMER_CARE_CONTRACT.md §4.1).</summary>
[ApiController]
[Route("my-customers")]
[Authorize]
[HasPermission("customer", "read", PermissionScopes.Own)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
public sealed class MyCustomersController(ICustomerCareService careService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ApiResponse<CustomerCareListDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetMyCustomers([FromQuery] CustomerCareFilterDto filter, CancellationToken cancellationToken)
    {
        var result = await careService.GetMyCustomersAsync(User.GetRequiredUserId(), filter, cancellationToken);
        return Ok(ApiResponse.Ok(result, null, HttpContext.TraceIdentifier));
    }
}
