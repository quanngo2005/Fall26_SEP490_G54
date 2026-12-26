using G54.BLL.Services;
using G54.DAL.Entities;

namespace G54.UnitTests;

public sealed class PerformanceScoreFormulaTests
{
    private readonly PerformanceScoreFormula _formula = new();

    private static KpiScoreInput Kpi(
        KpiDirection direction,
        decimal target,
        decimal actual,
        decimal? max = null,
        KpiAggregationType aggregation = KpiAggregationType.Sum,
        decimal? denominator = null,
        string unit = "unit",
        bool allowIncentive = false,
        decimal baseMultiplier = 1m,
        decimal? rawActual = null,
        decimal? standardPoints = null) => new(
            Guid.NewGuid(),
            "KPI",
            unit,
            direction,
            aggregation,
            max,
            target,
            actual,
            denominator,
            null,
            rawActual,
            baseMultiplier,
            allowIncentive,
            standardPoints);

    // ----- KPI ------------------------------------------------------------------------------

    [Theory]
    [InlineData(100, 40, 40)]
    [InlineData(100, 100, 100)]
    [InlineData(100, 150, 150)]
    [InlineData(80, 100, 125)]
    [InlineData(100, 0, 0)]
    public void CalculateKpi_HigherBetter_IsActualOverTarget(decimal target, decimal actual, decimal expected)
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.HigherBetter, target, actual));

        Assert.Equal(expected, result.AchievementPercentRaw);
    }

    [Theory]
    [InlineData(5, 10, 50)]
    [InlineData(5, 5, 100)]
    [InlineData(10, 5, 100)] // beating the target earns the maximum, not more
    public void CalculateKpi_LowerBetter_IsTargetOverActualUntilTheTargetIsMet(decimal target, decimal actual, decimal expected)
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.LowerBetter, target, actual));

        Assert.Equal(expected, result.AchievementPercentRaw);
    }

    [Fact]
    public void CalculateKpi_LowerBetterWithZeroActual_Is100EvenWithAHigherMaximum()
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.LowerBetter, 5m, 0m, max: 120m));

        Assert.Equal(100m, result.AchievementPercentRaw); // LOWER_BETTER rule
        Assert.Equal(100m, result.AchievementPercentCapped);
    }

    [Fact]
    public void CalculateKpi_LowerBetterWithZeroActualAndNoMaximum_Is100()
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.LowerBetter, 5m, 0m));

        Assert.Equal(100m, result.AchievementPercentRaw);
    }

    [Theory]
    [InlineData(100, 100, 100)]
    [InlineData(100, 90, 90)]
    [InlineData(100, 110, 90)]
    [InlineData(100, 300, -100)] // P5X-05: raw keeps its sign
    public void CalculateKpi_OnTarget_FallsAwayFromTheTargetOnBothSides(decimal target, decimal actual, decimal expected)
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.OnTarget, target, actual));

        Assert.Equal(expected, result.AchievementPercentRaw);
        Assert.Equal(Math.Max(0m, expected), result.AchievementPercentCapped);
    }

    [Fact]
    public void CalculateKpi_NeverAppliesANegativeAchievement()
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.OnTarget, 10m, 1000m));

        Assert.Equal(-9800m, result.AchievementPercentRaw); // P5X-05
        Assert.Equal(0m, result.AchievementPercentCapped);
        Assert.Equal(0m, result.ComponentScore);
    }

    // ----- Cap ------------------------------------------------------------------------------

    [Fact]
    public void CalculateKpi_CapsTheScoreAtTheKpiMaximum_AndKeepsTheRawValue()
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.HigherBetter, 100m, 180m, max: 150m, allowIncentive: true));

        Assert.Equal(180m, result.AchievementPercentRaw);
        Assert.Equal(150m, result.AchievementPercentCapped);
        Assert.Equal(150m, result.ComponentScore); // cap 150 / baseline 100 x 100 standard points
        Assert.True(result.IsBaselineMet);
        Assert.True(result.IsIncentiveEligible);
    }

    [Fact]
    public void CalculateKpi_PointBasedWithBaseMultiplier_CapsAtCapPointsAndFlagsIncentive()
    {
        var result = _formula.CalculateKpi(Kpi(
            KpiDirection.HigherBetter,
            target: 30m,
            actual: 1050m,
            max: 110m,
            allowIncentive: true,
            baseMultiplier: 30m,
            rawActual: 35m));

        Assert.Equal(990m, result.CapPoints);
        Assert.Equal(110m, result.ComponentScore); // cap 990 / baseline 900 x 100
        Assert.True(result.IsBaselineMet);
        Assert.True(result.IsIncentiveEligible);
    }

    [Fact]
    public void CalculateKpi_PointBasedBelowBaseline_DoesNotFlagIncentive()
    {
        var result = _formula.CalculateKpi(Kpi(
            KpiDirection.HigherBetter,
            target: 30m,
            actual: 600m,
            max: 110m,
            allowIncentive: true,
            baseMultiplier: 30m,
            rawActual: 20m));

        Assert.Equal(66.67m, result.ComponentScore!.Value, 2); // 600 / 900 x 100
        Assert.False(result.IsBaselineMet);
        Assert.False(result.IsIncentiveEligible);
    }

    [Fact]
    public void CalculateKpi_NonIncentiveQualityKpi_CapsAtStandardPointsAndNeverFlagsIncentive()
    {
        var result = _formula.CalculateKpi(Kpi(
            KpiDirection.HigherBetter,
            target: 4.5m,
            actual: 4.6m,
            aggregation: KpiAggregationType.Avg,
            allowIncentive: false,
            standardPoints: 100m));

        Assert.Equal(100m, result.ComponentScore);
        Assert.True(result.IsBaselineMet);
        Assert.False(result.IsIncentiveEligible);
    }

    [Fact]
    public void CalculateKpi_WithoutAMaximum_CapsAt100UnlessTheKpiAllowsAnIncentive()
    {
        var incentive = _formula.CalculateKpi(Kpi(KpiDirection.HigherBetter, 100m, 180m, allowIncentive: true));
        var plain = _formula.CalculateKpi(Kpi(KpiDirection.HigherBetter, 100m, 180m));

        Assert.Equal(180m, incentive.AchievementPercentRaw);
        Assert.Equal(180m, incentive.AchievementPercentCapped);
        Assert.Equal(180m, plain.AchievementPercentRaw);
        Assert.Equal(100m, plain.AchievementPercentCapped); // P5X-01
    }

    [Fact]
    public void CalculateKpi_CappedNeverExceedsRaw()
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.HigherBetter, 100m, 40m, max: 150m));

        Assert.Equal(40m, result.AchievementPercentRaw);
        Assert.Equal(40m, result.AchievementPercentCapped);
        Assert.True(result.AchievementPercentCapped <= result.AchievementPercentRaw);
    }

    // ----- Ratio ----------------------------------------------------------------------------

    [Fact]
    public void CalculateKpi_RatioInPercent_ComparesTheScaledRatioWithTheTarget()
    {
        var result = _formula.CalculateKpi(Kpi(
            KpiDirection.HigherBetter, 90m, 45m, aggregation: KpiAggregationType.Ratio, denominator: 50m, unit: "%"));

        Assert.Equal(100m, result.AchievementPercentRaw);
    }

    [Fact]
    public void CalculateKpi_RatioWithoutAPercentUnit_ComparesThePlainRatio()
    {
        var result = _formula.CalculateKpi(Kpi(
            KpiDirection.HigherBetter, 0.5m, 1m, aggregation: KpiAggregationType.Ratio, denominator: 4m));

        Assert.Equal(50m, result.AchievementPercentRaw);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void CalculateKpi_RatioWithoutADenominator_HasNoScore(int? denominator)
    {
        var result = _formula.CalculateKpi(Kpi(
            KpiDirection.HigherBetter, 90m, 45m, aggregation: KpiAggregationType.Ratio, denominator: denominator));

        Assert.Null(result.AchievementPercentRaw);
        Assert.Null(result.AchievementPercentCapped);
        Assert.Null(result.ComponentScore);
    }

    [Fact]
    public void CalculateKpi_WithAZeroTarget_HasNoScore()
    {
        var result = _formula.CalculateKpi(Kpi(KpiDirection.HigherBetter, 0m, 10m));

        Assert.Null(result.ComponentScore);
    }

    // ----- Group ----------------------------------------------------------------------------

    /// <summary>A group whose parts all carry the same weight, so the weighted mean equals the plain mean.</summary>
    private static GroupScoreInput Group(params decimal?[] scores) => new(
        Guid.NewGuid(),
        "KD",
        70m,
        scores.Select(s => new GroupScorePart(100m / scores.Length, s)).ToList());

    private static GroupScoreInput Weighted(params (decimal Weight, decimal? Score)[] parts) => new(
        Guid.NewGuid(),
        "KD",
        70m,
        parts.Select(p => new GroupScorePart(p.Weight, p.Score)).ToList());

    [Fact]
    public void CalculateGroup_WithEqualWeights_IsTheMeanOfTheScoredParts()
    {
        Assert.Equal(60m, _formula.CalculateGroup(Group(40m, 80m)));
    }

    [Fact]
    public void CalculateGroup_WeightsEachPartByItsShareAmongItsSiblings()
    {
        // 90 x 60% + 110 x 40% = 98 (the plain mean would be 100).
        Assert.Equal(98m, _formula.CalculateGroup(Weighted((60m, 90m), (40m, 110m))));
    }

    [Fact]
    public void CalculateGroup_AMissingPartLeavesItsShareToTheOthers()
    {
        // 90 x 60 / 60 = 90, not 90 x 60% = 54.
        Assert.Equal(90m, _formula.CalculateGroup(Weighted((60m, 90m), (40m, null))));
        Assert.Equal(80m, _formula.CalculateGroup(Group(null, 80m)));
    }

    [Fact]
    public void CalculateGroup_WithNoScoredPart_HasNoScore()
    {
        Assert.Null(_formula.CalculateGroup(Group()));
        Assert.Null(_formula.CalculateGroup(Group(null, null)));
        Assert.Null(_formula.CalculateGroup(Weighted((60m, null), (40m, null))));
    }

    // ----- Total ----------------------------------------------------------------------------

    [Fact]
    public void CalculateTotal_SumsTheGroupScoresWeightedByTheProfile()
    {
        var groups = new List<GroupScoreEntry>
        {
            new(Guid.NewGuid(), 40m, 100m),
            new(Guid.NewGuid(), 30m, 50m),
            new(Guid.NewGuid(), 30m, 80m),
        };

        Assert.Equal(79m, _formula.CalculateTotal(groups));
    }

    [Fact]
    public void CalculateTotal_WaitsForEveryWeightedGroup()
    {
        var groups = new List<GroupScoreEntry>
        {
            new(Guid.NewGuid(), 40m, 100m),
            new(Guid.NewGuid(), 60m, null),
        };

        Assert.Null(_formula.CalculateTotal(groups)); // P5D-04
    }

    [Fact]
    public void CalculateTotal_WithNoScoredGroup_HasNoScore()
    {
        Assert.Null(_formula.CalculateTotal([]));
        Assert.Null(_formula.CalculateTotal([new GroupScoreEntry(Guid.NewGuid(), 100m, null)]));
    }
}
