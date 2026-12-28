using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcHistoricalAttributionTests
{
    [Theory]
    [InlineData("P1", 30)]
    [InlineData("P2", 70)]
    [InlineData("CN-HN", 100)]
    [InlineData("CN-HL", 500)]
    public async Task TransferPreservesSumByRecordingDepartment(string unit, int expected)
    {
        using var data = new Scenario();
        data.Record(data.EmployeeTarget, new DateOnly(2026, 8, 14), 30m);
        var otherTarget = data.Target(data.Quarter, employee: data.HlEmployee, parent: data.HlTarget);
        data.Record(otherTarget, new DateOnly(2026, 8, 14), 500m);
        await data.Db.SaveChangesAsync();

        var before = await data.ActualsAsync(unit);
        data.Employee.DepartmentId = data.Destination.Id;
        await data.Db.SaveChangesAsync();
        if (unit is "CN-HN" or "CN-HL")
        {
            Assert.Equal(before, await data.ActualsAsync(unit));
        }

        // An employee move does not replace or re-parent their target. Both events can reach the same target.
        data.Record(data.EmployeeTarget, new DateOnly(2026, 8, 15), 70m);
        await data.Db.SaveChangesAsync();

        if (unit == "CN-HN")
        {
            Assert.Equal(((decimal?)30m, (decimal?)30m, (decimal?)30m), before);
        }
        else if (unit == "CN-HL")
        {
            Assert.Equal(((decimal?)500m, (decimal?)500m, (decimal?)500m), before);
        }

        Assert.Equal(((decimal?)expected, (decimal?)expected, (decimal?)expected), await data.ActualsAsync(unit));
    }

    [Fact]
    public async Task SumActualExcludesBusinessBeforeHireDate()
    {
        using var data = new Scenario();
        data.TransferOn(new DateOnly(2026, 10, 1));
        data.Employee.DepartmentId = data.SourceId;
        data.Employee.HireDate = new DateOnly(2026, 9, 1);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 8, 31), 30m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 9, 1), 70m);
        await data.Db.SaveChangesAsync();

        Assert.Equal(((decimal?)70m, (decimal?)70m, (decimal?)70m), await data.ActualsAsync("P1"));
    }

    [Fact]
    public async Task MonthBoundaryAndLateApprovalUseTheProgressDate()
    {
        using var data = new Scenario();
        data.TransferOn(new DateOnly(2026, 7, 1));
        var late = data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 28), 10m);
        var approval = new VerifiedWorkResult
        {
            Id = Guid.NewGuid(),
            Status = VerifiedResultStatus.Valid,
            VerifiedAt = new DateTimeOffset(2026, 7, 3, 8, 0, 0, TimeSpan.Zero),
        };
        data.Db.VerifiedWorkResults.Add(approval);
        data.Db.WorkResultItems.Add(new WorkResultItem
        {
            Id = Guid.NewGuid(),
            VerifiedWorkResultId = approval.Id,
            ActualProgressId = late.Id,
            EmployeeId = data.Employee.Id,
            Value = 10m,
            RawValue = 10m,
        });
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 30), 20m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 7, 1), 30m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 7, 5), 40m);
        await data.Db.SaveChangesAsync();

        Assert.Equal((30m, 30m, 30m), await data.ActualsAsync("P1"));
        Assert.Equal((70m, 70m, 70m), await data.ActualsAsync("P2"));
        Assert.Equal((100m, 100m, 100m), await data.ActualsAsync("CN-HN"));
    }

    [Theory]
    [InlineData(KpiAggregationType.Sum, 30, 30, 60)]
    [InlineData(KpiAggregationType.Avg, 6, 3, 4)]
    [InlineData(KpiAggregationType.Ratio, 6, 3, 4)]
    public async Task SeveralTransfersDoNotRepeatRowsInTheBranch(KpiAggregationType type, int source, int destination, int branch)
    {
        using var data = new Scenario(type: type);
        var july = new DateOnly(2026, 7, 1);
        var august = new DateOnly(2026, 8, 1);
        data.TransferOn(july, august);
        data.Record(data.EmployeeTarget, july.AddDays(-1), 10m, denominator: type == KpiAggregationType.Sum ? null : 2m);
        data.Record(data.EmployeeTarget, july, 30m, denominator: type == KpiAggregationType.Sum ? null : 10m);
        data.Record(data.EmployeeTarget, august, 20m, denominator: type == KpiAggregationType.Sum ? null : 3m);
        await data.Db.SaveChangesAsync();

        Assert.Equal(((decimal?)source, (decimal?)source, (decimal?)source), await data.ActualsAsync("P1"));
        Assert.Equal(((decimal?)destination, (decimal?)destination, (decimal?)destination), await data.ActualsAsync("P2"));
        Assert.Equal(((decimal?)branch, (decimal?)branch, (decimal?)branch), await data.ActualsAsync("CN-HN"));
    }

    [Fact]
    public async Task MissingHistoryIsExcludedAndReported()
    {
        using var data = new Scenario();
        await VerifyMissingHistoryAsync(data);
    }

    [Fact]
    public async Task EmployeePeriodTotalsIncludeHistoricalLeaversAndExcludeTheirLaterRows()
    {
        using var data = new Scenario();
        data.TransferOn(new DateOnly(2026, 7, 1));
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 30), 30m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 7, 1), 70m);

        var (oldKpi, newKpi) = await EmployeePeriodKpisAsync(data);
        Assert.Equal(30m, oldKpi.Actual);
        Assert.Equal(70m, newKpi.Actual);
        Assert.Equal(30m, oldKpi.Series.Single(p => p.Label == "T6").Actual);
        Assert.Equal(70m, newKpi.Series.Single(p => p.Label == "T7").Actual);
    }

    // One month target of its own must not hide the KPIs whose targets are kept by quarter.
    [Fact]
    public async Task AMonthWithSomeTargetsStillShowsTheKpisOfItsQuarter()
    {
        using var data = new Scenario();
        var quarter = data.Period("2026-Q3", PeriodType.Quarter, new DateOnly(2026, 7, 1), new DateOnly(2026, 9, 30));
        var july = data.Period("2026-07", PeriodType.Month, new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31));
        july.ParentPeriodId = quarter.Id;
        var source = await data.Db.Departments.FindAsync(data.SourceId);
        data.Target(quarter, unit: source, value: 920m);
        var monthly = data.Target(july, unit: source, value: 7m);
        var other = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = data.Kpi.KpiGroupId, Code = "NPL", Name = "NPL", Unit = "%", AggregationType = KpiAggregationType.Ratio };
        data.Db.KpiDefinitions.Add(other);
        monthly.KpiDefinitionId = other.Id;
        data.Record(data.EmployeeTarget, new DateOnly(2026, 7, 10), 30m);
        await data.Db.SaveChangesAsync();

        var kpis = await data.OverviewAsync(july.Id);

        Assert.Equal([("NPL", 7m, null), ("SALES_SUM", 310m, (decimal?)30m)], kpis.Select(k => (k.Code, k.TargetValue, k.ActualValue)));
    }

    // P3D-08 on the department, evaluation and employee-period screens: a rating KPI reads the ratings, by the department of
    // the day. Its ledger rows count only before the first rating, as in the closed year 2025.
    [Theory]
    [InlineData("KPI_CSAT", 4.0, 1.0, 3.4)]
    [InlineData(ServiceRatingKpi.OneStarRateCode, 0.0, 100.0, 20.0)]
    public async Task RatingKpisReadTheRatingsAndTheLedgerOnlyBeforeTheFirstOne(string code, double source, double destination, double branch)
    {
        using var data = new Scenario(type: KpiAggregationType.Avg);
        data.Kpi.Code = code;
        data.Kpi.DataSource = KpiDataSource.ServiceRating;
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 30), code == ServiceRatingKpi.OneStarRateCode ? 0m : 8m, denominator: 2m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 7, 31), 99m);
        data.Rate(data.Employee, new DateOnly(2026, 7, 10), 5, 3);
        data.Rate(data.Employee, new DateOnly(2026, 8, 20), 1);
        data.Employee.DepartmentId = data.Destination.Id;
        await data.Db.SaveChangesAsync();

        var (p1, p2, hn) = ((decimal)source, (decimal)destination, (decimal)branch);
        Assert.Equal((p1, p1, p1), await data.ActualsAsync("P1"));
        Assert.Equal((p2, p2, p2), await data.ActualsAsync("P2"));
        Assert.Equal((hn, hn, hn), await data.ActualsAsync("CN-HN"));

        var (oldKpi, newKpi) = await EmployeePeriodKpisAsync(data);
        Assert.Equal((p1, p2), (oldKpi.Actual, newKpi.Actual));
    }

    private static async Task<(EmployeePeriodKpiDto Old, EmployeePeriodKpiDto New)> EmployeePeriodKpisAsync(Scenario data)
    {
        for (var i = 1; i <= 12; i++)
        {
            var start = new DateOnly(2026, i, 1);
            data.Period($"2026-{i:00}", PeriodType.Month, start, start.AddMonths(1).AddDays(-1));
            if ((i - 1) % 3 == 0)
            {
                data.Period($"2026-Q{(i + 2) / 3}", PeriodType.Quarter, start, start.AddMonths(3).AddDays(-1));
            }
        }

        await data.Db.SaveChangesAsync();
        using var uow = new UnitOfWork(data.Db);
        var service = new EmployeePeriodService(uow, new AllocationPermissions(admin: true), new NoOpTargetChangeLogService(), new RecordingNotifier(), new WeekdayWorkingDayCalendar(), Microsoft.Extensions.Options.Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var oldUnit = await service.GetAsync(data.SourceId, 2026, "YEAR", data.SourceManager.Id, CancellationToken.None);
        var newUnit = await service.GetAsync(data.Destination.Id, 2026, "YEAR", data.SourceManager.Id, CancellationToken.None);

        var oldKpi = Assert.Single(oldUnit.Kpis);
        var newKpi = Assert.Single(newUnit.Kpis);
        return (oldKpi, newKpi);
    }

    // TC-D01: D (P1) leaves on 30/09/2026 after selling 33 bn in three parts; E replaces D in P2 from 01/10 with no Actual.
    // The sales stay in P1 and in the branch once, the boundary day 30/09 counts, and D's target is not handed to E.
    [Fact]
    public async Task D01_TheSalesOfALeaverStayInTheOldDepartment()
    {
        using var data = new Scenario();
        data.StayIn(data.SourceId, new DateOnly(2026, 1, 1));
        data.EmployeeTarget.TargetValue = 40_000_000_000m;
        foreach (var day in new[] { new DateOnly(2026, 3, 15), new DateOnly(2026, 6, 15), new DateOnly(2026, 9, 30) })
        {
            data.Record(data.EmployeeTarget, day, 11_000_000_000m);
        }

        await data.Db.SaveChangesAsync();
        var p2Before = await data.ActualsAsync("P2");

        data.Leave(new DateOnly(2026, 10, 1));
        var replacement = data.Hire("RM-E", data.Destination, new DateOnly(2026, 10, 1));
        await data.Db.SaveChangesAsync();

        var sales = (decimal?)33_000_000_000m;
        Assert.Equal((sales, sales, sales), await data.ActualsAsync("P1"));
        Assert.Equal((sales, sales, sales), await data.ActualsAsync("CN-HN"));
        Assert.Equal(p2Before, await data.ActualsAsync("P2"));
        Assert.Equal((0, 0, 0), await data.UnattributedCountsAsync("CN-HN"));
        Assert.False(await data.Db.TargetAssignments.AnyAsync(t => t.EmployeeId == replacement.Id));
        Assert.Equal(40_000_000_000m, (await data.Db.TargetAssignments.SingleAsync(t => t.Id == data.EmployeeTarget.Id)).TargetValue);
    }

    internal static async Task VerifyMissingHistoryAsync(Scenario data)
    {
        data.TransferOn(new DateOnly(2026, 7, 1), gapStarts: new DateOnly(2026, 6, 30));
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 29), 30m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 30), 999m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 7, 1), 70m);
        await data.Db.SaveChangesAsync();

        Assert.Equal((100m, 100m, 100m), await data.ActualsAsync("CN-HN"));
        Assert.Equal((30m, 30m, 30m), await data.ActualsAsync("P1"));
        Assert.Equal((70m, 70m, 70m), await data.ActualsAsync("P2"));
        Assert.Equal((1, 1, 1), await data.UnattributedCountsAsync("CN-HN"));
        Assert.Equal((0, 0, 0), await data.UnattributedCountsAsync("CN-HL"));
    }

    internal static async Task VerifyRelationalTransferAsync(Scenario data)
    {
        data.TransferOn(new DateOnly(2026, 7, 1));
        data.Record(data.EmployeeTarget, new DateOnly(2026, 6, 30), 30m);
        data.Record(data.EmployeeTarget, new DateOnly(2026, 7, 1), 70m);
        await data.Db.SaveChangesAsync();

        Assert.Equal(100m, await data.Db.ActualProgresses.SumAsync(a => a.Value));
        Assert.Equal((30m, 30m, 30m), await data.ActualsAsync("P1"));
        Assert.Equal((70m, 70m, 70m), await data.ActualsAsync("P2"));
        Assert.Equal((100m, 100m, 100m), await data.ActualsAsync("CN-HN"));
    }

    [Fact]
    public async Task EmployeeTargetFallbackExcludesPeriodBeforeHireDate()
    {
        using var data = new Scenario();
        data.Employee.HireDate = new DateOnly(2026, 9, 1);
        var august = data.Period("2026-08", PeriodType.Month, new DateOnly(2026, 8, 1), new DateOnly(2026, 8, 31));
        data.Target(august, employee: data.Employee);
        await data.Db.SaveChangesAsync();

        var dashboard = await data.Evaluation(PermissionScopes.Dept)
            .GetDepartmentEvaluationDashboardAsync(august.Id, null, data.SourceManager.Id);

        Assert.Empty(dashboard.Performance.KpiGroups.SelectMany(group => group.Kpis));
    }

    internal sealed class Scenario : IDisposable
    {
        private static readonly DateTimeOffset Now = new(2026, 9, 30, 9, 0, 0, TimeSpan.Zero);
        private readonly KpiDefinition _kpi;
        private readonly Department _hn;
        private readonly Department _hl;
        private readonly Department _source;
        private readonly Account _branchManager;
        private readonly Account _hlManager;
        private readonly Account _destinationManager;

        private readonly EmployeeDepartmentHistory _initialHistory;

        public Scenario(AppDbContext? db = null, KpiAggregationType type = KpiAggregationType.Sum)
        {
            Db = db ?? new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            _hn = Unit("CN-HN", DepartmentLevelType.Branch);
            _hl = Unit("CN-HL", DepartmentLevelType.Branch);
            _source = Unit("P1", DepartmentLevelType.Department, _hn.Id);
            Destination = Unit("P2", DepartmentLevelType.Department, _hn.Id);
            var hlDepartment = Unit("HL-P1", DepartmentLevelType.Department, _hl.Id);
            var position = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "RM", Status = RecordStatus.Active };
            Db.JobPositions.Add(position);
            _branchManager = AccountFor(AddEmployee("BM-HN", _hn, position));
            _hlManager = AccountFor(AddEmployee("BM-HL", _hl, position));
            SourceManager = AccountFor(AddEmployee("DM-P1", _source, position));
            _destinationManager = AccountFor(AddEmployee("DM-P2", Destination, position));
            Employee = AddEmployee("RM-HN", _source, position);
            HlEmployee = AddEmployee("RM-HL", hlDepartment, position);
            _initialHistory = History(Employee, _source, new DateOnly(2026, 4, 1));
            History(HlEmployee, hlDepartment, new DateOnly(2026, 4, 1));

            Quarter = Period("2026", PeriodType.Year, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
            var group = new KpiGroup { Id = Guid.NewGuid(), Code = "BUSINESS", Name = "Business" };
            _kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "SALES_SUM",
                Name = "Sales",
                Unit = "VND",
                Direction = KpiDirection.HigherBetter,
                AggregationType = type,
            };
            Db.KpiGroups.Add(group);
            Db.KpiDefinitions.Add(_kpi);
            var branchTarget = Target(Quarter, unit: _hn);
            var hlBranchTarget = Target(Quarter, unit: _hl);
            var sourceTarget = Target(Quarter, unit: _source, parent: branchTarget, value: 100m);
            Target(Quarter, unit: Destination, parent: branchTarget, value: 100m);
            HlTarget = Target(Quarter, unit: hlDepartment, parent: hlBranchTarget);
            EmployeeTarget = Target(Quarter, employee: Employee, parent: sourceTarget, value: 100m);
            if (db is null)
            {
                TransferOn(new DateOnly(2026, 8, 15));
                Employee.DepartmentId = _source.Id;
                DowngradeTestData.Seed(Db);
            }
        }

        public AppDbContext Db { get; }
        public Department Destination { get; }
        public Guid SourceId => _source.Id;
        public Employee Employee { get; }
        public Employee HlEmployee { get; }
        public EvaluationPeriod Quarter { get; }
        public Account SourceManager { get; }
        public TargetAssignment EmployeeTarget { get; }
        public TargetAssignment HlTarget { get; }
        public KpiDefinition Kpi => _kpi;

        public void TransferOn(DateOnly date, DateOnly? returnOn = null, DateOnly? gapStarts = null)
        {
            Db.EmployeeDepartmentHistories.RemoveRange(Db.EmployeeDepartmentHistories.Local
                .Where(h => h.EmployeeId == Employee.Id && h != _initialHistory).ToList());
            _initialHistory.EffectiveTo = gapStarts ?? date;
            History(Employee, Destination, date).EffectiveTo = returnOn;
            if (returnOn is { } returnDate)
            {
                History(Employee, _source, returnDate);
            }

            Employee.DepartmentId = returnOn is null ? Destination.Id : _source.Id;
        }

        /// <summary>The employee has been in <paramref name="departmentId"/> since <paramref name="from"/>, with no move.</summary>
        public void StayIn(Guid departmentId, DateOnly from)
        {
            Db.EmployeeDepartmentHistories.RemoveRange(Db.EmployeeDepartmentHistories.Local
                .Where(h => h.EmployeeId == Employee.Id && h != _initialHistory).ToList());
            _initialHistory.DepartmentId = departmentId;
            _initialHistory.EffectiveFrom = from;
            _initialHistory.EffectiveTo = null;
            Employee.DepartmentId = departmentId;
        }

        /// <summary>The employee leaves: the open history row ends on <paramref name="firstDayOut"/> (not counted).</summary>
        public void Leave(DateOnly firstDayOut)
        {
            Db.EmployeeDepartmentHistories.Local.Single(h => h.EmployeeId == Employee.Id && h.EffectiveTo == null).EffectiveTo = firstDayOut;
            Employee.Status = EmployeeStatus.Terminated;
        }

        public Employee Hire(string code, Department unit, DateOnly from)
        {
            var employee = AddEmployee(code, unit, Db.JobPositions.Local.First());
            employee.HireDate = from;
            History(employee, unit, from);
            return employee;
        }

        private EmployeeDepartmentHistory History(Employee employee, Department department, DateOnly date)
        {
            var row = new EmployeeDepartmentHistory
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                DepartmentId = department.Id,
                EffectiveFrom = date,
            };
            Db.EmployeeDepartmentHistories.Add(row);
            return row;
        }

        public EvaluationService Evaluation(string scope) => new(
            Db, NullLogger<EvaluationService>.Instance, new FakePermissionService(null, new UserPermissionDto("evaluation", "read", scope, "EVALUATION_READ")),
            new PerformanceScoreCalculator(Db, new PerformanceScoreFormula()), new RecordingNotifier(), new FixedTime());

        public async Task<IReadOnlyList<G54.BLL.Dtos.Department.DepartmentKpiPerformanceDto>> OverviewAsync(Guid periodId) =>
            (await new DepartmentService(
                Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.Branch, "ORGANIZATION_READ")),
                new FixedTime(), Options.Create(new SystemParametersOptions())).GetOverviewAsync(_branchManager.Id, SourceId, periodId)).Performance.Kpis;

        public async Task<(decimal? Overview, decimal? BranchDashboard, decimal? DepartmentDashboard)> ActualsAsync(string unit)
        {
            var (overview, branch, department) = await ReadKpisAsync(unit);
            return (overview.ActualValue, branch.ActualValue, department.ActualValue);
        }

        public async Task<(int Overview, int BranchDashboard, int DepartmentDashboard)> UnattributedCountsAsync(string unit)
        {
            var (overview, branch, department) = await ReadKpisAsync(unit);
            return (overview.UnattributedActualCount, branch.UnattributedActualCount, department.UnattributedActualCount);
        }

        private async Task<(G54.BLL.Dtos.Department.DepartmentKpiPerformanceDto Overview,
            G54.BLL.Dtos.Evaluation.DepartmentEvaluationGroupKpiDto Branch,
            G54.BLL.Dtos.Evaluation.DepartmentEvaluationGroupKpiDto Department)> ReadKpisAsync(string unit)
        {
            var (department, bm, dm) = unit switch
            {
                "P1" => (_source, _branchManager, SourceManager),
                "P2" => (Destination, _branchManager, _destinationManager),
                "CN-HN" => (_hn, _branchManager, _branchManager),
                "CN-HL" => (_hl, _hlManager, _hlManager),
                _ => throw new ArgumentOutOfRangeException(nameof(unit)),
            };
            var overviewService = new DepartmentService(
                Db, new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.Branch, "ORGANIZATION_READ")),
                new FixedTime(), Options.Create(new SystemParametersOptions()));
            var overview = await overviewService.GetOverviewAsync(bm.Id, department.Id, Quarter.Id);
            var overviewRow = Assert.Single(overview.Performance.Kpis);
            Assert.Equal(overviewRow.UnattributedActualCount,
                Assert.Single(overview.Performance.KpiGroups.SelectMany(g => g.Kpis)).UnattributedActualCount);
            var bmDashboard = await Evaluation(PermissionScopes.Branch)
                .GetBranchEvaluationDashboardAsync(Quarter.Id, null, department.Id, bm.Id);
            var dmDashboard = await Evaluation(PermissionScopes.Dept)
                .GetDepartmentEvaluationDashboardAsync(Quarter.Id, null, dm.Id);

            return (overviewRow,
                Assert.Single(bmDashboard.Performance.KpiGroups.SelectMany(g => g.Kpis)),
                Assert.Single(dmDashboard.Performance.KpiGroups.SelectMany(g => g.Kpis)));
        }

        public EvaluationPeriod Period(string code, PeriodType type, DateOnly start, DateOnly end)
        {
            var period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = code,
                PeriodType = type,
                StartDate = start,
                EndDate = end,
                Status = PeriodStatus.Open,
            };
            Db.EvaluationPeriods.Add(period);
            return period;
        }

        public TargetAssignment Target(EvaluationPeriod period, Department? unit = null, Employee? employee = null,
            TargetAssignment? parent = null, decimal value = 200m)
        {
            var target = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = _kpi.Id,
                EvaluationPeriodId = period.Id,
                DepartmentId = unit?.Id,
                EmployeeId = employee?.Id,
                ParentAssignmentId = parent?.Id,
                SplitDimension = parent is null ? null : TargetSplitDimension.Org,
                Status = TargetAssignmentStatus.Active,
                TargetValue = value,
                Version = 1,
                EffectiveFrom = period.StartDate,
                CreatedAt = Now,
                AssignedAt = Now,
                ApprovedAt = Now,
            };
            Db.TargetAssignments.Add(target);
            return target;
        }

        public ActualProgress Record(TargetAssignment target, DateOnly date, decimal value, decimal? denominator = null) =>
            Db.ActualProgresses.Add(new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = target.Id,
                ProgressDate = date,
                Value = value,
                Denominator = denominator,
                UpdatedAt = Now,
                Status = ActualProgressStatus.Valid,
            }).Entity;

        public void Rate(Employee employee, DateOnly date, params short[] scores) => Db.ServiceRatings.AddRange(TestRatings.Of(employee.Id, date, scores));

        public void Dispose() => Db.Dispose();

        private Department Unit(string code, DepartmentLevelType level, Guid? parent = null)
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

        private Employee AddEmployee(string code, Department unit, JobPosition position)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = code,
                FullName = code,
                Email = $"{code}@test.example",
                DepartmentId = unit.Id,
                JobPositionId = position.Id,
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
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 30, 9, 0, 0, TimeSpan.Zero);
    }
}
