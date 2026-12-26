// REV-04: restores quarterly BALANCE coverage at the calculator/service level (DepartmentService unit
// overview, backed by KpiBalanceSnapshotReader) after the Sales-dashboard-specific quarterly BALANCE test
// was removed because the Sales period selector (MyDashboardService.GetSalesAsync) is month-only.
// T03: Q1 2027 monthly closing-date snapshots January=846, February=849, March=858.9 (ty VND). The quarter's
// Actual is the closing-date snapshot of the quarter's LAST month (858.9 ty), never the sum of the three
// months (2,553.9 ty) - a BALANCE KPI is a point-in-time outstanding balance, not an accumulating flow.
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Department;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcQuarterBalanceTests
{
    private const decimal Ty = 1_000_000_000m;

    [Fact]
    public async Task T03_QuarterActualIsTheClosingMonthsBalance_NeverTheSumOfTheQuarter()
    {
        // Business date is after the quarter ends: the quarter is CLOSED, closing date = quarter EndDate.
        await using var data = new Scenario(new DateTimeOffset(2027, 4, 5, 8, 0, 0, TimeSpan.Zero));
        var rm = data.AddEmployee("RM-01", data.P1);
        await data.Db.SaveChangesAsync();
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 1, 31), 846m * Ty);
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 2, 28), 849m * Ty);
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 3, 31), 858.9m * Ty);

        var p1 = await data.ReadOverviewAsync(data.P1.Id);

        Assert.Equal(858.9m * Ty, p1.ActualValue);
        Assert.NotEqual((846m + 849m + 858.9m) * Ty, p1.ActualValue);
        Assert.Equal("COMPLETE", p1.BalanceStatus);
    }

    [Fact]
    public async Task LaterRevisionOfTheClosingMonthWins()
    {
        await using var data = new Scenario(new DateTimeOffset(2027, 4, 5, 8, 0, 0, TimeSpan.Zero));
        var rm = data.AddEmployee("RM-01", data.P1);
        await data.Db.SaveChangesAsync();
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 1, 31), 846m * Ty);
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 2, 28), 849m * Ty);
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 3, 31), 860m * Ty);
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 3, 31), 858.9m * Ty, "revision 2 - reconciliation");

        var p1 = await data.ReadOverviewAsync(data.P1.Id);

        Assert.Equal(858.9m * Ty, p1.ActualValue);
        Assert.Equal("COMPLETE", p1.BalanceStatus);
    }

    [Fact]
    public async Task QuarterStillOpen_UsesTheLatestAvailableClosingDate_AndIsPartialWhenNotEveryoneHasASnapshotThere()
    {
        // Business date falls inside the quarter: the quarter is OPEN, so the closing date is "yesterday"
        // (KpiBalanceSnapshotReader.ClosingDate), not the quarter's EndDate.
        var businessToday = new DateTimeOffset(2027, 2, 10, 8, 0, 0, TimeSpan.Zero);
        var latestClosingDate = new DateOnly(2027, 2, 9);
        await using var data = new Scenario(businessToday);
        var rm1 = data.AddEmployee("RM-01", data.P1);
        var rm2 = data.AddEmployee("RM-02", data.P1);
        await data.Db.SaveChangesAsync();
        await data.RecordSnapshotAsync(rm1.Id, new DateOnly(2027, 1, 31), 846m * Ty);
        await data.RecordSnapshotAsync(rm1.Id, latestClosingDate, 849.5m * Ty);
        // rm2 has no snapshot at all on the latest available closing date: one of two is missing.
        await data.RecordSnapshotAsync(rm2.Id, new DateOnly(2027, 1, 31), 300m * Ty);

        var p1 = await data.ReadOverviewAsync(data.P1.Id);

        Assert.Equal(849.5m * Ty, p1.ActualValue);
        Assert.Equal("PARTIAL", p1.BalanceStatus);
    }

    [Fact]
    public async Task QuarterStillOpen_NoOneSnapshottedOnTheLatestClosingDate_IsNoData()
    {
        var businessToday = new DateTimeOffset(2027, 2, 10, 8, 0, 0, TimeSpan.Zero);
        await using var data = new Scenario(businessToday);
        var rm = data.AddEmployee("RM-01", data.P1);
        await data.Db.SaveChangesAsync();
        // Only a January snapshot exists; nothing lands exactly on 2027-02-09 (yesterday).
        await data.RecordSnapshotAsync(rm.Id, new DateOnly(2027, 1, 31), 846m * Ty);

        var p1 = await data.ReadOverviewAsync(data.P1.Id);

        Assert.Null(p1.ActualValue);
        Assert.Equal("NO_DATA", p1.BalanceStatus);
    }

    /// <summary>Branch CN-HN with a single department P1, one BALANCE KPI with an Active target for Q1 2027.</summary>
    private sealed class Scenario : IAsyncDisposable
    {
        private static readonly DateTimeOffset Now = new(2027, 1, 1, 8, 0, 0, TimeSpan.Zero);
        private readonly JobPosition _position;
        private readonly Account _branchManager;

        public Scenario(DateTimeOffset businessNow)
        {
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            Hn = Unit("CN-HN", DepartmentLevelType.Branch, null);
            P1 = Unit("P1", DepartmentLevelType.Department, Hn.Id);
            _position = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "RM", Status = RecordStatus.Active };
            Db.JobPositions.Add(_position);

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
            _branchManager = new Account { Id = Guid.NewGuid(), EmployeeId = branchManagerEmployee.Id, Username = "bm-hn", PasswordHash = "test" };
            Db.Accounts.Add(_branchManager);

            var group = new KpiGroup { Id = Guid.NewGuid(), Code = "BUSINESS", Name = "Business", Status = KpiStatus.Active };
            Kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "LOAN_OUTSTANDING",
                Name = "Loan outstanding",
                Unit = "ty VND",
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

            foreach (var unit in new[] { Hn, P1 })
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

            Clock = new FixedClock(businessNow);
            DowngradeTestData.Seed(Db);
        }

        public AppDbContext Db { get; }
        public Department Hn { get; }
        public Department P1 { get; }
        public KpiDefinition Kpi { get; }
        public EvaluationPeriod Quarter { get; }
        public TimeProvider Clock { get; }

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
            Db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                DepartmentId = unit.Id,
                EffectiveFrom = Quarter.StartDate,
                EffectiveTo = null,
            });
            return employee;
        }

        public async Task RecordSnapshotAsync(Guid employeeId, DateOnly date, decimal value, string? changeReason = null) =>
            await new KpiBalanceSnapshotService(Db, Clock).RecordAsync(
                employeeId, Kpi.Id, date, value, "quarter balance test", changeReason);

        public async Task<DepartmentKpiPerformanceDto> ReadOverviewAsync(Guid departmentId)
        {
            var service = new DepartmentService(
                Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.Branch, "ORGANIZATION_READ")),
                Clock, Options.Create(new SystemParametersOptions()));
            var overview = await service.GetOverviewAsync(_branchManager.Id, departmentId, Quarter.Id);
            return Assert.Single(overview.Performance.Kpis);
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
