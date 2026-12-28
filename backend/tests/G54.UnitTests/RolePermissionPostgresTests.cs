using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Admin;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

[Trait("CiPart", "Seed")]
public sealed class RolePermissionPostgresTests(DemoSeedDatabaseFixture fixture) : IClassFixture<DemoSeedDatabaseFixture>
{
    [PostgresFact]
    public async Task SeededSystemAdminUsesVietnameseNameAndAllFiveSystemRolesAreMarkedSystem()
    {
        await using var scope = fixture.Provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var adminService = new AdminAccountService(db, new PasswordEncoder(), new NoopAuthSessionStore());

        var roles = await adminService.GetRolesAsync();
        var sysAdmin = Assert.Single(roles, r => r.Code == RoleCodes.SystemAdmin);
        Assert.Equal("Quản trị hệ thống", sysAdmin.Name);
        Assert.All(roles.Where(r => RoleCodes.All.Contains(r.Code)), r => Assert.True(r.IsSystem));
    }

    [PostgresFact]
    public async Task PermissionMatrixUpdatePersistsChangesAndAuditHistoryOnPostgres()
    {
        await using var scope = fixture.Provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var permissionService = new PermissionService(db, cache);
        var service = new RolePermissionService(db, permissionService, new NullAuditContextProvider(), TimeProvider.System);

        var employeeRole = await db.Roles.AsNoTracking().SingleAsync(r => r.Code == RoleCodes.Employee);
        var before = await service.GetPermissionMatrixAsync(employeeRole.Id);
        var workRead = before.Modules.SelectMany(m => m.Permissions).Single(p => p.Code == "WORK_READ");
        var originalScope = workRead.Scope;

        try
        {
            var nextScope = originalScope == "Own" ? "Dept" : "Own";
            var updated = await service.UpdatePermissionMatrixAsync(
                employeeRole.Id,
                new UpdateRolePermissionMatrixRequestDto(
                    before.Version,
                    [new RolePermissionChangeRequestDto(workRead.PermissionId, nextScope)]));

            var updatedWorkRead = updated.Modules.SelectMany(m => m.Permissions).Single(p => p.Code == "WORK_READ");
            Assert.Equal(nextScope, updatedWorkRead.Scope);

            var history = await service.GetRoleHistoryAsync(employeeRole.Id);
            Assert.NotEmpty(history);
            Assert.Contains(history[0].Changes, c => c.PermissionCode == "WORK_READ" && c.NewScope == nextScope);
        }
        finally
        {
            var current = await service.GetPermissionMatrixAsync(employeeRole.Id);
            await service.UpdatePermissionMatrixAsync(
                employeeRole.Id,
                new UpdateRolePermissionMatrixRequestDto(
                    current.Version,
                    [new RolePermissionChangeRequestDto(workRead.PermissionId, originalScope)]));
        }
    }

    private sealed class NoopAuthSessionStore : IAuthSessionStore
    {
        public Task<bool> StoreAsync(Guid accountId, Guid refreshTokenId, string refreshTokenHash, DateTimeOffset expiresAt, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> RotateAsync(Guid accountId, Guid currentTokenId, string currentTokenHash, Guid nextTokenId, string nextTokenHash, DateTimeOffset expiresAt, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> RevokeAsync(Guid accountId, Guid refreshTokenId, string refreshTokenHash, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<int> RevokeAllAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(0);
    }
}
