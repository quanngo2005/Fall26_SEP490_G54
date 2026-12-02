using System.Security.Claims;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;

namespace G54.Api.Authorization;

public sealed class PermissionAuthorizationHandler(IPermissionService permissionService)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var sub = context.User.FindFirst("sub")?.Value
            ?? context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(sub, out var accountId))
        {
            return;
        }

        // "manage|approve" grants access when the account holds any one of the listed actions.
        foreach (var action in requirement.Action.Split('|'))
        {
            if (await permissionService.HasPermissionAsync(
                accountId,
                requirement.Resource,
                action,
                requirement.Scope,
                CancellationToken.None))
            {
                context.Succeed(requirement);
                return;
            }
        }
    }
}
