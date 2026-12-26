using G54.BLL.Common;
using G54.BLL.Services;
using G54.DAL.Entities;

namespace G54.UnitTests;

// KPI-CALC Phase 4D: the plan readers give the same Actual as the shared calculator for the same rows.
public sealed class KpiCalcPhase4ReaderParityTests
{
    [Theory]
    [InlineData(KpiAggregationType.Avg, "%", 83.3333)]
    [InlineData(KpiAggregationType.Ratio, "%", 80)]
    [InlineData(KpiAggregationType.Ratio, "lần", 0.8)]
    public void PlanActual_MatchesSharedCalculator(KpiAggregationType type, string unit, double expected)
    {
        var kpi = new KpiDefinition { Code = "K", Name = "K", Unit = unit, AggregationType = type };
        KpiActualRow[] rows = type == KpiAggregationType.Avg
            ? [new(900m, 10m), new(100m, 2m)]
            : [new(30m, 40m), new(18m, 20m)];
        var shared = KpiActualCalculator.Aggregate(type, unit, rows).Actual!.Value;

        var plan = rows.Select(r => new PlanActual(r.Value, 1, r.Denominator ?? 1m, r.Denominator ?? 0m)).Aggregate((a, b) => a + b);

        Assert.Equal(Math.Round(shared, 4), plan.Actual(kpi));
        Assert.Equal((decimal)expected, plan.Actual(kpi));
    }

    [Fact]
    public void PlanActual_RowsWithoutCount_AreOneObservationForAvg_AndNoDataForRatio()
    {
        var plan = new PlanActual(9m, 2, 2m, 0m);
        Assert.Equal(4.5m, plan.Actual(new KpiDefinition { Code = "A", Name = "A", Unit = "điểm", AggregationType = KpiAggregationType.Avg }));
        Assert.Null(plan.Actual(new KpiDefinition { Code = "R", Name = "R", Unit = "%", AggregationType = KpiAggregationType.Ratio }));
    }
}
