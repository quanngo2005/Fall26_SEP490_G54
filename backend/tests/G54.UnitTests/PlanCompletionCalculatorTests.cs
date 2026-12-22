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
        KpiAggregationType aggregation = KpiAggregationType.Sum, decimal?[]? months = null, decimal?[]? quarters = null,
        decimal?[]? actualQuarters = null, decimal?[]? targetMonths = null) =>
        (new KpiDefinition
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            Unit = "x",
            KpiGroup = group ?? Business,
            Direction = direction,
            AggregationType = aggregation,
        }, new YearPlanHistoryDto(2026, target, actual, actualQuarters ?? [], quarters ?? [null, null, null, null])
        {
            ActualMonths = months ?? [],
            TargetMonths = targetMonths ?? [],
        });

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
        var result = PlanCompletionCalculator.Calculate(2026, null,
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
        var group = PlanCompletionCalculator.Calculate(2026, null, [Row("K", 100000m, 99999m)], 12).Groups[0];

        Assert.Equal(99.9m, group.Percent);
        Assert.Equal(99.9m, group.Lowest!.Percent);
    }

    [Fact]
    public void Trend_AddsUpStartedMonthsAndQuarterTargetsOfAdditiveKpisOnly()
    {
        decimal?[] months = [10m, null, 30m, null, null, null, null, null, null, null, null, null];
        var trend = PlanCompletionCalculator.Calculate(2026, null,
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
        var trend = PlanCompletionCalculator.Calculate(2026, null, [Row("SUM", 100m, 40m, months: [40m])], 1).Trend;

        Assert.Equal([40m], trend.Actual);
        Assert.Empty(trend.Plan);
    }

    [Fact]
    public void Calculate_ForAQuarter_MeasuresTheQuarterAgainstItsOwnTarget()
    {
        decimal?[] months = [50m, null, null, 6m, 9m, 3m, null, null, null, null, null, null];
        decimal?[] targetMonths = [null, null, null, 5m, 5m, 10m, null, null, null, null, null, null];
        var result = PlanCompletionCalculator.Calculate(2026, 2,
            [
                Row("SUM", 100m, 68m, months: months, quarters: [50m, 20m, 15m, 15m], actualQuarters: [50m, 18m, null, null], targetMonths: targetMonths),
                Row("AVG", 5m, 1m, aggregation: KpiAggregationType.Avg, actualQuarters: [1m, 5m, null, null]),
                Row("NOT-SPLIT", 100m, 68m, actualQuarters: [50m, 18m, null, null]),
            ], 5);

        Assert.Equal((2, 5), (result.Quarter, result.StartedMonths));
        // SUM 18 of 20 is near; AVG 5 of the year's 5 is met; a SUM KPI without quarter targets cannot be measured
        Assert.Equal((3, 1, 1, 0, 1), (result.KpiCount, result.Met, result.Near, result.Low, result.NoData));
        Assert.Equal(1, result.Trend.KpiCount);
        Assert.Equal([30m, 75m], result.Trend.Actual);
        Assert.Equal([25m, 50m, 100m], result.Trend.Plan);
    }

    [Fact]
    public void Calculate_ForAQuarterThatHasNotStarted_HasNoResult()
    {
        var result = PlanCompletionCalculator.Calculate(2026, 4, [Row("SUM", 100m, 40m, months: [40m], quarters: [25m, 25m, 25m, 25m], actualQuarters: [40m, null, null, null])], 2);

        Assert.Equal(1, result.NoData);
        Assert.Empty(result.Trend.Actual);
    }
}
