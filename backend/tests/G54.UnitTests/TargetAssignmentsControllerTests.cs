using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using G54.Api.Authorization;
using G54.Api.Controllers;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAssignment;
using G54.BLL.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace G54.UnitTests;

public sealed class TargetAssignmentsControllerTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Guid AccountId = Guid.NewGuid();

    private static TargetAssignmentsController CreateController(RecordingService service) => new(service)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                TraceIdentifier = "trace-1",
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", AccountId.ToString())], "test")),
            },
        },
    };

    private static TargetAssignmentDto Sample() => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid(), "ORG", 1, 400m, "ACTIVE",
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Controller_UsesTheCanonicalRootAndTheTargetManagePermission()
    {
        Assert.Equal("target-assignments", typeof(TargetAssignmentsController).GetCustomAttribute<RouteAttribute>()?.Template);

        var permission = Assert.Single(typeof(TargetAssignmentsController).GetCustomAttributes<HasPermissionAttribute>());
        Assert.Equal(("target", "manage", "Dept"), (permission.Resource, permission.Action, permission.Scope));
    }

    [Fact]
    public void List_IsTheOnlyAction()
    {
        var actions = typeof(TargetAssignmentsController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        var list = Assert.Single(actions);
        Assert.Equal(nameof(TargetAssignmentsController.List), list.Name);
        Assert.Null(list.GetCustomAttribute<HttpGetAttribute>()?.Template);
    }

    [Fact]
    public async Task List_Returns200WithTheCallersTargets()
    {
        var service = new RecordingService { Children = [Sample()] };
        var query = new TargetAssignmentQueryDto { Status = "ACTIVE" };

        var actionResult = await CreateController(service).List(query, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(actionResult.Result);
        var envelope = Assert.IsType<ApiResponse<IReadOnlyList<TargetAssignmentDto>>>(ok.Value);
        Assert.Same(service.Children, envelope.Data);
        Assert.Equal((AccountId, query), (service.CallerId, service.Query));
    }

    [Fact]
    public void Response_SerialisesCamelCaseWithUpperSnakeEnums()
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(Sample(), JsonOptions));
        var root = json.RootElement;

        Assert.Equal("ORG", root.GetProperty("splitDimension").GetString());
        Assert.Equal("ACTIVE", root.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("employeeId").ValueKind);
        Assert.Equal(400m, root.GetProperty("targetValue").GetDecimal());
    }

    private sealed class RecordingService : ITargetAssignmentService
    {
        public IReadOnlyList<TargetAssignmentDto> Children { get; set; } = [];

        public Guid CallerId { get; private set; }

        public TargetAssignmentQueryDto? Query { get; private set; }

        public Task<IReadOnlyList<TargetAssignmentDto>> ListAsync(Guid accountId, TargetAssignmentQueryDto query, CancellationToken cancellationToken = default)
        {
            CallerId = accountId;
            Query = query;
            return Task.FromResult(Children);
        }
    }
}
