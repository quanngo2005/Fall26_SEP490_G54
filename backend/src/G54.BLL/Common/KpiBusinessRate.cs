using G54.BLL.Common.Extensions;
using G54.BLL.Services;
using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <param name="Weight">Weight of the KPI in the evaluation profile; null when the profile does not hold it.</param>
internal sealed record KpiRateInput(KpiDefinition Kpi, decimal? Target, decimal? Actual, decimal? Weight);

/// <param name="Share">Weight as a share of the counted KPIs, summing to 100; null when the KPI is left out.</param>
/// <param name="Excluded">Why the KPI is left out: NOT_VOLUME, NO_TARGET or NO_DATA.</param>
internal sealed record KpiRatePart(KpiDefinition Kpi, decimal? Rate, decimal? Weight, decimal? Share, string? Excluded);

/// <summary>Achievement of one KPI and the business rate over several, the same for a person, a department and a branch.</summary>
internal static class KpiBusinessRate
{
    /// <summary>Only a volume has an achievement percentage; the other KPIs compare the value with the target.</summary>
    public static bool IsVolume(KpiDefinition kpi) =>
        kpi.AggregationType == KpiAggregationType.Sum && kpi.Direction == KpiDirection.HigherBetter;

    public static decimal? Achievement(KpiDefinition kpi, decimal? actual, decimal? target) =>
        actual.HasValue && target.HasValue && KpiRiskClassifier.IsTargetValid(kpi.Direction, target.Value)
            ? PerformanceScoreFormula.AchievementPercent(kpi.Direction, actual.Value, target.Value)
            : null;

    /// <summary>
    /// Distance to the threshold in the KPI's unit (percentage points for % KPIs), 0 once met: the shortfall for
    /// higher-is-better, the excess for lower-is-better and the absolute difference for on-target KPIs.
    /// </summary>
    public static decimal? Gap(KpiDirection direction, decimal? target, decimal? actual) =>
        actual is not decimal value || target is not decimal goal || !KpiRiskClassifier.IsTargetValid(direction, goal) ? null : direction switch
        {
            KpiDirection.LowerBetter => Math.Max(0m, value - goal),
            KpiDirection.OnTarget => Math.Abs(value - goal),
            _ => Math.Max(0m, goal - value),
        };

    /// <summary>
    /// Every KPI with its share in the business rate. Only volume KPIs with a target and data count; weights missing from the
    /// profile are equal, and all are normalised over the counted KPIs. No achievement cap is applied.
    /// </summary>
    public static KpiRatePart[] Parts(IEnumerable<KpiRateInput> kpis)
    {
        var parts = kpis.Select(k =>
        {
            if (!IsVolume(k.Kpi))
            {
                return new KpiRatePart(k.Kpi, null, null, null, "NOT_VOLUME");
            }

            if (k.Target is not decimal target || !KpiRiskClassifier.IsTargetValid(k.Kpi.Direction, target))
            {
                return new KpiRatePart(k.Kpi, null, null, null, "NO_TARGET");
            }

            var rate = Achievement(k.Kpi, k.Actual, target);
            return new KpiRatePart(k.Kpi, rate, k.Weight, null, rate.HasValue ? null : "NO_DATA");
        }).ToArray();
        var counted = parts.Where(p => p.Excluded is null).ToArray();
        if (counted.Length == 0)
        {
            return parts;
        }

        var equalWeight = 100m / counted.Length;
        var totalWeight = counted.Sum(p => p.Weight ?? equalWeight);
        return parts.Select(p => p.Excluded is null
            ? p with { Share = totalWeight > 0m ? (p.Weight ?? equalWeight) * 100m / totalWeight : equalWeight }
            : p).ToArray();
    }

    public static decimal? Rate(IReadOnlyList<KpiRatePart> parts)
    {
        var counted = parts.Where(p => p.Excluded is null).ToArray();
        return counted.Length == 0 ? null : counted.Sum(p => p.Rate!.Value * p.Share!.Value) / 100m;
    }
}
