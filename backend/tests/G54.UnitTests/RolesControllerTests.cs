using G54.Api.Controllers;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Admin;
using G54.BLL.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace G54.UnitTests;

public sealed class RolesControllerTests
{
    private static readonly Guid RoleId = Guid.NewGuid();

    private static RolesController CreateController(StubRolePermissionService service) =>
        new(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { TraceIdentifier = "trace-roles" },
            },
        };

    [Fact]
    public async Task AllEndpointsDelegateToServiceAndReturnApiResponseEnvelopes()
    {
        var stub = new StubRolePermissionService();
        var controller = CreateController(stub);

        var accounts = Assert.IsType<OkObjectResult>((await controller.GetRoleAccounts(RoleId, CancellationToken.None)).Result);
        var accountsBody = Assert.IsType<ApiResponse<IReadOnlyList<RoleAccountDto>>>(accounts.Value);
        Assert.True(accountsBody.Success);
        Assert.Single(accountsBody.Data!);

        var matrix = Assert.IsType<OkObjectResult>((await controller.GetPermissionMatrix(RoleId, CancellationToken.None)).Result);
        var matrixBody = Assert.IsType<ApiResponse<RolePermissionMatrixDto>>(matrix.Value);
        Assert.Equal(RoleId, matrixBody.Data!.RoleId);

        var updated = Assert.IsType<OkObjectResult>((await controller.UpdatePermissionMatrix(
            RoleId,
            new UpdateRolePermissionMatrixRequestDto(1L, [new RolePermissionChangeRequestDto(Guid.NewGuid(), "Branch")]),
            CancellationToken.None)).Result);
        var updatedBody = Assert.IsType<ApiResponse<RolePermissionMatrixDto>>(updated.Value);
        Assert.Equal(2L, updatedBody.Data!.Version);

        var history = Assert.IsType<OkObjectResult>((await controller.GetRoleHistory(RoleId, CancellationToken.None)).Result);
        var historyBody = Assert.IsType<ApiResponse<IReadOnlyList<RoleAuditHistoryItemDto>>>(history.Value);
        Assert.Single(historyBody.Data!);
    }

    private sealed class StubRolePermissionService : IRolePermissionService
    {
        public Task<IReadOnlyList<RoleAccountDto>> GetRoleAccountsAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RoleAccountDto>>(
                [new RoleAccountDto(Guid.NewGuid(), "user@bpms.com", "NV001", "Nguyễn Văn A", "Phòng KD", "ACTIVE")]);

        public Task<RolePermissionMatrixDto> GetPermissionMatrixAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new RolePermissionMatrixDto(roleId, "DEPT_MANAGER", "Trưởng phòng", 1L, []));

        public Task<RolePermissionMatrixDto> UpdatePermissionMatrixAsync(
            Guid roleId,
            UpdateRolePermissionMatrixRequestDto request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new RolePermissionMatrixDto(roleId, "DEPT_MANAGER", "Trưởng phòng", request.Version + 1, []));

        public Task<IReadOnlyList<RoleAuditHistoryItemDto>> GetRoleHistoryAsync(Guid roleId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RoleAuditHistoryItemDto>>(
                [new RoleAuditHistoryItemDto(Guid.NewGuid(), "Update", "Quản trị viên", DateTimeOffset.UtcNow, [])]);
    }
}
