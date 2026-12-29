using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>Turns the targets and actuals of a year into the completion shown on the plan lists, for the year or one quarter.</summary>
public static class PlanCompletionCalculator
{
    /// <summary>A KPI below its target counts as "near" from this percent.</summary>
    public const decimal NearPercent = 90m;

    private const decimal Full = 100m;
    private const int MonthsPerQuarter = 3;

    /// <summary>
    /// One KPI over the shown period. <c>ActualMonths</c> are the months of the period, <c>PlanSteps</c> the targets
    /// one level below it: the 4 quarters of a year, the 3 months of a quarter.
    /// </summary>
    private sealed record PeriodRow(
        KpiDefinition Kpi, decimal? Target, decimal? Actual, IReadOnlyList<decimal?> ActualMonths, IReadOnlyList<decimal?> PlanSteps);

    /// <param name="quarter">1-4, or null for the whole year.</param>
    /// <param name="startedMonths">Months of the year that have started: 12 for a past year, 0 for a coming one.</param>
    public static PlanCompletionDto Calculate(
        int year, int? quarter, IReadOnlyList<(KpiDefinition Kpi, YearPlanHistoryDto Progress)> kpis, int startedMonths)
    {
        var rows = kpis.Select(k => ForPeriod(k.Kpi, k.Progress, quarter)).ToList();
        var startedInPeriod = quarter is { } q ? Math.Clamp(startedMonths - ((q - 1) * MonthsPerQuarter), 0, MonthsPerQuarter) : startedMonths;
        var scored = rows.Select(r => (r.Kpi, Percent: Percent(r.Kpi.Direction, r.Target, r.Actual))).ToList();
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
            year, quarter, startedMonths, rows.Count, met, near, percents.Count - met - near, rows.Count - percents.Count, groups,
            Trend(rows, startedInPeriod));
    }

    /// <summary>A KPI that does not add up is measured against its year target in every quarter, unless the quarter has its own.</summary>
    private static PeriodRow ForPeriod(KpiDefinition kpi, YearPlanHistoryDto progress, int? quarter)
    {
        if (quarter is not { } q)
        {
            return new PeriodRow(kpi, progress.Target, progress.Actual, progress.ActualMonths, progress.TargetQuarters);
        }

        var own = progress.TargetQuarters.ElementAtOrDefault(q - 1);
        var firstMonth = (q - 1) * MonthsPerQuarter;
        return new PeriodRow(
            kpi,
            kpi.AggregationType == KpiAggregationType.Sum ? own : own ?? progress.Target,
            progress.ActualQuarters.ElementAtOrDefault(q - 1),
            progress.ActualMonths.Skip(firstMonth).Take(MonthsPerQuarter).ToList(),
            progress.TargetMonths.Skip(firstMonth).Take(MonthsPerQuarter).ToList());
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

    private static PlanCompletionTrendDto Trend(IReadOnlyList<PeriodRow> rows, int startedMonths)
    {
        var additive = rows
            .Where(r => r.Kpi.AggregationType == KpiAggregationType.Sum
                && r.Kpi.Direction == KpiDirection.HigherBetter
                && r.Target is > 0m
                && r.Actual is not null)
            .ToList();
        if (additive.Count == 0)
        {
            return new PlanCompletionTrendDto(0, [], []);
        }

        var actual = Enumerable.Range(1, startedMonths)
            .Select(m => Shown(additive.Average(p => Math.Clamp(p.ActualMonths.Take(m).Sum(v => v ?? 0m) / p.Target!.Value * Full, 0m, Full))))
            .ToList();
        var planned = additive.Where(p => p.PlanSteps.Count > 0 && p.PlanSteps.All(v => v is not null)).ToList();
        var plan = planned.Count == 0
            ? []
            : Enumerable.Range(1, planned[0].PlanSteps.Count)
                .Select(step => Shown(planned.Average(p => p.PlanSteps.Take(step).Sum(v => v ?? 0m) / p.Target!.Value * Full)))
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
