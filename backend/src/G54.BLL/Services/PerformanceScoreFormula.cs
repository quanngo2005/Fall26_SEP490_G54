using G54.BLL.Common;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>
/// KPI score = standard points x applied percent, the achievement of the actual against the target floored at 0 and
/// capped by the KPI maximum (100 when a KPI without an incentive has none).
/// Group score = mean of its scored parts (KPI leaves and sub-groups) weighted by their weight among siblings,
/// normalised over the parts that are not N/A. Total score = sum of root group scores weighted by the profile, null while
/// a part or a group is missing its score.
/// </summary>
public sealed class PerformanceScoreFormula : IPerformanceScoreFormula
{
    /// <summary>Largest percent the achievement columns can store (numeric(10,4)).</summary>
    private const decimal MaxStoredPercent = 999999.9999m;

    private const decimal FullPercent = 100m;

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

        // A target of 0 has no ratio: N/A, except "no more than 0 cases", which a lower-is-better KPI can meet (P5X-02).
        if (threshold.Value < 0m || (threshold.Value == 0m && input.Direction != KpiDirection.LowerBetter))
        {
            return new KpiScoreResult(null, null, null);
        }

        // Points only exist for summed KPIs; an average or ratio is a real value, so it scores like a quality KPI.
        var scoresPoints = input.AllowIncentive && input.AggregationType == KpiAggregationType.Sum
            && input.Direction == KpiDirection.HigherBetter;
        var baselinePoints = scoresPoints ? threshold.Value * input.BaseMultiplier : (decimal?)null;
        var achievement = baselinePoints is > 0m
            ? input.ActualValue / baselinePoints.Value * FullPercent
            : AchievementPercent(input.Direction, rawActual.Value, threshold.Value);

        // The raw percent keeps its sign (P5X-05); only the applied percent is floored at 0 and capped.
        var rawPercent = Math.Clamp(achievement, -MaxStoredPercent, MaxStoredPercent);
        var cap = input.MaxAchievementPercent ?? (input.AllowIncentive ? null : FullPercent);
        var appliedPercent = Math.Max(0m, cap.HasValue ? Math.Min(rawPercent, cap.Value) : rawPercent);
        var isBaselineMet = input.Direction switch
        {
            KpiDirection.HigherBetter => rawActual.Value >= threshold.Value,
            KpiDirection.LowerBetter => rawActual.Value <= threshold.Value,
            _ => rawPercent >= FullPercent,
        };
        var standardPoints = input.StandardPoints ?? DefaultStandardPoints;

        return new KpiScoreResult(
            rawPercent,
            appliedPercent,
            standardPoints * appliedPercent / FullPercent,
            isBaselineMet,
            scoresPoints && isBaselineMet && cap.HasValue && rawPercent >= cap.Value,
            (baselinePoints ?? standardPoints) * cap / FullPercent,
            baselinePoints);
    }

    public decimal? CalculateGroup(GroupScoreInput input) =>
        input.Parts.Any(p => p.IsMissing && p.WeightPercent > 0m)
            ? null
            : EvaluationProfileTree.WeightedMean(input.Parts.Select(p => (p.WeightPercent, p.Score)));

    public decimal? CalculateTotal(IReadOnlyList<GroupScoreEntry> groups) =>
        // A group without a score holds the total: its weight never moves to the others and it is not 0 (P5D-04).
        groups.Count == 0 || groups.Any(g => g.WeightPercent > 0m && !g.ComponentScore.HasValue)
            ? null
            : groups.Sum(g => (g.ComponentScore ?? 0m) * g.WeightPercent / 100m);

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

    /// <summary>The target, or the baseline of a KPI that has no target. A target set to 0 stays 0 (P5X-02).</summary>
    private static decimal? ResolveThreshold(KpiScoreInput input) => input.TargetValue ?? input.BaselineValue;

    internal static decimal AchievementPercent(KpiDirection direction, decimal actual, decimal threshold) => direction switch
    {
        KpiDirection.HigherBetter => actual / threshold * FullPercent,
        // Meeting the limit is 100 whatever the maximum is; beyond it the share of the limit, in every unit.
        KpiDirection.LowerBetter => actual <= threshold ? FullPercent : threshold / actual * FullPercent,
        _ => FullPercent - Math.Abs(actual - threshold) / Math.Abs(threshold) * FullPercent,
    };
}
