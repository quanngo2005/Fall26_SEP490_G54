using System.Reflection;
using G54.Api.Authorization;
using G54.Api.Controllers;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.JobPosition;
using G54.BLL.Dtos.WorkType;
using G54.BLL.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace G54.UnitTests;

public sealed class WorkTypeControllerTests
{
    private sealed class StubWorkTypeService : IWorkTypeService
    {
        public WorkTypeDetailDto Detail { get; set; } = new(
            Guid.NewGuid(),
            "WT_TEST",
            "Test Work Type",
            null,
            null,
            "ACTIVE",
            DateTimeOffset.UtcNow,
            [],
            3,
            [new WorkTypePositionDto(Guid.NewGuid(), "SALES", "Sales")]);

        public WorkTypeDetailDto? DetailById { get; set; }
        public WorkTypeSummaryDto Summary { get; set; } = new(10, 8, 2, 8, 1);
        public List<KpiOptionDto> Kpis { get; } = [new(Guid.NewGuid(), "KPI_1", "KPI 1", "đơn")];
        public WorkTypeFilterDto? LastFilter { get; private set; }
        public string? LastSummaryStatus { get; private set; }
        public Guid? LastId { get; private set; }

        public Task<List<KpiOptionDto>> GetActiveKpisAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Kpis);

        public Task<WorkTypeDetailDto> CreateWorkTypeAsync(CreateWorkTypeDto dto, CancellationToken cancellationToken = default) =>
            Task.FromResult(Detail);

        public Task<PagedResult<WorkTypeDetailDto>> GetWorkTypesAsync(WorkTypeFilterDto filter, CancellationToken cancellationToken = default)
        {
            LastFilter = filter;
            return Task.FromResult(new PagedResult<WorkTypeDetailDto>([Detail], 1, filter.Page, filter.PageSize));
        }

        public Task<WorkTypeSummaryDto> GetSummaryAsync(string? status = null, CancellationToken cancellationToken = default)
        {
            LastSummaryStatus = status;
            return Task.FromResult(Summary);
        }

        public Task<WorkTypeDetailDto?> GetWorkTypeByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            LastId = id;
            return Task.FromResult(DetailById);
        }

        public Task<WorkTypeDetailDto> UpdateWorkTypeAsync(Guid id, UpdateWorkTypeDto dto, CancellationToken cancellationToken = default)
        {
            LastId = id;
            return Task.FromResult(Detail);
        }

        public Task ChangeStatusAsync(Guid id, WorkTypeStatusDto dto, CancellationToken cancellationToken = default)
        {
            LastId = id;
            return Task.CompletedTask;
        }

        public Task DeleteWorkTypeAsync(Guid id, CancellationToken cancellationToken = default)
        {
            LastId = id;
            return Task.CompletedTask;
        }
    }

    private sealed class StubJobPositionService : IJobPositionService
    {
        public JobPositionDetailDto Detail { get; set; } = new(
            Guid.NewGuid(),
            "SALES",
            "Sales",
            null,
            5,
            DateTimeOffset.UtcNow,
            "ACTIVE",
            null,
            []);

        public (Guid PositionId, Guid WorkTypeId)? LastAssigned { get; private set; }
        public (Guid PositionId, Guid WorkTypeId)? LastRemoved { get; private set; }

        public Task<PagedResult<JobPositionSummaryDto>> GetJobPositionsAsync(JobPositionFilterDto filter, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<JobPositionDetailDto?> GetJobPositionByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<JobPositionWorkTypeDto>> GetWorkTypesAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<JobPositionDetailDto> AssignWorkTypeAsync(Guid id, AssignJobPositionWorkTypeDto request, CancellationToken cancellationToken = default)
        {
            LastAssigned = (id, request.WorkTypeId);
            return Task.FromResult(Detail);
        }

        public Task<JobPositionDetailDto> RemoveWorkTypeAsync(Guid id, Guid workTypeId, CancellationToken cancellationToken = default)
        {
            LastRemoved = (id, workTypeId);
            return Task.FromResult(Detail);
        }
    }

    private static WorkTypeController CreateController(StubWorkTypeService stub, StubJobPositionService? positions = null) =>
        new(stub, positions ?? new StubJobPositionService())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "trace-wt-1" },
            },
        };

    [Fact]
    public void SummaryEndpointRequiresOrganizationReadPermission()
    {
        var method = typeof(WorkTypeController).GetMethod(nameof(WorkTypeController.GetSummary));
        var permission = Assert.Single(method!.GetCustomAttributes<HasPermissionAttribute>());
        Assert.Equal(OrganizationAccessCodes.Resource, permission.Resource);
        Assert.Equal(OrganizationAccessCodes.Read, permission.Action);
        Assert.Equal("Dept", permission.Scope);
    }

    [Fact]
    public void PositionEndpointsRequireWorkTypeManagePermission()
    {
        foreach (var name in new[] { nameof(WorkTypeController.AssignPosition), nameof(WorkTypeController.RemovePosition) })
        {
            var method = typeof(WorkTypeController).GetMethod(name);
            var permission = Assert.Single(method!.GetCustomAttributes<HasPermissionAttribute>());
            Assert.Equal(("work-type", "manage", "All"), (permission.Resource, permission.Action, permission.Scope));
        }
    }

    [Fact]
    public async Task AllEndpointsDelegateToServiceAndReturnEnvelopes()
    {
        var stub = new StubWorkTypeService();
        var positions = new StubJobPositionService();
        var controller = CreateController(stub, positions);
        var filter = new WorkTypeFilterDto { Keyword = "TD", SortBy = "openWorksCount", SortDir = "desc", Page = 2, PageSize = 10 };

        var list = Assert.IsType<OkObjectResult>((await controller.GetWorkTypes(filter, CancellationToken.None)).Result);
        Assert.Same(filter, stub.LastFilter);
        Assert.Equal("trace-wt-1", Assert.IsType<ApiResponse<PagedResult<WorkTypeDetailDto>>>(list.Value).TraceId);

        var summary = Assert.IsType<OkObjectResult>((await controller.GetSummary("ACTIVE", CancellationToken.None)).Result);
        Assert.Equal("ACTIVE", stub.LastSummaryStatus);
        Assert.Equal(stub.Summary, Assert.IsType<ApiResponse<WorkTypeSummaryDto>>(summary.Value).Data);

        var kpis = Assert.IsType<OkObjectResult>((await controller.GetActiveKpis(CancellationToken.None)).Result);
        Assert.Equal(stub.Kpis, Assert.IsType<ApiResponse<List<KpiOptionDto>>>(kpis.Value).Data);

        var missing = await controller.GetWorkTypeById(Guid.NewGuid(), CancellationToken.None);
        Assert.IsType<NotFoundObjectResult>(missing.Result);

        stub.DetailById = stub.Detail;
        var found = Assert.IsType<OkObjectResult>((await controller.GetWorkTypeById(stub.Detail.Id, CancellationToken.None)).Result);
        Assert.Equal(stub.Detail.Id, Assert.IsType<ApiResponse<WorkTypeDetailDto>>(found.Value).Data!.Id);

        var created = Assert.IsType<CreatedAtActionResult>(
            (await controller.CreateWorkType(new CreateWorkTypeDto { Code = "WT_1", Name = "One" }, CancellationToken.None)).Result);
        Assert.Equal(nameof(WorkTypeController.GetWorkTypeById), created.ActionName);

        var updated = Assert.IsType<OkObjectResult>(
            (await controller.UpdateWorkType(stub.Detail.Id, new UpdateWorkTypeDto { Code = "WT_1", Name = "One" }, CancellationToken.None)).Result);
        Assert.Equal(stub.Detail.Id, Assert.IsType<ApiResponse<WorkTypeDetailDto>>(updated.Value).Data!.Id);

        var status = Assert.IsType<OkObjectResult>(
            (await controller.ChangeWorkTypeStatus(stub.Detail.Id, new WorkTypeStatusDto { Status = "INACTIVE" }, CancellationToken.None)).Result);
        Assert.True(Assert.IsType<ApiResponse>(status.Value).Success);

        var posId = Guid.NewGuid();
        var assigned = Assert.IsType<ObjectResult>(
            (await controller.AssignPosition(stub.Detail.Id, posId, CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status201Created, assigned.StatusCode);
        Assert.Equal((posId, stub.Detail.Id), positions.LastAssigned);

        var removed = Assert.IsType<OkObjectResult>(
            (await controller.RemovePosition(stub.Detail.Id, posId, CancellationToken.None)).Result);
        Assert.True(Assert.IsType<ApiResponse<JobPositionDetailDto>>(removed.Value).Success);
        Assert.Equal((posId, stub.Detail.Id), positions.LastRemoved);

        var deleted = Assert.IsType<OkObjectResult>(
            (await controller.DeleteWorkType(stub.Detail.Id, CancellationToken.None)).Result);
        Assert.True(Assert.IsType<ApiResponse>(deleted.Value).Success);
    }
}
