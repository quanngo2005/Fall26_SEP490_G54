using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>Turns the targets and actuals of a year into the completion shown on the plan lists.</summary>
public static class PlanCompletionCalculator
{
    /// <summary>A KPI below its target counts as "near" from this percent.</summary>
    public const decimal NearPercent = 90m;

    private const decimal Full = 100m;
    private const int QuartersPerYear = 4;

    /// <param name="startedMonths">Months of the year that have started: 12 for a past year, 0 for a coming one.</param>
    public static PlanCompletionDto Calculate(
        int year, IReadOnlyList<(KpiDefinition Kpi, YearPlanHistoryDto Progress)> rows, int startedMonths)
    {
        var scored = rows.Select(r => (r.Kpi, r.Progress, Percent: Percent(r.Kpi.Direction, r.Progress.Target, r.Progress.Actual))).ToList();
        var percents = scored.Where(s => s.Percent is not null).Select(s => s.Percent!.Value).ToList();
        var groups = scored
            .GroupBy(s => (s.Kpi.KpiGroup.Code, s.Kpi.KpiGroup.Name))
            .OrderBy(g => g.Key.Code, StringComparer.Ordinal)
            .Select(g =>
            {
                var measured = g.Where(s => s.Percent is not null).ToList();
                var lowest = measured.OrderBy(s => s.Percent).ThenBy(s => s.Kpi.Code, StringComparer.Ordinal).FirstOrDefault();
                return new PlanCompletionGroupDto(
                    g.Key.Name,
                    g.Count(),
                    measured.Count == 0 ? null : Shown(measured.Average(s => s.Percent!.Value)),
                    lowest.Percent is null or >= Full ? null : new PlanCompletionKpiDto(lowest.Kpi.Code, lowest.Kpi.Name, Shown(lowest.Percent.Value)));
            })
            .ToList();
        var met = percents.Count(p => p >= Full);
        var near = percents.Count(p => p is >= NearPercent and < Full);
        return new PlanCompletionDto(
            year, rows.Count, met, near, percents.Count - met - near, rows.Count - percents.Count, groups, Trend(rows, startedMonths));
    }

    /// <summary>Completion of one KPI, 0-100; null without a result or without a target it can be measured against.</summary>
    public static decimal? Percent(KpiDirection direction, decimal? target, decimal? actual)
    {
        if (target is not { } t || actual is not { } a)
        {
            return null;
        }

        if (direction == KpiDirection.LowerBetter)
        {
            return a <= t ? Full : Math.Max(0m, t / a * Full);
        }

        if (t <= 0m)
        {
            return null;
        }

        var percent = direction == KpiDirection.HigherBetter ? a / t * Full : Full - (Math.Abs(a - t) / t * Full);
        return Math.Clamp(percent, 0m, Full);
    }

    private static PlanCompletionTrendDto Trend(IReadOnlyList<(KpiDefinition Kpi, YearPlanHistoryDto Progress)> rows, int startedMonths)
    {
        var additive = rows
            .Where(r => r.Kpi.AggregationType == KpiAggregationType.Sum
                && r.Kpi.Direction == KpiDirection.HigherBetter
                && r.Progress.Target is > 0m
                && r.Progress.Actual is not null)
            .Select(r => r.Progress)
            .ToList();
        if (additive.Count == 0)
        {
            return new PlanCompletionTrendDto(0, [], []);
        }

        var actual = Enumerable.Range(1, startedMonths)
            .Select(m => Shown(additive.Average(p => Math.Clamp(p.ActualMonths.Take(m).Sum(v => v ?? 0m) / p.Target!.Value * Full, 0m, Full))))
            .ToList();
        var planned = additive.Where(p => p.TargetQuarters.Count == QuartersPerYear && p.TargetQuarters.All(q => q is not null)).ToList();
        var plan = planned.Count == 0
            ? []
            : Enumerable.Range(1, QuartersPerYear)
                .Select(q => Shown(planned.Average(p => p.TargetQuarters.Take(q).Sum(v => v ?? 0m) / p.Target!.Value * Full)))
                .ToList();
        return new PlanCompletionTrendDto(additive.Count, actual, plan);
    }

    /// <summary>One decimal, never rounded up to 100 while something is still missing.</summary>
    private static decimal Shown(decimal percent)
    {
        var rounded = Math.Round(percent, 1, MidpointRounding.AwayFromZero);
        return percent < Full && rounded >= Full ? 99.9m : rounded;
    }
}
