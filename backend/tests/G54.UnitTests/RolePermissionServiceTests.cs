using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Admin;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Auditing;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

public sealed class RolePermissionServiceTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly RecordingPermissionService _permissionService = new();
    private readonly FixedTimeProvider _timeProvider = new(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
    private readonly FixedAuditContextProvider _auditContext = new(new AuditContext(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        "Quản trị viên",
        "127.0.0.1",
        "test-agent",
        "PUT",
        "/roles/permission-matrix",
        "trace-1"));

    private readonly Role _adminRole = new()
    {
        Id = Guid.NewGuid(),
        Code = RoleCodes.SystemAdmin,
        Name = "Quản trị hệ thống",
        Description = "Quản trị hệ thống",
        Status = RecordStatus.Active,
        UpdatedAt = new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero),
    };

    private readonly Role _deptManagerRole = new()
    {
        Id = Guid.NewGuid(),
        Code = RoleCodes.DeptManager,
        Name = "Trưởng phòng",
        Description = "Quản lý phòng ban",
        Status = RecordStatus.Active,
        UpdatedAt = new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero),
    };

    private readonly PermissionRecord _workRead = new()
    {
        Id = Guid.NewGuid(),
        Code = "WORK_READ",
        Name = "Xem công việc",
        Resource = "work",
        Action = "read",
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private readonly PermissionRecord _kpiRead = new()
    {
        Id = Guid.NewGuid(),
        Code = "KPI_READ",
        Name = "Xem KPI",
        Resource = "kpi",
        Action = "read",
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private readonly PermissionRecord _roleUpdate = new()
    {
        Id = Guid.NewGuid(),
        Code = "ROLE_UPDATE",
        Name = "Quản lý tài khoản và vai trò",
        Resource = "role",
        Action = "update",
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private readonly PermissionRecord _workTypeApprove = new()
    {
        Id = Guid.NewGuid(),
        Code = "WORK_TYPE_APPROVE",
        Name = "Duyệt loại công việc",
        Resource = "work-type",
        Action = "approve",
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private readonly PermissionRecord _fullAccess = new()
    {
        Id = Guid.NewGuid(),
        Code = "FULL_ACCESS",
        Name = "Full access",
        Resource = "*",
        Action = "*",
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    public RolePermissionServiceTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"role-permissions-{Guid.NewGuid():N}")
            .Options;
        _db = new AppDbContext(options);
    }

    public void Dispose() => _db.Dispose();

    private RolePermissionService CreateService() =>
        new(_db, _permissionService, _auditContext, _timeProvider);

    private async Task SeedAsync()
    {
        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D01",
            Name = "Phòng Kinh doanh",
            LevelType = DepartmentLevelType.Department,
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pos = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "SALES_MANAGER",
            Title = "Trưởng phòng Kinh doanh",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var empActive = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV002",
            FullName = "Nguyễn Văn B",
            Email = "b@bpms.com",
            DepartmentId = dept.Id,
            Department = dept,
            JobPositionId = pos.Id,
            JobPosition = pos,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var empLocked = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV001",
            FullName = "Nguyễn Văn A",
            Email = "a@bpms.com",
            DepartmentId = dept.Id,
            Department = dept,
            JobPositionId = pos.Id,
            JobPosition = pos,
            Status = EmployeeStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var empTerminated = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV003",
            FullName = "Nguyễn Văn C",
            Email = "c@bpms.com",
            DepartmentId = dept.Id,
            Department = dept,
            JobPositionId = pos.Id,
            JobPosition = pos,
            Status = EmployeeStatus.Terminated,
            UpdatedAt = DateTimeOffset.UtcNow,
        };

        var accActive = new Account { Id = Guid.NewGuid(), Username = "b@bpms.com", PasswordHash = "x", EmployeeId = empActive.Id, Employee = empActive, UpdatedAt = DateTimeOffset.UtcNow };
        var accLocked = new Account { Id = Guid.NewGuid(), Username = "a@bpms.com", PasswordHash = "x", IsLocked = true, EmployeeId = empLocked.Id, Employee = empLocked, UpdatedAt = DateTimeOffset.UtcNow };
        var accTerm = new Account { Id = Guid.NewGuid(), Username = "c@bpms.com", PasswordHash = "x", EmployeeId = empTerminated.Id, Employee = empTerminated, UpdatedAt = DateTimeOffset.UtcNow };

        _db.Departments.Add(dept);
        _db.JobPositions.Add(pos);
        _db.Employees.AddRange(empActive, empLocked, empTerminated);
        _db.Accounts.AddRange(accActive, accLocked, accTerm);
        _db.Roles.AddRange(_adminRole, _deptManagerRole);
        _db.Permissions.AddRange(_workRead, _kpiRead, _roleUpdate, _workTypeApprove, _fullAccess);
        _db.UserRoles.AddRange(
            new UserRole { Id = Guid.NewGuid(), AccountId = accActive.Id, RoleId = _deptManagerRole.Id, UpdatedAt = DateTimeOffset.UtcNow },
            new UserRole { Id = Guid.NewGuid(), AccountId = accLocked.Id, RoleId = _deptManagerRole.Id, UpdatedAt = DateTimeOffset.UtcNow },
            new UserRole { Id = Guid.NewGuid(), AccountId = accTerm.Id, RoleId = _deptManagerRole.Id, UpdatedAt = DateTimeOffset.UtcNow });
        _db.RolePermissions.AddRange(
            new RolePermissionAssignment { Id = Guid.NewGuid(), RoleId = _deptManagerRole.Id, PermissionId = _workRead.Id, Scope = "Dept", UpdatedAt = DateTimeOffset.UtcNow },
            new RolePermissionAssignment { Id = Guid.NewGuid(), RoleId = _adminRole.Id, PermissionId = _roleUpdate.Id, Scope = "All", UpdatedAt = DateTimeOffset.UtcNow });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task GetRoleAccountsReturnsOrderedAccountsWithDerivedStatus()
    {
        await SeedAsync();
        var accounts = await CreateService().GetRoleAccountsAsync(_deptManagerRole.Id);

        Assert.Equal(["NV001", "NV002", "NV003"], accounts.Select(a => a.EmployeeCode));
        Assert.Equal(["LOCKED", "ACTIVE", "EMPLOYEE_TERMINATED"], accounts.Select(a => a.Status));
        Assert.All(accounts, a => Assert.Equal("Phòng Kinh doanh", a.DepartmentName));
    }

    [Fact]
    public async Task GetRoleAccountsThrowsNotFoundForUnknownRole()
    {
        await SeedAsync();
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateService().GetRoleAccountsAsync(Guid.NewGuid()));
        Assert.Equal(ErrorCodes.RoleNotFound, ex.ErrorCode);
    }

    [Fact]
    public async Task GetPermissionMatrixExcludesFullAccessAndMarksSystemAdminLocks()
    {
        await SeedAsync();
        var matrix = await CreateService().GetPermissionMatrixAsync(_adminRole.Id);

        Assert.Equal(_adminRole.Id, matrix.RoleId);
        Assert.Equal(RoleCodes.SystemAdmin, matrix.RoleCode);
        Assert.Equal("Quản trị hệ thống", matrix.RoleName);
        var allItems = matrix.Modules.SelectMany(m => m.Permissions).ToList();
        Assert.DoesNotContain(allItems, p => p.Code == "FULL_ACCESS");

        var roleUpdate = Assert.Single(allItems, p => p.Code == "ROLE_UPDATE");
        Assert.True(roleUpdate.Locked);
        Assert.Equal("ROLE_UPDATE_ADMIN_LOCKED", roleUpdate.LockReasonCode);
        Assert.Equal("All", roleUpdate.Scope);

        var excluded = Assert.Single(allItems, p => p.Code == "WORK_TYPE_APPROVE");
        Assert.True(excluded.Locked);
        Assert.Equal("SYSTEM_ADMIN_EXCLUDED", excluded.LockReasonCode);
    }

    [Fact]
    public async Task UpdatePermissionMatrixGrantsUpdatesRevokesInvalidatesCacheAndLogsHistory()
    {
        await SeedAsync();
        var service = CreateService();
        var before = await service.GetPermissionMatrixAsync(_deptManagerRole.Id);

        var updated = await service.UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                before.Version,
                [
                    new RolePermissionChangeRequestDto(_workRead.Id, "Branch"),
                    new RolePermissionChangeRequestDto(_kpiRead.Id, "All"),
                ]));

        Assert.True(updated.Version > before.Version);
        var items = updated.Modules.SelectMany(m => m.Permissions).ToList();
        Assert.Equal("Branch", items.Single(p => p.PermissionId == _workRead.Id).Scope);
        Assert.Equal("All", items.Single(p => p.PermissionId == _kpiRead.Id).Scope);
        Assert.Contains(_deptManagerRole.Id, _permissionService.InvalidatedRoleIds);

        // Revoke WORK_READ
        var afterRevoke = await service.UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                updated.Version,
                [new RolePermissionChangeRequestDto(_workRead.Id, null)]));
        Assert.Null(afterRevoke.Modules.SelectMany(m => m.Permissions).Single(p => p.PermissionId == _workRead.Id).Scope);

        // History contains both audit entries newest first
        var history = await service.GetRoleHistoryAsync(_deptManagerRole.Id);
        Assert.Equal(2, history.Count);
        Assert.Equal("Quản trị viên", history[0].ActorName);
        var revokeChange = Assert.Single(history[0].Changes);
        Assert.Equal("WORK_READ", revokeChange.PermissionCode);
        Assert.Equal("Branch", revokeChange.OldScope);
        Assert.Null(revokeChange.NewScope);
    }

    [Fact]
    public async Task UpdatePermissionMatrixRejectsStaleVersionConflict()
    {
        await SeedAsync();
        var ex = await Assert.ThrowsAsync<ConflictException>(() => CreateService().UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                12345L,
                [new RolePermissionChangeRequestDto(_workRead.Id, "All")])));
        Assert.Equal(ErrorCodes.VersionConflict, ex.ErrorCode);
    }

    [Fact]
    public async Task UpdatePermissionMatrixRejectsLockedPermissionWithForbidden()
    {
        await SeedAsync();
        var before = await CreateService().GetPermissionMatrixAsync(_adminRole.Id);

        await Assert.ThrowsAsync<ForbiddenException>(() => CreateService().UpdatePermissionMatrixAsync(
            _adminRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                before.Version,
                [new RolePermissionChangeRequestDto(_roleUpdate.Id, null)])));
    }

    [Fact]
    public async Task UpdatePermissionMatrixValidatesEmptyDuplicatesUnknownAndInvalidScope()
    {
        await SeedAsync();
        var service = CreateService();
        var before = await service.GetPermissionMatrixAsync(_deptManagerRole.Id);

        await Assert.ThrowsAsync<ValidationException>(() => service.UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(before.Version, [])));

        await Assert.ThrowsAsync<ValidationException>(() => service.UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                before.Version,
                [
                    new RolePermissionChangeRequestDto(_workRead.Id, "Own"),
                    new RolePermissionChangeRequestDto(_workRead.Id, "Dept"),
                ])));

        await Assert.ThrowsAsync<ValidationException>(() => service.UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                before.Version,
                [new RolePermissionChangeRequestDto(Guid.NewGuid(), "Own")])));

        await Assert.ThrowsAsync<ValidationException>(() => service.UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                before.Version,
                [new RolePermissionChangeRequestDto(_workRead.Id, "InvalidScope")])));

        // KPI_READ only allows "All", so "Own" is rejected
        await Assert.ThrowsAsync<ValidationException>(() => service.UpdatePermissionMatrixAsync(
            _deptManagerRole.Id,
            new UpdateRolePermissionMatrixRequestDto(
                before.Version,
                [new RolePermissionChangeRequestDto(_kpiRead.Id, "Own")])));

        var kpiItem = before.Modules.SelectMany(m => m.Permissions).Single(p => p.Code == "KPI_READ");
        Assert.Equal(["All"], kpiItem.AllowedScopes);
        var workItem = before.Modules.SelectMany(m => m.Permissions).Single(p => p.Code == "WORK_READ");
        Assert.Equal(["Own", "Dept", "Branch", "All"], workItem.AllowedScopes);
    }

    [Fact]
    public async Task GetRoleHistoryHandlesMalformedJsonAndUnknownRole()
    {
        await SeedAsync();
        _db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = RolePermissionService.RolePermissionsAuditEntity,
            EntityId = _deptManagerRole.Id.ToString(),
            Action = "Update",
            OldValues = "{broken",
            NewValues = null,
            ActorName = null,
            OccurredAt = DateTimeOffset.UtcNow,
        });
        await _db.SaveChangesAsync();

        var history = await CreateService().GetRoleHistoryAsync(_deptManagerRole.Id);
        var entry = Assert.Single(history);
        Assert.Equal("System", entry.ActorName);
        Assert.Empty(entry.Changes);

        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateService().GetRoleHistoryAsync(Guid.NewGuid()));
        Assert.Equal(ErrorCodes.RoleNotFound, ex.ErrorCode);
    }

    private sealed class RecordingPermissionService : IPermissionService
    {
        public List<Guid> InvalidatedRoleIds { get; } = [];

        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([]);

        public Task<bool> HasPermissionAsync(Guid accountId, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task InvalidateUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken)
        {
            InvalidatedRoleIds.Add(roleId);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedAuditContextProvider(AuditContext context) : IAuditContextProvider
    {
        public AuditContext GetContext() => context;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow()
        {
            _now = _now.AddSeconds(1);
            return _now;
        }
    }
}
