using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TargetAssignment;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Repositories;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

public sealed class TargetAssignmentServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 8, 0, 0, TimeSpan.Zero);

    private readonly AppDbContext _db = new(
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private Department _branch = null!;
    private Department _dept = null!;
    private Department _deptOther = null!;
    private Employee _member = null!;
    private Guid _admin;
    private Guid _manager;
    private Guid _kpiId;
    private Guid _periodId;

    public void Dispose() => _db.Dispose();

    private TargetAssignmentService Service(bool admin) => new(
        new TargetAssignmentRepository(_db),
        new TargetAssignmentFeedbackRepository(_db),
        new FakePermissions(admin));

    /// <summary>BRANCH > (DEPT, DEPT_OTHER). The manager and the member belong to DEPT.</summary>
    private async Task SeedAsync()
    {
        _branch = Department("B", DepartmentLevelType.Branch, null);
        _dept = Department("D", DepartmentLevelType.Department, _branch.Id);
        _deptOther = Department("D2", DepartmentLevelType.Department, _branch.Id);
        _db.Departments.AddRange(_branch, _dept, _deptOther);

        var manager = Employee("MGR", _dept.Id);
        _member = Employee("MEM", _dept.Id);
        var admin = Employee("ADM", _branch.Id);
        _db.Employees.AddRange(manager, _member, admin);
        _manager = AddAccount(manager).Id;
        _admin = AddAccount(admin).Id;

        _kpiId = Guid.NewGuid();
        _periodId = Guid.NewGuid();
        await _db.SaveChangesAsync();
    }

    private static Department Department(string code, DepartmentLevelType level, Guid? parent) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        LevelType = level,
        ParentDepartmentId = parent,
        Status = RecordStatus.Active,
        LastSyncAt = Now,
        UpdatedAt = Now,
    };

    private static Employee Employee(string code, Guid departmentId) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code.ToLowerInvariant()}@x.local",
        DepartmentId = departmentId,
        JobPositionId = Guid.NewGuid(),
        Status = EmployeeStatus.Active,
        LastSyncAt = Now,
        UpdatedAt = Now,
    };

    private Account AddAccount(Employee employee)
    {
        var account = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            Username = employee.EmployeeCode,
            PasswordHash = "h",
            LastSyncAt = Now,
            UpdatedAt = Now,
        };
        _db.Accounts.Add(account);
        return account;
    }

    private async Task<TargetAssignment> StoreDepartmentTargetAsync(Department owner)
    {
        var target = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = _periodId,
            DepartmentId = owner.Id,
            Version = 1,
            TargetValue = 600,
            Status = TargetAssignmentStatus.Active,
            ApprovedAt = Now,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        _db.TargetAssignments.Add(target);
        await _db.SaveChangesAsync();
        return target;
    }

    private async Task<TargetAssignment> StoreEmployeeTargetAsync(Employee owner)
    {
        var target = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = _periodId,
            EmployeeId = owner.Id,
            Version = 1,
            TargetValue = 100,
            Status = TargetAssignmentStatus.Active,
            ApprovedAt = Now,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        _db.TargetAssignments.Add(target);
        await _db.SaveChangesAsync();
        return target;
    }

    [Fact]
    public async Task List_ScopesNonAdminsToTheirDepartmentTree()
    {
        await SeedAsync();
        var own = await StoreDepartmentTargetAsync(_dept);
        var other = await StoreDepartmentTargetAsync(_deptOther);
        var branch = await StoreDepartmentTargetAsync(_branch);

        var mine = await Service(admin: false).ListAsync(_manager, new TargetAssignmentQueryDto());
        var all = await Service(admin: true).ListAsync(_admin, new TargetAssignmentQueryDto());
        var filtered = await Service(admin: true).ListAsync(_admin, new TargetAssignmentQueryDto { DepartmentId = _deptOther.Id });

        Assert.Equal([own.Id], mine.Select(t => t.Id));
        Assert.Equal(3, all.Count);
        Assert.Equal([other.Id], filtered.Select(t => t.Id));
        Assert.DoesNotContain(branch.Id, mine.Select(t => t.Id));
    }

    [Fact]
    public async Task List_RejectsOutOfScopeUnknownDepartmentsAndBadStatus()
    {
        await SeedAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service(admin: false).ListAsync(_manager, new TargetAssignmentQueryDto { DepartmentId = _deptOther.Id }));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            Service(admin: true).ListAsync(_admin, new TargetAssignmentQueryDto { DepartmentId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<ValidationException>(() =>
            Service(admin: true).ListAsync(_admin, new TargetAssignmentQueryDto { Status = "NOPE" }));
    }

    [Fact]
    public async Task List_FeedbackAt_IsSetOnlyForAnsweredEmployeeTargets()
    {
        await SeedAsync();
        var answered = await StoreEmployeeTargetAsync(_member);
        var service = Service(admin: true);
        var untouched = (await service.ListAsync(_admin, new TargetAssignmentQueryDto())).Single(t => t.Id == answered.Id);
        // the employee confirms after the target's last update
        _db.TargetAssignmentFeedbacks.Add(new TargetAssignmentFeedback
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = answered.Id,
            EmployeeId = _member.Id,
            Type = TargetAssignmentFeedbackType.Confirm,
            CreatedAt = Now.AddHours(1),
        });
        await _db.SaveChangesAsync();

        var listed = (await service.ListAsync(_admin, new TargetAssignmentQueryDto())).ToList();
        var confirmed = listed.Single(t => t.Id == answered.Id);

        Assert.Equal("NOT_VIEWED", untouched.FeedbackStatus);
        Assert.Null(untouched.FeedbackAt);
        Assert.Equal("CONFIRMED", confirmed.FeedbackStatus);
        Assert.NotNull(confirmed.FeedbackAt);
        Assert.All(listed.Where(t => t.EmployeeId is null), t => Assert.Null(t.FeedbackAt));
    }

    /// <summary>Grants target:manage scope All to everyone when <paramref name="admin"/>.</summary>
    private sealed class FakePermissions(bool admin) : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([]);

        public Task<bool> HasPermissionAsync(Guid id, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(resource == "target" && action == "manage" &&
                ((admin && requiredScope == "All")));

        public Task InvalidateUserPermissionsAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
