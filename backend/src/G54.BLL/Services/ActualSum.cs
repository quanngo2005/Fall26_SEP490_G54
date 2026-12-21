using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>Progress entries of a KPI added up over a period.</summary>
internal readonly record struct ActualSum(decimal Total, int Count, decimal Denominator)
{
    public static ActualSum operator +(ActualSum a, ActualSum b) =>
        new(a.Total + b.Total, a.Count + b.Count, a.Denominator + b.Denominator);

    /// <summary>
    /// The total of a SUM KPI, numerators over denominators of a RATIO KPI (percentage points for a % KPI, as its
    /// target), else the average; null without entries.
    /// </summary>
    public decimal? ValueFor(KpiDefinition kpi) => kpi.AggregationType switch
    {
        _ when Count == 0 => null,
        KpiAggregationType.Sum => Total,
        KpiAggregationType.Ratio when Denominator > 0m =>
            Math.Round(PerformanceScoreFormula.ResolveActual(kpi.AggregationType, kpi.Unit, Total, Denominator)!.Value, 4),
        _ => Math.Round(Total / Count, 4),
    };
}
