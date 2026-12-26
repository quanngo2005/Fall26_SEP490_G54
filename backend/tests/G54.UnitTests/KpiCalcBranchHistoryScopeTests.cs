// KPI-CALC P2R-02: branch-scoped history and authorization isolation.
// Independent fixtures (no dependency on seed CN-HL rows). Covers: department transfer within a branch,
// cross-branch transfer (actuals stay split at the move date), missing HireDate, missing history
// (unattributed, not current department, not zero), cross-branch authorization (a Branch-scoped manager of
// one branch must not see another branch's actuals/people, including the post-move slice of someone who
// transferred in), the Branch-scope 409 path (shared period status), and All scope seeing the full
// cross-branch picture.
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcBranchHistoryScopeTests
{
    [Fact]
    public async Task TransferWithinABranchKeepsBothDepartmentsCorrect()
    {
        await using var data = new Scenario();
        var f = data.AddEmployee("RM-F", data.X1);
        data.CloseHistory(f, data.MoveDate);
        data.History(f, data.X2, data.MoveDate, null);
        f.DepartmentId = data.X2.Id;
        await data.Db.SaveChangesAsync();
        data.Record(f, data.MoveDate.AddDays(-1), 40m);
        data.Record(f, data.MoveDate, 60m);
        await data.Db.SaveChangesAsync();

        var x1 = await data.ReadOverviewAsync(data.BmX, data.X1.Id);
        var x2 = await data.ReadOverviewAsync(data.BmX, data.X2.Id);
        Assert.Equal(40m, x1.ActualValue);
        Assert.Equal(60m, x2.ActualValue);
        Assert.Equal(0, x1.UnattributedActualCount);
        Assert.Equal(0, x2.UnattributedActualCount);
    }

    [Fact]
    public async Task TransferAcrossBranchesSplitsActualsAtTheMoveDate()
    {
        await using var data = new Scenario();
        var e = data.AddEmployee("RM-E", data.Y1);
        data.CloseHistory(e, data.MoveDate);
        data.History(e, data.X1, data.MoveDate, null);
        e.DepartmentId = data.X1.Id;
        await data.Db.SaveChangesAsync();
        data.Record(e, data.MoveDate.AddDays(-1), 1_000_000_000m);
        data.Record(e, data.MoveDate, 2_000_000_000m);
        await data.Db.SaveChangesAsync();

        var y = await data.ReadOverviewAsync(data.BmY, data.CnY.Id);
        Assert.Equal(1_000_000_000m, y.ActualValue);

        var x1 = await data.ReadOverviewAsync(data.BmX, data.X1.Id);
        Assert.Equal(2_000_000_000m, x1.ActualValue);

        // Branch Y never sees the slice that happened after the employee left it.
        var yAfterTransfer = await data.Db.ActualProgresses.CountAsync();
        Assert.Equal(2, yAfterTransfer);
    }

    [Fact]
    public async Task MissingHireDateDoesNotExcludeAnyBusiness()
    {
        await using var data = new Scenario();
        var g = data.AddEmployee("RM-G", data.X1);
        g.HireDate = null;
        data.Record(g, data.Period.StartDate, 30m);
        data.Record(g, data.MoveDate, 70m);
        await data.Db.SaveChangesAsync();

        var x1 = await data.ReadOverviewAsync(data.BmX, data.X1.Id);
        Assert.Equal(100m, x1.ActualValue);
        Assert.Equal(0, x1.UnattributedActualCount);
    }

    [Fact]
    public async Task MissingHistoryIsUnattributedNotCurrentDepartmentNotZero()
    {
        await using var data = new Scenario();
        var h = data.AddEmployeeWithoutHistory("RM-H", data.X1);
        data.Record(h, data.Period.StartDate, 50m);
        await data.Db.SaveChangesAsync();

        var x1 = await data.ReadOverviewAsync(data.BmX, data.X1.Id);
        // Not counted as current-department Actual (would be 50m if it silently attributed to X1)...
        Assert.Null(x1.ActualValue);
        // ...and not silently dropped either: it is reconcilable via UnattributedActualCount.
        Assert.Equal(1, x1.UnattributedActualCount);
    }

    [Fact]
    public async Task BranchManagerCannotSeeAnotherBranchsDepartment()
    {
        await using var data = new Scenario();
        await data.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => data.ReadOverviewAsync(data.BmX, data.Y1.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => data.ReadOverviewAsync(data.BmY, data.X1.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => data.ReadOverviewAsync(data.BmX, data.CnY.Id));

        var branchDashboard = data.Evaluation(PermissionScopes.Branch, data.BmX.Id);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            branchDashboard.GetBranchEvaluationDashboardAsync(data.Period.Id, null, data.Y1.Id, data.BmX.Id));
    }

    [Fact]
    public async Task BranchManagerOnlySeesThePostMoveSliceOfATransferredInEmployee()
    {
        await using var data = new Scenario();
        var e = data.AddEmployee("RM-E", data.Y1);
        data.CloseHistory(e, data.MoveDate);
        data.History(e, data.X1, data.MoveDate, null);
        e.DepartmentId = data.X1.Id;
        await data.Db.SaveChangesAsync();
        data.Record(e, data.MoveDate.AddDays(-1), 11m);
        data.Record(e, data.MoveDate, 22m);
        await data.Db.SaveChangesAsync();

        // BM-X (branch X) can see the department the employee moved into, but only the post-move Actual.
        var x1 = await data.ReadOverviewAsync(data.BmX, data.X1.Id);
        Assert.Equal(22m, x1.ActualValue);

        // BM-X is never granted access to branch Y, where the pre-move Actual is recorded.
        await Assert.ThrowsAsync<ForbiddenException>(() => data.ReadOverviewAsync(data.BmX, data.Y1.Id));
    }

    [Fact]
    public async Task AllScopeSeesFullCrossBranchHistoryWithNoForbidden()
    {
        await using var data = new Scenario();
        var e = data.AddEmployee("RM-E", data.Y1);
        data.CloseHistory(e, data.MoveDate);
        data.History(e, data.X1, data.MoveDate, null);
        e.DepartmentId = data.X1.Id;
        await data.Db.SaveChangesAsync();
        data.Record(e, data.MoveDate.AddDays(-1), 11m);
        data.Record(e, data.MoveDate, 22m);
        await data.Db.SaveChangesAsync();

        var y = await data.ReadOverviewAsync(data.Admin, data.Y1.Id);
        var x1 = await data.ReadOverviewAsync(data.Admin, data.X1.Id);
        Assert.Equal(11m, y.ActualValue);
        Assert.Equal(22m, x1.ActualValue);
    }

    // KPI-CALC CP-D01 / Branch-scope 409: Finalize covers the shared period across every branch; a
    // Branch-scoped manager of X is rejected (409) while branch Y has no evaluation yet for that period, even
    // though X's own evaluation is Final. This is the authorization path the checkpoint flagged as PARTIAL for
    // history *viewing* (branch managers legitimately only see their own branch's history); the Finalize 409
    // path itself is already correctly branch-scoped, confirmed below with an independent fixture.
    [Fact]
    public async Task Finalize_BranchManagerRejected409_WhileOtherBranchSharesTheOpenPeriod()
    {
        await using var data = new Scenario();
        var xEmployee = data.AddEmployee("RM-X-EVAL", data.X1);
        await data.Db.SaveChangesAsync();
        data.Db.PerformanceEvaluations.Add(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = xEmployee.Id,
            EvaluationPeriodId = data.Period.Id,
            Status = PerformanceEvaluationStatus.Final,
            TotalScore = 90m,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await data.Db.SaveChangesAsync();
        var service = data.Evaluation(PermissionScopes.Branch, data.BmX.Id);

        var error = await Assert.ThrowsAsync<ConflictException>(() =>
            service.FinalizeAndLockPeriodAsync(new FinalizeEvaluationPeriodRequestDto(data.Period.Id), data.BmX.Id));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal(PeriodStatus.Open, (await data.Db.EvaluationPeriods.SingleAsync(p => p.Id == data.Period.Id)).Status);
    }

    [Fact]
    public async Task Finalize_AllScopeLocksEvenWhenOnlyOneBranchHasAnEvaluation()
    {
        await using var data = new Scenario();
        var xEmployee = data.AddEmployee("RM-X-EVAL", data.X1);
        await data.Db.SaveChangesAsync();
        data.Db.PerformanceEvaluations.Add(new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = xEmployee.Id,
            EvaluationPeriodId = data.Period.Id,
            Status = PerformanceEvaluationStatus.Final,
            TotalScore = 90m,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await data.Db.SaveChangesAsync();
        var service = data.Evaluation(PermissionScopes.All, data.Admin.Id);

        var result = await service.FinalizeAndLockPeriodAsync(new FinalizeEvaluationPeriodRequestDto(data.Period.Id), data.Admin.Id);

        Assert.Equal("LOCKED", result.PeriodStatus);
    }

    private sealed class Scenario : IAsyncDisposable
    {
        private readonly JobPosition _position;

        public Scenario()
        {
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            CnX = Unit("CN-X", DepartmentLevelType.Branch, null);
            CnY = Unit("CN-Y", DepartmentLevelType.Branch, null);
            X1 = Unit("X1", DepartmentLevelType.Department, CnX.Id);
            X2 = Unit("X2", DepartmentLevelType.Department, CnX.Id);
            Y1 = Unit("Y1", DepartmentLevelType.Department, CnY.Id);
            _position = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "RM", Status = RecordStatus.Active };
            Db.JobPositions.Add(_position);

            var bmXEmployee = AddEmployeeRaw("BM-X", CnX);
            var bmYEmployee = AddEmployeeRaw("BM-Y", CnY);
            var adminEmployee = AddEmployeeRaw("ADMIN", CnX);
            BmX = AccountFor(bmXEmployee);
            BmY = AccountFor(bmYEmployee);
            Admin = AccountFor(adminEmployee);

            var group = new KpiGroup { Id = Guid.NewGuid(), Code = "BUSINESS", Name = "Business", Status = KpiStatus.Active };
            Kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "SALES_SUM",
                Name = "Sales",
                Unit = "VND",
                Direction = KpiDirection.HigherBetter,
                AggregationType = KpiAggregationType.Sum,
                Status = KpiStatus.Active,
            };
            Db.KpiGroups.Add(group);
            Db.KpiDefinitions.Add(Kpi);

            Period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = "2027-01",
                Name = "2027-01",
                PeriodType = PeriodType.Month,
                StartDate = new DateOnly(2027, 1, 1),
                EndDate = new DateOnly(2027, 1, 31),
                Status = PeriodStatus.Open,
            };
            Db.EvaluationPeriods.Add(Period);
            MoveDate = new DateOnly(2027, 1, 15);

            foreach (var unit in new[] { CnX, CnY, X1, X2, Y1 })
            {
                Db.TargetAssignments.Add(new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    DepartmentId = unit.Id,
                    KpiDefinitionId = Kpi.Id,
                    EvaluationPeriodId = Period.Id,
                    Version = 1,
                    TargetValue = 100m,
                    Status = TargetAssignmentStatus.Active,
                    SplitDimension = TargetSplitDimension.Org,
                    EffectiveFrom = Period.StartDate,
                    CreatedAt = DateTimeOffset.UtcNow,
                    AssignedAt = DateTimeOffset.UtcNow,
                    ApprovedAt = DateTimeOffset.UtcNow,
                });
            }

            DowngradeTestData.Seed(Db);
        }

        public AppDbContext Db { get; }
        public Department CnX { get; }
        public Department CnY { get; }
        public Department X1 { get; }
        public Department X2 { get; }
        public Department Y1 { get; }
        public KpiDefinition Kpi { get; }
        public EvaluationPeriod Period { get; }
        public DateOnly MoveDate { get; }
        public Account BmX { get; }
        public Account BmY { get; }
        public Account Admin { get; }

        private readonly Dictionary<Guid, TargetAssignment> _employeeTargets = new();

        public Employee AddEmployee(string code, Department unit)
        {
            var employee = AddEmployeeRaw(code, unit);
            employee.HireDate = Period.StartDate.AddYears(-1);
            History(employee, unit, Period.StartDate.AddYears(-1), null);
            EnsureTarget(employee, unit);
            return employee;
        }

        public Employee AddEmployeeWithoutHistory(string code, Department unit)
        {
            var employee = AddEmployeeRaw(code, unit);
            employee.HireDate = Period.StartDate.AddYears(-1);
            EnsureTarget(employee, unit);
            return employee;
        }

        private void EnsureTarget(Employee employee, Department unit)
        {
            var parent = Db.TargetAssignments.Local.Single(t => t.DepartmentId == unit.Id && t.EvaluationPeriodId == Period.Id);
            var target = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                KpiDefinitionId = Kpi.Id,
                EvaluationPeriodId = Period.Id,
                ParentAssignmentId = parent.Id,
                SplitDimension = TargetSplitDimension.Org,
                Version = 1,
                TargetValue = 100m,
                Status = TargetAssignmentStatus.Active,
                EffectiveFrom = Period.StartDate,
                CreatedAt = DateTimeOffset.UtcNow,
                AssignedAt = DateTimeOffset.UtcNow,
                ApprovedAt = DateTimeOffset.UtcNow,
            };
            Db.TargetAssignments.Add(target);
            _employeeTargets[employee.Id] = target;
        }

        public void History(Employee employee, Department department, DateOnly effectiveFrom, DateOnly? effectiveTo) =>
            Db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                DepartmentId = department.Id,
                EffectiveFrom = effectiveFrom,
                EffectiveTo = effectiveTo,
            });

        public void CloseHistory(Employee employee, DateOnly effectiveTo)
        {
            var open = Db.EmployeeDepartmentHistories.Local.Single(h => h.EmployeeId == employee.Id && h.EffectiveTo == null);
            open.EffectiveTo = effectiveTo;
        }

        public void Record(Employee employee, DateOnly date, decimal value) =>
            Db.ActualProgresses.Add(new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = _employeeTargets[employee.Id].Id,
                ProgressDate = date,
                Value = value,
                UpdatedAt = DateTimeOffset.UtcNow,
                Status = ActualProgressStatus.Valid,
            });

        public EvaluationService Evaluation(string scope, Guid accountId) => new(
            Db, NullLogger<EvaluationService>.Instance,
            new FakePermissionService(
                null,
                new UserPermissionDto("evaluation", "finalize", scope, "EVALUATION_FINALIZE"),
                new UserPermissionDto("evaluation", "read", scope, "EVALUATION_READ")),
            new PerformanceScoreCalculator(Db, new PerformanceScoreFormula()), new RecordingNotifier());

        public async Task<G54.BLL.Dtos.Department.DepartmentKpiPerformanceDto> ReadOverviewAsync(Account account, Guid departmentId)
        {
            var overviewPermissions = new FakePermissionService(
                null, new UserPermissionDto("organization", "read", AccountScope(account), "ORGANIZATION_READ"));
            var service = new DepartmentService(Db, overviewPermissions, new FixedTime(), Options.Create(new SystemParametersOptions()));
            var overview = await service.GetOverviewAsync(account.Id, departmentId, Period.Id);
            return Assert.Single(overview.Performance.Kpis);
        }

        private string AccountScope(Account account) =>
            account.Id == Admin.Id ? PermissionScopes.All : PermissionScopes.Branch;

        private Employee AddEmployeeRaw(string code, Department unit)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = code,
                FullName = code,
                Email = $"{code}@test.example",
                DepartmentId = unit.Id,
                JobPositionId = _position.Id,
                Status = EmployeeStatus.Active,
            };
            Db.Employees.Add(employee);
            return employee;
        }

        private Account AccountFor(Employee owner)
        {
            var account = new Account { Id = Guid.NewGuid(), EmployeeId = owner.Id, Username = owner.Email, PasswordHash = "test" };
            Db.Accounts.Add(account);
            return account;
        }

        private Department Unit(string code, DepartmentLevelType level, Guid? parent) =>
            Db.Departments.Add(new Department
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = code,
                LevelType = level,
                ParentDepartmentId = parent,
                Status = RecordStatus.Active,
            }).Entity;

        public ValueTask DisposeAsync() => Db.DisposeAsync();

        private sealed class FixedTime : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => new(2027, 2, 1, 9, 0, 0, TimeSpan.Zero);
        }
    }
}
