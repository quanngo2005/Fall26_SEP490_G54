// KPI-CALC spec §1, §3 and §11.1 / C-02, T03, P0-01/P0-02 (Phase 2).
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcPendingBalanceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MyTargetsUsesClosingSnapshot(bool quarterly)
    {
        await using var fixture = await Fixture.CreateAsync();
        var service = new MyTargetsService(new UnitOfWork(fixture.Db), new FakePermissionService(null),
            new TargetChangeLogService(fixture.Db, fixture.Clock), fixture.Clock, new WeekdayWorkingDayCalendar(), fixture.Options, new RecordingNotifier());

        var report = await service.GetProgressAsync(fixture.Account.Id, 2027, quarterly ? "Q1" : fixture.February.Code);

        Assert.Equal(quarterly ? 858.9m : 849m, Assert.Single(report.Kpis).Progress.Achieved);
    }

    [Fact]
    public async Task SalesDashboardUsesClosingSnapshot()
    {
        await using var fixture = await Fixture.CreateAsync();
        var service = new MyDashboardService(fixture.Db, new WeekdayWorkingDayCalendar(),
            new PerformanceScoreFormula(), fixture.Clock, fixture.Options);
        // KPI-CALC CP-D05: Sales selects a month; quarter coverage belongs to MyTargets and scoring.
        var period = fixture.February;
        var dashboard = await service.GetSalesAsync(fixture.Account.Id, period.Id);
        var scope = Assert.Single(dashboard.Scopes, row => row.StartDate == period.StartDate && row.EndDate == period.EndDate);

        Assert.Equal(849m, Assert.Single(scope.Kpis).Actual);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PerformanceScoringUsesClosingSnapshot(bool quarterly)
    {
        await using var fixture = await Fixture.CreateAsync();
        var calculator = new PerformanceScoreCalculator(fixture.Db, new PerformanceScoreFormula(), time: fixture.Clock);
        var subject = new PerformanceScoreSubject(fixture.Rm.Id, fixture.Rm.DepartmentId, fixture.Profile,
            new Dictionary<Guid, QualitativeScoreInputDto>());

        var scores = await calculator.CalculateAsync([subject], quarterly ? fixture.Quarter : fixture.February);

        Assert.Equal(quarterly ? 858.9m : 849m, Assert.Single(Assert.Single(scores[fixture.Rm.Id].Groups).Kpis).ActualValue);
    }

    [Fact]
    public async Task B03_B04_TodayIsExcludedAndZeroIsAnOfficialActual()
    {
        await using var fixture = await Fixture.CreateAsync();
        var february = fixture.February;
        var clock = new ClosingClock(new DateTimeOffset(2027, 2, 27, 18, 0, 0, TimeSpan.Zero));
        var dashboard = new MyDashboardService(fixture.Db, new WeekdayWorkingDayCalendar(),
            new PerformanceScoreFormula(), clock, fixture.Options);
        var missing = await dashboard.GetSalesAsync(fixture.Account.Id, february.Id);
        Assert.Null(Assert.Single(missing.Scopes[0].Kpis).Actual);

        var targets = new MyTargetsService(new UnitOfWork(fixture.Db), new FakePermissionService(null),
            new TargetChangeLogService(fixture.Db, clock), clock, new WeekdayWorkingDayCalendar(), fixture.Options, new RecordingNotifier());
        var missingTarget = Assert.Single((await targets.GetProgressAsync(fixture.Account.Id, 2027, february.Code)).Kpis).Progress;
        // Phase 6: a missing balance is no longer shown as 0.
        Assert.Null(missingTarget.Achieved);
        Assert.Equal("NO_DATA", missingTarget.BalanceStatus);

        await new KpiBalanceSnapshotService(fixture.Db, clock)
            .RecordAsync(fixture.Rm.Id, fixture.KpiId, february.EndDate.AddDays(-1), 0m, "previous day");
        var observed = await dashboard.GetSalesAsync(fixture.Account.Id, february.Id);
        Assert.Equal(0m, Assert.Single(observed.Scopes[0].Kpis).Actual);
        MyTargetsProgressQuarterDto observedTarget = Assert.Single(
            (await targets.GetProgressAsync(fixture.Account.Id, 2027, february.Code)).Kpis).Progress;
        Assert.Equal(0m, observedTarget.Achieved);
        Assert.Equal("COMPLETE", observedTarget.BalanceStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task B11_B12_ScoringReadsOneClosingValueWithOrWithoutTargetVersions(bool hasTargets)
    {
        await using var fixture = await Fixture.CreateAsync();
        var original = fixture.Db.TargetAssignments.Local.Single(t => t.EvaluationPeriodId == fixture.Quarter.Id);
        if (hasTargets)
        {
            var changeDate = fixture.February.StartDate;
            original.Status = TargetAssignmentStatus.Superseded;
            original.EffectiveTo = changeDate.AddDays(-1);
            fixture.Db.Add(new TargetAssignment
            {
                Id = Guid.NewGuid(),
                EmployeeId = fixture.Rm.Id,
                KpiDefinitionId = original.KpiDefinitionId,
                EvaluationPeriodId = fixture.Quarter.Id,
                Version = 2,
                TargetValue = 950m,
                Status = TargetAssignmentStatus.Active,
                SplitDimension = TargetSplitDimension.Org,
                EffectiveFrom = changeDate
            });
        }
        else
        {
            fixture.Db.TargetAssignments.RemoveRange(fixture.Db.TargetAssignments);
        }
        await fixture.Db.SaveChangesAsync();

        var calculator = new PerformanceScoreCalculator(fixture.Db, new PerformanceScoreFormula(), time: fixture.Clock);
        var subject = new PerformanceScoreSubject(fixture.Rm.Id, fixture.Rm.DepartmentId, fixture.Profile,
            new Dictionary<Guid, QualitativeScoreInputDto>());
        var scores = await calculator.CalculateAsync([subject], fixture.Quarter);
        var result = Assert.Single(Assert.Single(scores[fixture.Rm.Id].Groups).Kpis);
        Assert.Equal(858.9m, result.ActualValue);
        Assert.Equal(hasTargets ? 950m : null, result.TargetValue);
    }

    [Fact]
    public async Task B02_B09_B16_CorrectionIsSharedByTheThreeMonthlyConsumers()
    {
        await using var fixture = await Fixture.CreateAsync();
        var date = fixture.February.EndDate;
        var writer = new KpiBalanceSnapshotService(fixture.Db, AfterClose(date));
        await writer.RecordAsync(fixture.Rm.Id, fixture.KpiId, date, 858.9123m, "corrected import", "Account reconciliation");
        var targets = new MyTargetsService(new UnitOfWork(fixture.Db), new FakePermissionService(null),
            new TargetChangeLogService(fixture.Db, fixture.Clock), fixture.Clock, new WeekdayWorkingDayCalendar(), fixture.Options, new RecordingNotifier());
        var sales = new MyDashboardService(fixture.Db, new WeekdayWorkingDayCalendar(),
            new PerformanceScoreFormula(), fixture.Clock, fixture.Options);
        var calculator = new PerformanceScoreCalculator(fixture.Db, new PerformanceScoreFormula(), time: fixture.Clock);
        var subject = new PerformanceScoreSubject(fixture.Rm.Id, fixture.Rm.DepartmentId, fixture.Profile,
            new Dictionary<Guid, QualitativeScoreInputDto>());
        var progress = await targets.GetProgressAsync(fixture.Account.Id, 2027, fixture.February.Code);
        var dashboard = await sales.GetSalesAsync(fixture.Account.Id, fixture.February.Id);
        var scores = await calculator.CalculateAsync([subject], fixture.February);

        Assert.Equal(858.9123m, Assert.Single(progress.Kpis).Progress.Achieved);
        Assert.Equal(858.9123m, Assert.Single(dashboard.Scopes[0].Kpis).Actual);
        Assert.Equal(858.9123m, Assert.Single(Assert.Single(scores[fixture.Rm.Id].Groups).Kpis).ActualValue);
    }

    [Fact]
    public async Task B08_B13_UnitAddsOnlyExpectedEmployeesAtTheSameCutoff()
    {
        await using var fixture = await Fixture.CreateAsync();
        var employees = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var date = fixture.Quarter.EndDate;
        var writer = new KpiBalanceSnapshotService(fixture.Db, fixture.Clock);
        await writer.RecordAsync(employees[0], fixture.KpiId, date, 30m, "unit closing");
        await writer.RecordAsync(employees[1], fixture.KpiId, date, 35m, "unit closing");
        await writer.RecordAsync(employees[2], fixture.KpiId, date.AddDays(-1), 20m, "older reading");
        await writer.RecordAsync(employees[3], fixture.KpiId, date, 90m, "another unit");
        Guid? DepartmentAt(Guid employee, DateOnly at) =>
            employee == employees[3] || at != date ? null : fixture.Rm.DepartmentId;

        var unit = await KpiBalanceSnapshotReader.UnitBalanceAsync(fixture.Db, employees, [fixture.Rm.DepartmentId],
            fixture.KpiId, date, DepartmentAt);
        Assert.Equal(65m, unit.Value);
        Assert.Equal("PARTIAL", unit.Status);
        var reference = await KpiBalanceSnapshotReader.EmployeeBalanceAsync(fixture.Db.KpiBalanceSnapshots,
            employees[2], fixture.KpiId, date);
        Assert.Null(reference.Value);
        Assert.Equal(20m, reference.ReferenceValue);
        Assert.Equal(date.AddDays(-1), reference.ReferenceDate);

        var missing = await KpiBalanceSnapshotReader.UnitBalanceAsync(fixture.Db, [employees[2]], [fixture.Rm.DepartmentId],
            fixture.KpiId, date, DepartmentAt);
        Assert.Null(missing.Value);
        Assert.Equal("NO_DATA", missing.Status);
        var complete = await KpiBalanceSnapshotReader.UnitBalanceAsync(fixture.Db, employees[..2], [fixture.Rm.DepartmentId],
            fixture.KpiId, date, DepartmentAt);
        Assert.Equal(65m, complete.Value);
        Assert.Equal("COMPLETE", complete.Status);
    }

    private sealed record Fixture(
        AppDbContext Db, Employee Rm, Account Account, EvaluationProfile Profile,
        EvaluationPeriod Quarter, EvaluationPeriod February, Guid KpiId) : IAsyncDisposable
    {
        public TimeProvider Clock { get; } = new ClosingClock();
        public IOptions<SystemParametersOptions> Options { get; } =
            Microsoft.Extensions.Options.Options.Create(new SystemParametersOptions());

        public static async Task<Fixture> CreateAsync()
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            var department = new Department { Id = Guid.NewGuid(), Code = "CN-HN", Name = "CN-HN", LevelType = DepartmentLevelType.Branch };
            var position = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionCodes.Sales, Title = "Sales Officer" };
            var rm = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = "RM",
                FullName = "RM",
                Email = "rm@example.test",
                DepartmentId = department.Id,
                JobPositionId = position.Id,
                Status = EmployeeStatus.Active,
            };
            var account = new Account { Id = Guid.NewGuid(), EmployeeId = rm.Id, Username = "rm", PasswordHash = "fixture" };
            var group = new KpiGroup { Id = Guid.NewGuid(), Code = "BUSINESS", Name = "Business", Status = KpiStatus.Active };
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "KPI_LOAN_OUTSTANDING",
                Name = "Loan outstanding",
                Unit = "tỷ VND",
                AggregationType = KpiAggregationType.Balance,
                Direction = KpiDirection.HigherBetter,
                ConversionBasis = KpiValueSource.Amount,
                Status = KpiStatus.Active,
            };
            var profile = new EvaluationProfile
            {
                Id = Guid.NewGuid(),
                JobPositionId = position.Id,
                Code = "B",
                Name = "B",
                Version = 1,
                EffectiveFrom = new DateOnly(2027, 1, 1),
                Status = EvaluationProfileStatus.Active,
                ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
            };
            var root = new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = profile.Id, Name = "Business", WeightPercent = 100m };
            var leaf = new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = profile.Id,
                ParentItemId = root.Id,
                KpiDefinitionId = kpi.Id,
                WeightPercent = 100m,
            };
            var year = Period("2027", PeriodType.Year, 1, 12, null);
            var quarter = Period("2027-Q1", PeriodType.Quarter, 1, 3, year.Id);
            var january = Period("2027-01", PeriodType.Month, 1, 1, quarter.Id);
            var february = Period("2027-02", PeriodType.Month, 2, 2, quarter.Id);
            var march = Period("2027-03", PeriodType.Month, 3, 3, quarter.Id);
            db.AddRange(department, position, rm, account, group, kpi, profile, root, leaf, year, quarter, january, february, march);
            foreach (var period in new[] { year, quarter, january, february, march })
            {
                db.TargetAssignments.Add(new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = rm.Id,
                    KpiDefinitionId = kpi.Id,
                    EvaluationPeriodId = period.Id,
                    Version = 1,
                    TargetValue = 900m,
                    Status = TargetAssignmentStatus.Active,
                    SplitDimension = TargetSplitDimension.Org,
                    EffectiveFrom = period.StartDate,
                });
            }

            await db.SaveChangesAsync();
            foreach (var (month, balance) in new[] { (january, 846m), (february, 849m), (march, 858.9m) })
            {
                var writer = new KpiBalanceSnapshotService(db, AfterClose(month.EndDate));
                await writer.RecordAsync(rm.Id, kpi.Id, month.EndDate, balance, "closing fixture");
            }

            return new Fixture(db, rm, account, profile, quarter, february, kpi.Id);
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();

        private static EvaluationPeriod Period(string code, PeriodType type, int startMonth, int endMonth, Guid? parent) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            PeriodType = type,
            ParentPeriodId = parent,
            StartDate = new DateOnly(2027, startMonth, 1),
            EndDate = new DateOnly(2027, endMonth, DateTime.DaysInMonth(2027, endMonth)),
            Status = PeriodStatus.Open,
        };
    }

    // N21: closing balances are written the day after the month ends, inside its open window.
    private static ClosingClock AfterClose(DateOnly endDate) =>
        new(new DateTimeOffset(endDate.AddDays(1).ToDateTime(new TimeOnly(1, 0)), TimeSpan.Zero));

    private sealed class ClosingClock(DateTimeOffset? now = null) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now ?? new(2027, 4, 1, 8, 0, 0, TimeSpan.Zero);
    }
}
