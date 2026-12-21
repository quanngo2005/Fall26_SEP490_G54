using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;

namespace G54.UnitTests;

/// <summary>Completion of a year plan (contract "Plan completion").</summary>
public sealed class PlanCompletionCalculatorTests
{
    private static readonly KpiGroup Business = new() { Id = Guid.NewGuid(), Code = "A", Name = "Kinh doanh" };
    private static readonly KpiGroup Quality = new() { Id = Guid.NewGuid(), Code = "B", Name = "Chất lượng" };

    private static (KpiDefinition, YearPlanHistoryDto) Row(
        string code, decimal? target, decimal? actual, KpiGroup? group = null, KpiDirection direction = KpiDirection.HigherBetter,
        KpiAggregationType aggregation = KpiAggregationType.Sum, decimal?[]? months = null, decimal?[]? quarters = null) =>
        (new KpiDefinition
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            Unit = "x",
            KpiGroup = group ?? Business,
            Direction = direction,
            AggregationType = aggregation,
        }, new YearPlanHistoryDto(2026, target, actual, [], quarters ?? [null, null, null, null]) { ActualMonths = months ?? [] });

    [Theory]
    [InlineData(KpiDirection.HigherBetter, 200, 100, 50)]
    [InlineData(KpiDirection.HigherBetter, 100, 250, 100)]
    [InlineData(KpiDirection.LowerBetter, 2, 1, 100)]
    [InlineData(KpiDirection.LowerBetter, 2, 4, 50)]
    [InlineData(KpiDirection.LowerBetter, 0, 0, 100)]
    [InlineData(KpiDirection.LowerBetter, 0, 3, 0)]
    [InlineData(KpiDirection.OnTarget, 100, 120, 80)]
    [InlineData(KpiDirection.OnTarget, 100, 300, 0)]
    public void Percent_FollowsTheDirectionAndStaysWithin0And100(KpiDirection direction, int target, int actual, int expected) =>
        Assert.Equal(expected, PlanCompletionCalculator.Percent(direction, target, actual));

    [Fact]
    public void Percent_WithoutResultOrPositiveTarget_IsNull()
    {
        Assert.Null(PlanCompletionCalculator.Percent(KpiDirection.HigherBetter, 100m, null));
        Assert.Null(PlanCompletionCalculator.Percent(KpiDirection.HigherBetter, null, 5m));
        Assert.Null(PlanCompletionCalculator.Percent(KpiDirection.HigherBetter, 0m, 5m));
    }

    [Fact]
    public void Calculate_CountsEveryKpiOnceAndNamesTheLowestOfEachGroup()
    {
        var result = PlanCompletionCalculator.Calculate(2026,
            [Row("MET", 100m, 300m), Row("NEAR", 100m, 90m), Row("LOW", 100m, 50m), Row("NONE", 100m, null), Row("QUALITY", 5m, 5m, Quality)], 12);

        Assert.Equal((5, 2, 1, 1, 1), (result.KpiCount, result.Met, result.Near, result.Low, result.NoData));
        Assert.Equal(["Kinh doanh", "Chất lượng"], result.Groups.Select(g => g.Name));
        Assert.Equal(80m, result.Groups[0].Percent);
        Assert.Equal(4, result.Groups[0].KpiCount);
        Assert.Equal(new PlanCompletionKpiDto("LOW", "LOW", 50m), result.Groups[0].Lowest);
        Assert.Null(result.Groups[1].Lowest);
    }

    [Fact]
    public void Calculate_JustBelowTarget_IsNotShownAs100()
    {
        var group = PlanCompletionCalculator.Calculate(2026, [Row("K", 100000m, 99999m)], 12).Groups[0];

        Assert.Equal(99.9m, group.Percent);
        Assert.Equal(99.9m, group.Lowest!.Percent);
    }

    [Fact]
    public void Trend_AddsUpStartedMonthsAndQuarterTargetsOfAdditiveKpisOnly()
    {
        decimal?[] months = [10m, null, 30m, null, null, null, null, null, null, null, null, null];
        var trend = PlanCompletionCalculator.Calculate(2026,
            [
                Row("SUM", 100m, 40m, months: months, quarters: [20m, 30m, 25m, 25m]),
                Row("AVG", 5m, 4m, aggregation: KpiAggregationType.Avg, months: months),
            ], 3).Trend;

        Assert.Equal(1, trend.KpiCount);
        Assert.Equal([10m, 10m, 40m], trend.Actual);
        Assert.Equal([20m, 50m, 75m, 100m], trend.Plan);
    }

    [Fact]
    public void Trend_WithoutQuarterTargets_HasNoPlanLine()
    {
        var trend = PlanCompletionCalculator.Calculate(2026, [Row("SUM", 100m, 40m, months: [40m])], 1).Trend;

        Assert.Equal([40m], trend.Actual);
        Assert.Empty(trend.Plan);
    }
}
