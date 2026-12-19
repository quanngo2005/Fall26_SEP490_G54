using System.Reflection;
using G54.Api.Authorization;
using G54.Api.Controllers;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Admin;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace G54.UnitTests;

public sealed class AdminDashboardControllerTests
{
    [Fact]
    public async Task GetSummary_DelegatesToServiceAndReturnsEnvelopeWithTraceId()
    {
        var expected = new AdminDashboardDto(
            new DateTimeOffset(2026, 12, 17, 13, 0, 0, TimeSpan.Zero),
            new AdminAccountOverviewDto(10, 9, 1, 0, 2, [], []),
            new AdminCatalogOverviewDto(
                new AdminApprovalStatusCountsDto(5, 4, 1, 0, 0),
                new AdminApprovalStatusCountsDto(2, 2, 0, 0, 0),
                new AdminWorkTypeOverviewDto(8, 7, 1)),
            new AdminImportOverviewDto(1, 0, 0, null),
            []);

        var service = new StubAdminDashboardService(expected);
        var controller = new AdminDashboardController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "trace-admin-dash" },
            },
        };

        var result = Assert.IsType<OkObjectResult>((await controller.GetSummary(CancellationToken.None)).Result);
        var body = Assert.IsType<ApiResponse<AdminDashboardDto>>(result.Value);
        Assert.True(body.Success);
        Assert.Equal(StatusCodes.Status200OK, body.Status);
        Assert.Equal("trace-admin-dash", body.TraceId);
        Assert.Equal(expected, body.Data);
        Assert.Equal(1, service.Calls);
    }

    [Fact]
    public void Controller_HasExpectedRouteAndAdminPermissionAttributes()
    {
        var type = typeof(AdminDashboardController);
        var route = type.GetCustomAttribute<RouteAttribute>();
        var authorizeAttributes = type.GetCustomAttributes<AuthorizeAttribute>().ToList();
        var permission = type.GetCustomAttribute<HasPermissionAttribute>();

        Assert.NotNull(route);
        Assert.Equal("admin-dashboard", route!.Template);
        Assert.NotEmpty(authorizeAttributes);
        Assert.NotNull(permission);
        Assert.Equal("role", permission!.Resource);
        Assert.Equal("update", permission.Action);
        Assert.Equal(PermissionScopes.All, permission.Scope);
    }

    private sealed class StubAdminDashboardService(AdminDashboardDto dto) : IAdminDashboardService
    {
        public int Calls { get; private set; }

        public Task<AdminDashboardDto> GetSummaryAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(dto);
        }
    }
}
