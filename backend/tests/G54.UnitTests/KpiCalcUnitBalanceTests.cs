// Spec rule B06/B08: BALANCE KPIs at unit level. A unit's Actual is the sum of each attributed employee's
// closing-date balance snapshot, attribution decided by department HISTORY at the closing date (not
// Employee.DepartmentId), using the latest revision, on exactly the closing date.
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Department;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.SystemParameter;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcUnitBalanceTests
{
    [Fact]
    public async Task B06_TwoEmployeesSumToCompleteAndBranchTotalsItsDepartments()
    {
        await using var data = new Scenario();
        var rm1 = data.AddEmployee("RM-01", data.P1);
        var rm2 = data.AddEmployee("RM-02", data.P1);
        await data.Db.SaveChangesAsync();
        await data.RecordSnapshotAsync(rm1.Id, data.ClosingDate, 30m);
        await data.RecordSnapshotAsync(rm2.Id, data.ClosingDate, 35m);

        var p1 = await data.ReadOverviewAsync(data.P1.Id);
        Assert.Equal(65m, p1.ActualValue);
        Assert.Equal("COMPLETE", p1.BalanceStatus);

        var branch = await data.ReadOverviewAsync(data.Hn.Id);
        Assert.Equal(65m, branch.ActualValue);
        Assert.Equal("COMPLETE", branch.BalanceStatus);

        var dashboard = await data.ReadBranchDashboardAsync();
        Assert.Equal(65m, dashboard.ActualValue);
        Assert.Equal("COMPLETE", dashboard.BalanceStatus);
    }

    [Fact]
    public async Task B08_OneOfThreeMissingSnapshotIsPartial()
    {
        await using var data = new Scenario();
        var rm1 = data.AddEmployee("RM-01", data.P1);
        var rm2 = data.AddEmployee("RM-02", data.P1);
        var rm3 = data.AddEmployee("RM-03", data.P1);
        await data.Db.SaveChangesAsync();
        await data.RecordSnapshotAsync(rm1.Id, data.ClosingDate, 30m);
        await data.RecordSnapshotAsync(rm2.Id, data.ClosingDate, 35m);
        _ = rm3;

        var p1 = await data.ReadOverviewAsync(data.P1.Id);
        Assert.Equal(65m, p1.ActualValue);
        Assert.Equal("PARTIAL", p1.BalanceStatus);
    }

    [Fact]
    public async Task NoSnapshotsIsNoData()
    {
        await using var data = new Scenario();
        data.AddEmployee("RM-01", data.P1);
        await data.Db.SaveChangesAsync();

        var p1 = await data.ReadOverviewAsync(data.P1.Id);
        Assert.Null(p1.ActualValue);
        Assert.Equal("NO_DATA", p1.BalanceStatus);
    }

    [Fact]
    public async Task TransferEffectiveLastMonthCountsToTheNewDepartmentOnly()
    {
        await using var data = new Scenario();
        var rm = data.AddEmployee("RM-01", data.P1);
        var transferDate = new DateOnly(2027, 3, 1); // 1st of the last month of the Q1 period
        data.CloseHistory(rm, transferDate);
        data.History(rm, data.P2, transferDate, null);
        // History wins over Employee.DepartmentId: keep the current field pointing at the OLD department.
        rm.DepartmentId = data.P1.Id;
        await data.Db.SaveChangesAsync();
        await data.RecordSnapshotAsync(rm.Id, data.ClosingDate, 40m);

        var p1 = await data.ReadOverviewAsync(data.P1.Id);
        Assert.Null(p1.ActualValue);
        Assert.Equal("NO_DATA", p1.BalanceStatus);

        var p2 = await data.ReadOverviewAsync(data.P2.Id);
        Assert.Equal(40m, p2.ActualValue);
        Assert.Equal("COMPLETE", p2.BalanceStatus);
    }

    [Fact]
    public async Task LatestRevisionWins()
    {
        await using var data = new Scenario();
        var rm = data.AddEmployee("RM-01", data.P1);
        await data.Db.SaveChangesAsync();
        await data.RecordSnapshotAsync(rm.Id, data.ClosingDate, 860m);
        await data.RecordSnapshotAsync(rm.Id, data.ClosingDate, 858.9m, "revision 2");

        var p1 = await data.ReadOverviewAsync(data.P1.Id);
        Assert.Equal(858.9m, p1.ActualValue);
        Assert.Equal("COMPLETE", p1.BalanceStatus);
    }

    /// <summary>
    /// Branch CN-HN with departments P1 and P2, one BALANCE KPI with an Active target on each unit for the Q1 2027
    /// period, and a clock fixed one day after the period ends so the closing date is exactly the period's end date.
    /// </summary>
    private sealed class Scenario : IAsyncDisposable
    {
        private static readonly DateTimeOffset Now = new(2027, 4, 1, 8, 0, 0, TimeSpan.Zero);
        private readonly JobPosition _position;
        private readonly Account _branchManager;

        public Scenario()
        {
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            Hn = Unit("CN-HN", DepartmentLevelType.Branch, null);
            P1 = Unit("P1", DepartmentLevelType.Department, Hn.Id);
            P2 = Unit("P2", DepartmentLevelType.Department, Hn.Id);
            _position = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionCodes.Sales, Title = "RM", Status = RecordStatus.Active };
            Db.JobPositions.Add(_position);

            // No EmployeeDepartmentHistory row for the branch manager: attribution is decided by history alone, so a
            // manager with no history row never counts as an attributed employee for a BALANCE KPI.
            var branchManagerEmployee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = "BM-HN",
                FullName = "BM-HN",
                Email = "bm-hn@test.example",
                DepartmentId = Hn.Id,
                JobPositionId = _position.Id,
                Status = EmployeeStatus.Active,
            };
            Db.Employees.Add(branchManagerEmployee);
            _branchManager = new Account
            {
                Id = Guid.NewGuid(),
                EmployeeId = branchManagerEmployee.Id,
                Username = "bm-hn",
                PasswordHash = "test",
            };
            Db.Accounts.Add(_branchManager);

            var group = new KpiGroup { Id = Guid.NewGuid(), Code = "BUSINESS", Name = "Business", Status = KpiStatus.Active };
            Kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "LOAN_OUTSTANDING",
                Name = "Loan outstanding",
                Unit = "tỷ VND",
                AggregationType = KpiAggregationType.Balance,
                Direction = KpiDirection.HigherBetter,
                ConversionBasis = KpiValueSource.Amount,
                Status = KpiStatus.Active,
            };
            Db.KpiGroups.Add(group);
            Db.KpiDefinitions.Add(Kpi);

            Quarter = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = "2027-Q1",
                Name = "2027-Q1",
                PeriodType = PeriodType.Quarter,
                StartDate = new DateOnly(2027, 1, 1),
                EndDate = new DateOnly(2027, 3, 31),
                Status = PeriodStatus.Open,
            };
            Db.EvaluationPeriods.Add(Quarter);

            foreach (var unit in new[] { Hn, P1, P2 })
            {
                Db.TargetAssignments.Add(new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    DepartmentId = unit.Id,
                    KpiDefinitionId = Kpi.Id,
                    EvaluationPeriodId = Quarter.Id,
                    Version = 1,
                    TargetValue = 100m,
                    Status = TargetAssignmentStatus.Active,
                    SplitDimension = TargetSplitDimension.Org,
                    EffectiveFrom = Quarter.StartDate,
                    CreatedAt = Now,
                    AssignedAt = Now,
                    ApprovedAt = Now,
                });
            }

            ClosingDate = Quarter.EndDate;
            Clock = new FixedClock(Now);
            DowngradeTestData.Seed(Db);
        }

        public AppDbContext Db { get; }
        public Department Hn { get; }
        public Department P1 { get; }
        public Department P2 { get; }
        public KpiDefinition Kpi { get; }
        public EvaluationPeriod Quarter { get; }
        public DateOnly ClosingDate { get; }
        public TimeProvider Clock { get; }

        /// <summary>Adds the employee and one open-ended HISTORY row in <paramref name="unit"/> from the period start.</summary>
        public Employee AddEmployee(string code, Department unit)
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
            History(employee, unit, Quarter.StartDate, null);
            return employee;
        }

        /// <summary>Adds one HISTORY row; close the current open-ended row with its own call before adding the next.</summary>
        public void History(Employee employee, Department department, DateOnly effectiveFrom, DateOnly? effectiveTo) =>
            Db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                DepartmentId = department.Id,
                EffectiveFrom = effectiveFrom,
                EffectiveTo = effectiveTo,
            });

        /// <summary>Closes the employee's current open-ended HISTORY row at <paramref name="effectiveTo"/>.</summary>
        public void CloseHistory(Employee employee, DateOnly effectiveTo)
        {
            var open = Db.EmployeeDepartmentHistories.Local.Single(h => h.EmployeeId == employee.Id && h.EffectiveTo == null);
            open.EffectiveTo = effectiveTo;
        }

        public async Task RecordSnapshotAsync(Guid employeeId, DateOnly date, decimal value, string? changeReason = null) =>
            await new KpiBalanceSnapshotService(Db, Clock).RecordAsync(
                employeeId, Kpi.Id, date, value, "unit balance test", changeReason);

        public async Task<DepartmentKpiPerformanceDto> ReadOverviewAsync(Guid departmentId)
        {
            var service = new DepartmentService(
                Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.Branch, "ORGANIZATION_READ")),
                Clock, Options.Create(new SystemParametersOptions()));
            var overview = await service.GetOverviewAsync(_branchManager.Id, departmentId, Quarter.Id);
            var row = Assert.Single(overview.Performance.Kpis);
            Assert.Equal(row.BalanceStatus, Assert.Single(overview.Performance.KpiGroups.SelectMany(g => g.Kpis)).BalanceStatus);
            return row;
        }

        public async Task<DepartmentEvaluationGroupKpiDto> ReadBranchDashboardAsync()
        {
            var evaluation = new EvaluationService(
                Db, Microsoft.Extensions.Logging.Abstractions.NullLogger<EvaluationService>.Instance,
                new FakePermissionService(null, new UserPermissionDto("evaluation", "read", PermissionScopes.Branch, "EVALUATION_READ")),
                new PerformanceScoreCalculator(Db, new PerformanceScoreFormula()), new RecordingNotifier(), Clock);
            var dashboard = await evaluation.GetBranchEvaluationDashboardAsync(Quarter.Id, null, Hn.Id, _branchManager.Id);
            return Assert.Single(dashboard.Performance.KpiGroups.SelectMany(g => g.Kpis));
        }

        private Department Unit(string code, DepartmentLevelType level, Guid? parent)
        {
            var unit = new Department
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = code,
                LevelType = level,
                ParentDepartmentId = parent,
                Status = RecordStatus.Active,
            };
            Db.Departments.Add(unit);
            return unit;
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
