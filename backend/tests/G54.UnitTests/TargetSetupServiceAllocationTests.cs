using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace G54.UnitTests;

public sealed class TargetSetupServiceAllocationTests
{
    private sealed record Fixture(AppDbContext Db, TargetSetupService Service, Guid BranchId, Guid DeptId,
        Guid KpiId, Guid YearPeriodId, Guid Q1Id, TargetAssignment BranchYearTarget);

    private static async Task<Fixture> CreateAsync(PeriodStatus status = PeriodStatus.Open)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new AppDbContext(options);

        var branch = new Department { Id = Guid.NewGuid(), Code = "BR", Name = "Branch", LevelType = DepartmentLevelType.Branch };
        var dept = new Department { Id = Guid.NewGuid(), Code = "D1", Name = "Dept", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch.Id };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "G", Name = "G" };
        var kpi = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = group.Id, Code = "K1", Name = "Open accounts", Unit = "count" };
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026", Name = "2026", PeriodType = PeriodType.Year, StartDate = new(2026, 1, 1), EndDate = new(2026, 12, 31), Status = status };
        var q1 = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026-Q1", Name = "Q1", PeriodType = PeriodType.Quarter, StartDate = new(2026, 1, 1), EndDate = new(2026, 3, 31), Status = status };
        var months = Enumerable.Range(1, 3).Select(m => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"2026-{m:00}",
            Name = $"M{m}",
            PeriodType = PeriodType.Month,
            StartDate = new(2026, m, 1),
            EndDate = new DateOnly(2026, m, 1).AddMonths(1).AddDays(-1),
            Status = status,
        }).ToList();
        var days = Enumerable.Range(0, 90).Select(i => new DateOnly(2026, 1, 1).AddDays(i)).Select(d => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "D" + d.DayNumber,
            Name = "day",
            PeriodType = PeriodType.Day,
            StartDate = d,
            EndDate = d,
            Status = status,
        }).ToList();
        var branchYearTarget = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            DepartmentId = branch.Id,
            KpiDefinitionId = kpi.Id,
            EvaluationPeriodId = year.Id,
            TargetValue = 1000,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
        };

        db.Departments.AddRange(branch, dept);
        db.KpiGroups.Add(group);
        db.KpiDefinitions.Add(kpi);
        db.EvaluationPeriods.AddRange(year, q1);
        db.EvaluationPeriods.AddRange(months);
        db.EvaluationPeriods.AddRange(days);
        db.TargetAssignments.Add(branchYearTarget);
        await db.SaveChangesAsync();

        return new Fixture(db, new TargetSetupService(new UnitOfWork(db), new AllocationPermissions(admin: true), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService()), branch.Id, dept.Id, kpi.Id, year.Id, q1.Id, branchYearTarget);
    }

    private static TargetSetupService NonAdmin(Fixture f) =>
        new TargetSetupService(new UnitOfWork(f.Db), new AllocationPermissions(admin: false), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());

    /// <summary>Adds a sibling department D2 under the branch and an active employee account in <paramref name="departmentId"/>.</summary>
    private static async Task<(Guid SiblingId, Guid AccountId)> SeedScopeAsync(Fixture f, Guid? departmentId = null)
    {
        var sibling = new Department { Id = Guid.NewGuid(), Code = "D2", Name = "Dept2", LevelType = DepartmentLevelType.Department, ParentDepartmentId = f.BranchId };
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "MGR",
            FullName = "Manager",
            Email = "mgr@x.local",
            DepartmentId = departmentId ?? f.DeptId,
            JobPositionId = Guid.NewGuid(),
            Status = EmployeeStatus.Active,
        };
        var account = new Account { Id = Guid.NewGuid(), EmployeeId = employee.Id, Username = "mgr", PasswordHash = "h" };
        f.Db.Departments.Add(sibling);
        f.Db.Employees.Add(employee);
        f.Db.Accounts.Add(account);
        await f.Db.SaveChangesAsync();
        return (sibling.Id, account.Id);
    }

    [Fact]
    public async Task Tree_YearWithQuarterSplitAndDepartmentAllocation_CountsAllocationOnce()
    {
        var f = await CreateAsync();
        TargetAssignment Child(Guid departmentId, Guid periodId, Guid? parentId) => new()
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parentId ?? f.BranchYearTarget.Id,
            DepartmentId = departmentId,
            KpiDefinitionId = f.KpiId,
            EvaluationPeriodId = periodId,
            TargetValue = 1000,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
        };
        var deptYear = Child(f.DeptId, f.YearPeriodId, null);
        f.Db.TargetAssignments.AddRange(Child(f.BranchId, f.Q1Id, null), deptYear, Child(f.DeptId, f.Q1Id, deptYear.Id));
        await f.Db.SaveChangesAsync();

        var root = Assert.Single(await f.Service.GetTreeAsync(f.BranchId, 2026, null, Guid.NewGuid()));

        Assert.Equal("YEAR", root.PeriodType);
        Assert.Equal("DRAFT", root.Status);
        Assert.Equal(1000m, root.AllocatedValue);
        Assert.Equal(1000m, root.Children.Single(c => c.Id == deptYear.Id).AllocatedValue);
    }

    [Fact]
    public async Task Tree_OtherBranchOrUnknownAccount_IsForbidden()
    {
        var f = await CreateAsync();
        var otherBranch = new Department { Id = Guid.NewGuid(), Code = "BR2", Name = "Branch2", LevelType = DepartmentLevelType.Branch };
        f.Db.Departments.Add(otherBranch);
        await f.Db.SaveChangesAsync();
        var (_, outsider) = await SeedScopeAsync(f, otherBranch.Id);
        var service = NonAdmin(f);

        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetTreeAsync(f.BranchId, 2026, null, outsider));
        await Assert.ThrowsAsync<ForbiddenException>(() => service.GetTreeAsync(f.BranchId, 2026, null, Guid.NewGuid()));
    }

    private sealed class AllocationPermissions(bool admin) : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([]);

        public Task<bool> HasPermissionAsync(Guid id, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(admin && resource == "target" && action == "manage" && requiredScope == "All");

        public Task InvalidateUserPermissionsAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
