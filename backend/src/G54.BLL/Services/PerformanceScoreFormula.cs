using G54.BLL.Common;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>
/// KPI score = achievement percent of the actual against the target (capped by the KPI maximum).
/// Group score = mean of its scored parts (KPI leaves and sub-groups) weighted by their weight among siblings,
/// normalised over the parts that have a score. Total score = sum of root group scores weighted by the profile.
/// </summary>
public sealed class PerformanceScoreFormula : IPerformanceScoreFormula
{
    /// <summary>Largest percent the achievement columns can store (numeric(10,4)).</summary>
    private const decimal MaxStoredPercent = 999999.9999m;

    /// <summary>Achievement of a lower-is-better KPI whose actual is zero and that has no maximum.</summary>
    private const decimal ZeroActualPercent = 100m;

    private static readonly decimal DefaultStandardPoints = new SystemParametersOptions().EvalStandardKpiPoints;

    public KpiScoreResult CalculateKpi(KpiScoreInput input)
    {
        var rawActual = ResolveActual(
            input.AggregationType,
            input.Unit,
            input.RawActualValue ?? input.ActualValue,
            input.ActualDenominator);
        var threshold = ResolveThreshold(input);
        if (rawActual is null || threshold is null)
        {
            return new KpiScoreResult(null, null, null);
        }

        if (input.Direction != KpiDirection.LowerBetter && threshold.Value <= 0m)
        {
            return new KpiScoreResult(null, null, null);
        }

        if (input.Direction == KpiDirection.LowerBetter && threshold.Value < 0m)
        {
            return new KpiScoreResult(null, null, null);
        }

        var achievement = AchievementPercent(
            input.Direction, input.Unit, rawActual.Value, threshold.Value, input.MaxAchievementPercent);
        var rawPercent = Math.Min(Math.Max(achievement, 0m), MaxStoredPercent);
        var cappedPercent = input.MaxAchievementPercent is { } cap ? Math.Min(rawPercent, cap) : rawPercent;
        var isBaselineMet = input.Direction switch
        {
            KpiDirection.HigherBetter => rawActual.Value >= threshold.Value,
            KpiDirection.LowerBetter => rawActual.Value <= threshold.Value,
            _ => rawPercent >= ZeroActualPercent,
        };

        var standardPoints = input.StandardPoints ?? DefaultStandardPoints;
        // Points only exist for summed KPIs; an average or ratio is a real value, so it scores like a quality KPI.
        if (input.AllowIncentive && input.AggregationType == KpiAggregationType.Sum)
        {
            // Transactions are points (raw x multiplier): the baseline is the target in points, the cap a share above
            // it. The score is the capped points scaled so that reaching the baseline earns the standard points.
            var rawPoints = Math.Max(input.ActualValue, 0m);
            var baselinePoints = threshold.Value * input.BaseMultiplier;
            var capPoints = input.MaxAchievementPercent is { } maxPct
                ? baselinePoints * maxPct / ZeroActualPercent
                : (decimal?)null;
            var scoredPoints = capPoints.HasValue ? Math.Min(rawPoints, capPoints.Value) : rawPoints;
            var componentScore = baselinePoints > 0m ? scoredPoints / baselinePoints * standardPoints : 0m;
            var isIncentiveEligible = isBaselineMet && capPoints.HasValue && rawPoints >= capPoints.Value;
            return new KpiScoreResult(rawPercent, cappedPercent, componentScore, isBaselineMet, isIncentiveEligible, capPoints, baselinePoints);
        }

        var nonIncentiveScore = isBaselineMet
            ? standardPoints
            : Math.Min(standardPoints, Math.Max(0m, rawPercent / ZeroActualPercent * standardPoints));
        return new KpiScoreResult(rawPercent, cappedPercent, nonIncentiveScore, isBaselineMet, false, standardPoints);
    }

    public decimal? CalculateGroup(GroupScoreInput input) =>
        EvaluationProfileTree.WeightedMean(input.Parts.Select(p => (p.WeightPercent, p.Score)));

    public decimal? CalculateTotal(IReadOnlyList<GroupScoreEntry> groups)
    {
        var scored = groups.Where(g => g.ComponentScore.HasValue).ToList();

        return scored.Count == 0
            ? null
            : scored.Sum(g => g.ComponentScore!.Value * g.WeightPercent / 100m);
    }

    /// <summary>The value compared with the target: a ratio KPI divides by its denominator, others use the sum or mean.</summary>
    public static decimal? ResolveActual(
        KpiAggregationType aggregationType,
        string unit,
        decimal? actualValue,
        decimal? actualDenominator)
    {
        if (!actualValue.HasValue)
        {
            return null;
        }

        if (aggregationType != KpiAggregationType.Ratio)
        {
            return actualValue.Value;
        }

        if (actualDenominator is not > 0m)
        {
            return null;
        }

        var ratio = actualValue.Value / actualDenominator.Value;
        return unit.Trim() == "%" ? ratio * 100m : ratio;
    }

    private static decimal? ResolveActual(KpiScoreInput input) =>
        ResolveActual(input.AggregationType, input.Unit, input.ActualValue, input.ActualDenominator);

    private static decimal? ResolveThreshold(KpiScoreInput input) =>
        input.TargetValue is > 0m ? input.TargetValue : input.BaselineValue;

    internal static decimal AchievementPercent(
        KpiDirection direction, string unit, decimal actual, decimal threshold, decimal? maxAchievementPercent = null)
    {
        switch (direction)
        {
            case KpiDirection.HigherBetter:
                return actual / threshold * 100m;
            case KpiDirection.LowerBetter:
                var ceiling = maxAchievementPercent ?? ZeroActualPercent;
                if (actual <= threshold)
                {
                    return ceiling;
                }

                return threshold == 0m || unit.Trim() == "%"
                    ? ceiling - (actual - threshold)
                    : threshold / actual * 100m;
            default:
                return 100m - Math.Abs(actual - threshold) / Math.Abs(threshold) * 100m;
        }
    }
}
