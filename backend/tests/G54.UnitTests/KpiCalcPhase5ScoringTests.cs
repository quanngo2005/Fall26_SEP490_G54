using G54.BLL.Common;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>
/// KPI-CALC Phase 5B acceptance: TC-X01..X08, TC-D04, TC-R02..R04, N02, N03 and the calculation part of TC-D02. The
/// expected numbers are worked out by hand in the acceptance matrix, not read back from the calculator.
/// </summary>
public sealed class KpiCalcPhase5ScoringTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 18, 2, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly OctStart = new(2026, 10, 1);
    private static readonly DateOnly OctEnd = new(2026, 10, 31);

    // ----- X01, R03: cap and standard points --------------------------------------------------------

    [Fact]
    public async Task X01_ACapPerKpiThenTheWeights_LetsOneKpiMakeUpForAnotherAndKeepsItsOwnStatus()
    {
        using var w = new World();
        var group = w.Group("Sales", 100m);
        var first = w.Kpi(group, "A", 60m, max: 110m);
        var second = w.Kpi(group, "B", 40m, max: 110m);
        w.Target(first, 100m);
        w.Actual(first, 150m);
        w.Target(second, 100m);
        w.Actual(second, 80m);

        var result = await w.ScoreAsync();

        Assert.Equal(98m, result.Groups.Single().Score); // 110 x 60% + 80 x 40%
        Assert.Equal(150m, Kpi(result, "A").AchievementPercentRaw);
        Assert.Equal(110m, Kpi(result, "A").AchievementPercentCapped);
        Assert.True(Kpi(result, "A").IsBaselineMet);
        Assert.False(Kpi(result, "B").IsBaselineMet);
    }

    [Theory]
    [InlineData(85, null, 93.5)]
    [InlineData(100, null, 110)]
    [InlineData(85, 90, 99)]
    [InlineData(100, 90, 99)]
    public async Task R03_TheKpiStandardWinsOverTheSystemParameter(int configured, int? own, decimal expected)
    {
        using var w = new World(new SystemParametersOptions { EvalStandardKpiPoints = configured });
        var kpi = w.Kpi(w.Group("Sales", 100m), "A", 100m, max: 110m);
        kpi.StandardPoints = own;
        w.Target(kpi, 100m);
        w.Actual(kpi, 150m);

        Assert.Equal(expected, (await w.ScoreAsync()).TotalScore);
    }

    [Fact]
    public async Task AKpiWithoutAMaximum_IsCappedAt100UnlessItPaysAnIncentive()
    {
        using var w = new World();
        var group = w.Group("Sales", 100m);
        var plain = w.Kpi(group, "PLAIN", 50m);
        var incentive = w.Kpi(group, "INCENTIVE", 50m);
        incentive.AllowIncentive = true;
        foreach (var kpi in new[] { plain, incentive })
        {
            w.Target(kpi, 100m);
            w.Actual(kpi, 180m);
        }

        var result = await w.ScoreAsync();

        Assert.Equal(180m, Kpi(result, "PLAIN").AchievementPercentRaw);
        Assert.Equal(100m, Kpi(result, "PLAIN").ComponentScore);
        Assert.Equal(180m, Kpi(result, "INCENTIVE").ComponentScore);
    }

    // ----- X02: target 0 and missing target ---------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public async Task X02_ATargetOfZeroIsNotApplicable_AndItsWeightStaysInTheGroup(int sold)
    {
        using var w = new World();
        var group = w.Group("Sales", 100m);
        var a = w.Kpi(group, "A", 50m);
        var b = w.Kpi(group, "B", 30m);
        var zero = w.Kpi(group, "ZERO", 20m);
        zero.BaselineValue = 10m; // a baseline never stands in for a target that was set to 0
        w.Target(a, 100m);
        w.Actual(a, 90m);
        w.Target(b, 100m);
        w.Actual(b, 100m);
        w.Target(zero, 0m);
        w.Actual(zero, sold);

        var result = await w.ScoreAsync();

        Assert.Equal(93.75m, result.Groups.Single().Score); // (90 x 50 + 100 x 30) / 80
        Assert.Equal(93.75m, result.TotalScore);
        Assert.Equal(62.5m, Kpi(result, "A").AppliedSharePercent);
        Assert.Equal(37.5m, Kpi(result, "B").AppliedSharePercent);
        Assert.Equal(0m, Kpi(result, "ZERO").AppliedSharePercent);
        Assert.Equal([50m, 30m, 20m], result.Groups.Single().Kpis.Select(k => k.ItemWeightPercent));
        Assert.Equal([50m, 30m, 20m], result.Groups.Single().Kpis.Select(k => k.SharePercent));
        Assert.Equal(KpiScoreStatus.NotApplicable, Kpi(result, "ZERO").Status);
        Assert.Equal(sold, Kpi(result, "ZERO").ActualValue);
        Assert.Null(Kpi(result, "ZERO").ComponentScore);
    }

    [Fact]
    public async Task X02_AMissingTargetIsNeitherNotApplicableNorZero()
    {
        using var w = new World();
        var group = w.Group("Sales", 100m);
        var a = w.Kpi(group, "A", 50m);
        var none = w.Kpi(group, "NONE", 50m);
        w.Target(a, 100m);
        w.Actual(a, 90m);
        w.Actual(none, 40m);

        var result = await w.ScoreAsync();

        Assert.Equal(KpiScoreStatus.MissingTarget, Kpi(result, "NONE").Status);
        Assert.Equal(40m, Kpi(result, "NONE").ActualValue);
        Assert.Null(result.Groups.Single().Score);
        Assert.Null(result.TotalScore);
        var blocker = Assert.Single(result.Blockers);
        Assert.Equal(("MISSING_TARGET", "NONE"), (blocker.Code, blocker.KpiCode));
    }

    // ----- X03, X04: source status ------------------------------------------------------------------

    [Fact]
    public async Task X03_AnEmptySourceIsZeroOnlyWhenTheBranchShowsItWasLoaded()
    {
        using var w = new World();
        var kpi = w.Kpi(w.Group("Sales", 100m), "A", 100m);
        w.Target(kpi, 100m);

        var missing = await w.ScoreAsync();
        Assert.Equal(KpiScoreStatus.MissingSource, Kpi(missing, "A").Status);
        Assert.Null(Kpi(missing, "A").ActualValue);
        Assert.Null(missing.TotalScore);
        Assert.Equal("MISSING_SOURCE", Assert.Single(missing.Blockers).Code);

        w.Actual(kpi, 70m, owner: w.OtherBranchStaff); // another branch proves nothing about this one
        Assert.Equal(KpiScoreStatus.MissingSource, Kpi(await w.ScoreAsync(), "A").Status);

        w.Actual(kpi, 70m, owner: w.Colleague);
        var empty = await w.ScoreAsync();
        Assert.Equal(KpiScoreStatus.Scored, Kpi(empty, "A").Status);
        Assert.Equal(0m, Kpi(empty, "A").ActualValue);
        Assert.Equal(0m, Kpi(empty, "A").ComponentScore);
        Assert.Equal(0m, empty.TotalScore);
        Assert.Empty(empty.Blockers);
    }

    [Fact]
    public async Task X03_APartlyLoadedRatioShowsAProvisionalScoreButHoldsTheTotal()
    {
        using var w = new World();
        var kpi = w.Kpi(w.Group("Quality", 100m), "R", 100m, KpiAggregationType.Ratio, unit: "%");
        w.Target(kpi, 90m);
        w.Actual(kpi, 45m, denominator: 100m);
        w.Actual(kpi, 0m, day: 20); // the denominator of this row was never loaded

        var result = await w.ScoreAsync();

        Assert.Equal(KpiScoreStatus.Partial, Kpi(result, "R").Status);
        Assert.Equal(50m, Kpi(result, "R").ComponentScore);
        Assert.Null(result.TotalScore);
        Assert.Equal("PARTIAL", Assert.Single(result.Blockers).Code);
    }

    [Theory]
    [InlineData(95, 100, 95)]
    [InlineData(2, 2, 100)]
    [InlineData(0, 1, 0)]
    public async Task X04_SmallSamplesCountAsTheyAre(int met, int answers, decimal expected)
    {
        using var w = new World();
        var kpi = w.Kpi(w.Group("Quality", 100m), "CSAT", 100m, KpiAggregationType.Avg, unit: "%");
        w.Target(kpi, 100m);
        w.Actual(kpi, met * 100m, denominator: answers);

        var csat = Kpi(await w.ScoreAsync(), "CSAT");

        Assert.Equal(expected, csat.ActualValue);
        Assert.Equal(expected, csat.ComponentScore);
    }

    [Fact]
    public async Task X04_NoSampleIsNotApplicableOnlyWhenTheSourceWasLoaded()
    {
        using var w = new World();
        var group = w.Group("Quality", 100m);
        var csat = w.Kpi(group, "CSAT", 50m, KpiAggregationType.Avg, unit: "%");
        var other = w.Kpi(group, "OTHER", 50m);
        w.Target(csat, 100m);
        w.Target(other, 100m);
        w.Actual(other, 80m);

        Assert.Equal(KpiScoreStatus.MissingSource, Kpi(await w.ScoreAsync(), "CSAT").Status);

        w.Actual(csat, 100m, denominator: 1m, owner: w.Colleague);
        var result = await w.ScoreAsync();
        Assert.Equal(KpiScoreStatus.NoSample, Kpi(result, "CSAT").Status);
        Assert.Null(Kpi(result, "CSAT").ActualValue);
        Assert.Equal(80m, result.TotalScore);
    }

    // ----- X05: negative actual ---------------------------------------------------------------------

    [Fact]
    public async Task X05_ANegativeNetActualKeepsItsRawPercentAndScoresZero()
    {
        using var w = new World();
        var kpi = w.Kpi(w.Group("Sales", 100m), "CASA", 100m);
        w.Target(kpi, 1_000m);
        w.Actual(kpi, -200m);

        var casa = Kpi(await w.ScoreAsync(), "CASA");

        Assert.Equal(-200m, casa.ActualValue);
        Assert.Equal(-20m, casa.AchievementPercentRaw);
        Assert.Equal(0m, casa.AchievementPercentCapped);
        Assert.Equal(0m, casa.ComponentScore);
    }

    // ----- X06, N03: product multipliers ------------------------------------------------------------

    [Fact]
    public async Task X06_ThePlanUsesTheBaseMultiplierAndEachResultItsRecordedOne()
    {
        using var w = new World();
        var card = w.Kpi(w.Group("Sales", 100m), "CARD", 100m, max: 110m);
        card.AllowIncentive = true;
        w.Multiplier(card, 30m, new DateOnly(2026, 1, 1));
        w.Multiplier(card, 45m, new DateOnly(2026, 1, 1));
        w.Target(card, 10m);
        w.Actual(card, 6m, multiplier: 30m);
        w.Actual(card, 4m, multiplier: 45m, day: 12);

        var before = Kpi(await w.ScoreAsync(), "CARD");
        w.Multiplier(card, 5m, new DateOnly(2026, 11, 1)); // configured after the period
        var after = Kpi(await w.ScoreAsync(), "CARD");

        Assert.Equal(10m, before.ActualValue);
        Assert.Equal(360m, before.WeightedActualValue);
        Assert.Equal(300m, before.BaselinePoints);
        Assert.Equal(120m, before.AchievementPercentRaw);
        Assert.Equal(110m, before.AchievementPercentCapped);
        Assert.Equal(110m, before.ComponentScore);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task N03_AMultiplierLoweredMidPeriodDoesNotShrinkThePlan()
    {
        using var w = new World();
        var card = w.Kpi(w.Group("Sales", 100m), "CARD", 100m, max: 110m);
        card.AllowIncentive = true;
        w.Multiplier(card, 30m, new DateOnly(2026, 1, 1), new DateOnly(2026, 10, 14));
        w.Multiplier(card, 20m, new DateOnly(2026, 10, 15));
        w.Target(card, 10m);
        w.Actual(card, 5m, multiplier: 30m);
        w.Actual(card, 5m, multiplier: 20m, day: 20);

        var result = Kpi(await w.ScoreAsync(), "CARD");

        Assert.Equal(300m, result.BaselinePoints);
        Assert.Equal(83.3333m, result.AchievementPercentRaw); // 250 / 300
    }

    [Theory]
    [InlineData(KpiAggregationType.Avg, KpiDirection.HigherBetter, 60, 66.6667)]
    [InlineData(KpiAggregationType.Ratio, KpiDirection.HigherBetter, 60, 66.6667)]
    [InlineData(KpiAggregationType.Avg, KpiDirection.LowerBetter, 90, 100)]
    public async Task ATargetChangedMidPeriodKeepsTheThresholdOfAKpiThatIsNotCumulative(
        KpiAggregationType aggregation, KpiDirection direction, int reading, decimal expected)
    {
        using var w = new World();
        var kpi = w.Kpi(w.Group("Quality", 100m), "RATE", 100m, aggregation, unit: "%");
        kpi.Direction = direction;
        w.Target(kpi, 90m, to: new DateOnly(2026, 10, 15));
        w.Target(kpi, 90m, from: new DateOnly(2026, 10, 16), version: 2);
        var value = aggregation == KpiAggregationType.Avg ? reading * 10m : reading / 10m;
        w.Actual(kpi, value, denominator: 10m);
        w.Actual(kpi, value, denominator: 10m, day: 20);

        var result = await w.ScoreAsync();
        var segments = result.Groups.Single().Kpis;

        Assert.Equal(2, segments.Count);
        Assert.All(segments, s => Assert.Equal(90m, s.TargetValue));
        Assert.All(segments, s => Assert.Equal(expected, s.ComponentScore));
        Assert.Equal(100m, segments.Sum(s => s.ItemWeightPercent)); // the weight still follows the days
        Assert.Equal(expected, result.TotalScore);
    }

    [Fact]
    public async Task X06_AKpiFirstMappedDuringThePeriodUsesItsEarliestMultiplier()
    {
        using var w = new World();
        var card = w.Kpi(w.Group("Sales", 100m), "CARD", 100m, max: 110m);
        card.AllowIncentive = true;
        w.Multiplier(card, 30m, new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 14));
        w.Multiplier(card, 20m, new DateOnly(2026, 10, 15));
        w.Target(card, 10m);
        w.Actual(card, 10m, multiplier: 30m);

        Assert.Equal(300m, Kpi(await w.ScoreAsync(), "CARD").BaselinePoints);
    }

    // ----- X07: quarter -----------------------------------------------------------------------------

    [Fact]
    public async Task X07_AQuarterIsScoredFromItsOwnActualAndTarget()
    {
        using var w = new World(start: new DateOnly(2026, 1, 1), end: new DateOnly(2026, 3, 31), type: PeriodType.Quarter);
        var kpi = w.Kpi(w.Group("Sales", 100m), "TD", 100m, max: 110m);
        w.Target(kpi, 10m);
        w.Actual(kpi, 4m, date: new DateOnly(2026, 1, 20));
        w.Actual(kpi, 2m, date: new DateOnly(2026, 2, 20));
        w.Actual(kpi, 4m, date: new DateOnly(2026, 3, 20));

        var result = await w.ScoreAsync();

        Assert.Equal(10m, Kpi(result, "TD").ActualValue);
        Assert.Equal(100m, result.TotalScore); // not 85.56 or 82 from the monthly scores
    }

    // ----- X08: one approved profile for the whole period -------------------------------------------

    [Theory]
    [InlineData(80, 10, 10, 96)]
    [InlineData(70, 20, 10, 93)]
    public async Task X08_TheGroupsAreWeightedByTheProfileOfThePeriod(int sales, int service, int compliance, decimal expected)
    {
        using var w = new World();
        w.ScoredGroup("Sales", sales, 100m);
        w.ScoredGroup("Service", service, 70m);
        w.ScoredGroup("Compliance", compliance, 90m);

        Assert.Equal(expected, (await w.ScoreAsync()).TotalScore);
    }

    [Theory]
    [InlineData("2026-10-15", null, true)] // starts after the period did
    [InlineData("2026-01-01", "2026-10-30", true)] // ends before the period does
    [InlineData("2026-01-01", null, false)] // never approved
    public async Task X08_AProfileThatIsNotApprovedForTheWholePeriodIsRefused(string from, string? to, bool approved)
    {
        using var w = new World();
        w.ScoredGroup("Sales", 100m, 90m);
        w.Profile.EffectiveFrom = DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture);
        w.Profile.EffectiveTo = to is null ? null : DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture);
        w.Profile.ApprovedAt = approved ? Now : null;

        var error = await Assert.ThrowsAsync<ValidationException>(() => w.ScoreAsync());

        Assert.Contains("Kỳ thử", error.Message, StringComparison.Ordinal);
        Assert.Contains("Nhân viên thử", error.Message, StringComparison.Ordinal);
    }

    // ----- D04, R04: total --------------------------------------------------------------------------

    [Fact]
    public async Task D04_AGroupThatIsEntirelyNotApplicableHoldsTheTotalAndKeepsTheOtherGroups()
    {
        using var w = new World();
        w.ScoredGroup("Sales", 70m, 90m);
        w.ScoredGroup("Service", 20m, 80m);
        var compliance = w.Kpi(w.Group("Compliance", 10m), "RISK", 100m);
        w.Target(compliance, 0m);
        w.Actual(compliance, 0m);

        var result = await w.ScoreAsync();

        Assert.Equal([90m, 80m, null], result.Groups.Select(g => g.Score));
        Assert.Null(result.TotalScore);
        Assert.Null(result.WeightedScore);
        Assert.Null(result.QuantitativeScore); // 87.7778 would move Compliance's weight to the other groups
        var blocker = Assert.Single(result.Blockers);
        Assert.Equal((ScoreBlockerDto.GroupNotApplicable, "Compliance", null), (blocker.Code, blocker.GroupName, blocker.KpiCode));
    }

    [Fact]
    public async Task D04_AGroupWaitingForTheReviewerIsNotZero()
    {
        using var w = new World();
        w.ScoredGroup("Sales", 90m, 90m);
        w.Group("Attitude", 10m);

        var result = await w.ScoreAsync();

        Assert.Null(result.Groups.Single(g => g.Name == "Attitude").Score);
        Assert.Null(result.TotalScore);
        Assert.Equal(90m, result.QuantitativeScore);
        Assert.Equal(ScoreBlockerDto.GroupNotScored, Assert.Single(result.Blockers).Code);
    }

    [Fact]
    public async Task R04_ThePenaltyComesOffTheWeightedGroups()
    {
        using var w = new World();
        w.ScoredGroup("Sales", 70m, 90m);
        w.ScoredGroup("Service", 20m, 80m);
        w.ScoredGroup("Compliance", 10m, 85m);
        w.Db.RiskEvents.Add(new RiskEvent
        {
            Id = Guid.NewGuid(),
            EmployeeId = w.Staff.Id,
            RecordedBy = w.Colleague.Id,
            Code = "R1",
            EventType = "QA",
            Description = "risk",
            OccurredAt = new DateTimeOffset(2026, 10, 14, 2, 0, 0, TimeSpan.Zero),
            PenaltyPoints = 5m,
            Severity = RiskEventSeverity.Medium,
            Status = RiskEventStatus.Confirmed,
            UpdatedAt = Now,
        });

        var result = await w.ScoreAsync();

        Assert.Equal([90m, 80m, 85m], result.Groups.Select(g => g.Score));
        Assert.Equal(87.5m, result.WeightedScore);
        Assert.Equal(82.5m, result.TotalScore);
    }

    [Theory]
    [InlineData(84.9960)]
    [InlineData(85.0040)]
    public async Task D02_TheTotalKeepsFourDecimals(decimal score)
    {
        using var w = new World();
        w.ScoredGroup("Sales", 100m, score);

        Assert.Equal(score, (await w.ScoreAsync()).TotalScore);
    }

    // ----- R02, N02: lower is better ----------------------------------------------------------------

    [Theory]
    [InlineData("vụ", 2, 4, 50)]
    [InlineData("vụ", 2, 1, 100)]
    [InlineData("vụ", 0, 0, 100)]
    [InlineData("vụ", 0, 1, 0)]
    [InlineData("%", 2, 4, 50)]
    [InlineData("%", 2, 2, 100)]
    public async Task R02_N02_LowerIsBetter(string unit, int target, int actual, decimal expected)
    {
        using var w = new World();
        var kpi = w.Kpi(w.Group("Compliance", 100m), "ERR", 100m, max: 110m, unit: unit);
        kpi.Direction = KpiDirection.LowerBetter;
        w.Target(kpi, target);
        w.Actual(kpi, actual);

        var result = Kpi(await w.ScoreAsync(), "ERR");

        Assert.Equal(expected, result.AchievementPercentRaw);
        Assert.Equal(expected, result.ComponentScore);
    }

    [Fact]
    public async Task R02_AMissingSourceIsNotAPerfectLowerIsBetterResult()
    {
        using var w = new World();
        var kpi = w.Kpi(w.Group("Compliance", 100m), "ERR", 100m);
        kpi.Direction = KpiDirection.LowerBetter;
        w.Target(kpi, 0m);

        var result = await w.ScoreAsync();

        Assert.Equal(KpiScoreStatus.MissingSource, Kpi(result, "ERR").Status);
        Assert.Null(result.TotalScore);
    }

    private static ScoredKpi Kpi(PerformanceScoreResult result, string code) =>
        result.Groups.SelectMany(g => g.Kpis).Single(k => k.Code == code);

    /// <summary>Two branches, one RM to score, and a profile the test fills group by group.</summary>
    private sealed class World : IDisposable
    {
        private readonly KpiGroup _catalog = new() { Id = Guid.NewGuid(), Code = "KD", Name = "KD", Status = KpiStatus.Active, UpdatedAt = Now };
        private readonly PerformanceScoreCalculator _calculator;
        private readonly WorkType _workType = new() { Id = Guid.NewGuid(), Code = "WT", Name = "WT" };
        private int _order;

        public World(SystemParametersOptions? options = null, DateOnly? start = null, DateOnly? end = null, PeriodType type = PeriodType.Month)
        {
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            _calculator = new PerformanceScoreCalculator(Db, new PerformanceScoreFormula(), Options.Create(options ?? new SystemParametersOptions()));
            var position = new JobPosition { Id = Guid.NewGuid(), Code = "RM", Title = "Nhân viên thử", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Profile = new EvaluationProfile
            {
                Id = Guid.NewGuid(),
                JobPositionId = position.Id,
                JobPosition = position,
                Code = "EP",
                Name = "EP",
                Version = 1,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                Status = EvaluationProfileStatus.Active,
                ApprovedAt = Now,
                UpdatedAt = Now,
            };
            Period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = "P",
                Name = "Kỳ thử",
                PeriodType = type,
                StartDate = start ?? OctStart,
                EndDate = end ?? OctEnd,
                Status = PeriodStatus.Open,
                UpdatedAt = Now,
            };
            var branch = Department("B1", DepartmentLevelType.Branch, null);
            var otherBranch = Department("B2", DepartmentLevelType.Branch, null);
            Staff = Employee("RM1", Department("D1", DepartmentLevelType.Department, branch.Id), position);
            Colleague = Employee("RM2", Department("D2", DepartmentLevelType.Department, branch.Id), position);
            OtherBranchStaff = Employee("RM3", Department("D3", DepartmentLevelType.Department, otherBranch.Id), position);
            Db.AddRange(_catalog, position, Profile, Period, _workType);
        }

        public AppDbContext Db { get; }
        public EvaluationProfile Profile { get; }
        public EvaluationPeriod Period { get; }
        public Employee Staff { get; }
        public Employee Colleague { get; }
        public Employee OtherBranchStaff { get; }

        public EvaluationProfileItem Group(string name, decimal weight) => Item(null, name, null, weight);

        public KpiDefinition Kpi(
            EvaluationProfileItem group, string code, decimal weight, KpiAggregationType aggregation = KpiAggregationType.Sum, decimal? max = null, string unit = "đơn vị")
        {
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = _catalog.Id,
                KpiGroup = _catalog,
                Code = code,
                Name = code,
                Unit = unit,
                AggregationType = aggregation,
                Direction = KpiDirection.HigherBetter,
                MaxAchievementPercent = max,
                Status = KpiStatus.Active,
                UpdatedAt = Now,
            };
            Db.Add(kpi);
            Item(group, null, kpi, weight);
            return kpi;
        }

        /// <summary>A group whose single KPI reaches exactly <paramref name="score"/>.</summary>
        public void ScoredGroup(string name, decimal weight, decimal score)
        {
            var kpi = Kpi(Group(name, weight), $"K-{name}", 100m);
            Target(kpi, 100m);
            Actual(kpi, score);
        }

        public void Target(KpiDefinition kpi, decimal value, DateOnly? from = null, DateOnly? to = null, int version = 1)
        {
            var target = NewTarget(kpi, Staff, value, TargetAssignmentStatus.Active);
            target.EffectiveFrom = from ?? Period.StartDate;
            target.EffectiveTo = to;
            target.Version = version;
            Db.Add(target);
        }

        public void Actual(
            KpiDefinition kpi, decimal value, decimal? denominator = null, int day = 10, Employee? owner = null, decimal? multiplier = null, DateOnly? date = null)
        {
            // Verified results hang off a superseded carrier, so they never act as a second target.
            var carrier = NewTarget(kpi, owner ?? Staff, 0m, TargetAssignmentStatus.Superseded);
            var progress = new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = carrier.Id,
                ProgressDate = date ?? new DateOnly(2026, 10, day),
                Value = value,
                Denominator = denominator,
                Status = ActualProgressStatus.Valid,
                UpdatedAt = Now,
            };
            Db.AddRange(carrier, progress);
            if (multiplier is { } m)
            {
                var verified = new VerifiedWorkResult { Id = Guid.NewGuid(), Status = VerifiedResultStatus.Valid, VerifiedAt = Now };
                Db.AddRange(verified, new WorkResultItem
                {
                    Id = Guid.NewGuid(),
                    VerifiedWorkResultId = verified.Id,
                    ActualProgressId = progress.Id,
                    EmployeeId = (owner ?? Staff).Id,
                    RawValue = value,
                    MultiplierApplied = m,
                    Value = value * m,
                });
            }
        }

        public void Multiplier(KpiDefinition kpi, decimal multiplier, DateOnly from, DateOnly? to = null) => Db.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = _workType.Id,
            KpiDefinitionId = kpi.Id,
            Multiplier = multiplier,
            EffectiveFrom = from,
            EffectiveTo = to,
        });

        public async Task<PerformanceScoreResult> ScoreAsync()
        {
            await Db.SaveChangesAsync();
            var results = await _calculator.CalculateAsync(
                [new PerformanceScoreSubject(Staff.Id, Staff.DepartmentId, Profile, new Dictionary<Guid, QualitativeScoreInputDto>())], Period);
            return results[Staff.Id];
        }

        public void Dispose() => Db.Dispose();

        private TargetAssignment NewTarget(KpiDefinition kpi, Employee owner, decimal value, TargetAssignmentStatus status) => new()
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = owner.Id,
            EvaluationPeriodId = Period.Id,
            Version = 1,
            TargetValue = value,
            EffectiveFrom = Period.StartDate,
            Status = status,
            CreatedAt = Now,
            UpdatedAt = Now,
        };

        private EvaluationProfileItem Item(EvaluationProfileItem? parent, string? name, KpiDefinition? kpi, decimal weight)
        {
            var item = new EvaluationProfileItem
            {
                Id = Guid.NewGuid(),
                EvaluationProfileId = Profile.Id,
                ParentItemId = parent?.Id,
                Name = name,
                KpiDefinitionId = kpi?.Id,
                KpiDefinition = kpi,
                WeightPercent = weight,
                DisplayOrder = ++_order,
                UpdatedAt = Now,
            };
            Db.Add(item);
            return item;
        }

        private Department Department(string code, DepartmentLevelType level, Guid? parent)
        {
            var department = new Department { Id = Guid.NewGuid(), Code = code, Name = code, LevelType = level, ParentDepartmentId = parent, Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Db.Add(department);
            return department;
        }

        private Employee Employee(string code, Department department, JobPosition position)
        {
            var employee = new Employee { Id = Guid.NewGuid(), EmployeeCode = code, FullName = code, Email = $"{code}@bpms.test", DepartmentId = department.Id, JobPositionId = position.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Db.Add(employee);
            return employee;
        }
    }
}
