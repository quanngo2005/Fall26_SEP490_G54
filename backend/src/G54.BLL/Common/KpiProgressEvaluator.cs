using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

/// <summary>One month of the plan of a unit or an employee.</summary>
internal sealed record KpiMonthPlan(DateOnly Start, DateOnly End, decimal Target, IReadOnlyList<KpiTargetVersion> Versions)
{
    /// <summary>The month plans of the given targets by owner and KPI, oldest first; superseded rows only feed the version chain.</summary>
    public static ILookup<(Guid Owner, Guid KpiId), KpiMonthPlan> Build(IReadOnlyCollection<TargetAssignment> rows)
    {
        var superseded = rows.Where(t => t.Status == TargetAssignmentStatus.Superseded).ToDictionary(t => t.Id);
        return EmployeeTargetRows.Together(rows.Where(t => t.Status == TargetAssignmentStatus.Active && t.EvaluationPeriod.PeriodType == PeriodType.Month))
            .OrderBy(t => t.EvaluationPeriod.StartDate)
            .ToLookup(t => (t.EmployeeId ?? t.DepartmentId!.Value, t.KpiDefinitionId),
                t => new KpiMonthPlan(t.EvaluationPeriod.StartDate, t.EvaluationPeriod.EndDate, t.TargetValue, TargetVersionChain.Of(t, superseded)));
    }

    /// <summary>The months of the period and the one before it, whose target is the opening plan of a balance.</summary>
    public static IQueryable<TargetAssignment> Query(IQueryable<TargetAssignment> targets, DateOnly start, DateOnly end)
    {
        var from = start.AddMonths(-1);
        return targets.AsNoTracking().Include(t => t.EvaluationPeriod).Include(t => t.KpiDefinition)
            .Where(t => t.EvaluationPeriod.PeriodType == PeriodType.Month
                && t.EvaluationPeriod.StartDate >= from && t.EvaluationPeriod.EndDate <= end
                && (t.Status == TargetAssignmentStatus.Active || t.Status == TargetAssignmentStatus.Superseded));
    }
}

/// <param name="HasRows">Some reading falls in the range, even when it does not make a value.</param>
/// <param name="Observations">Cases behind an average or a ratio; 0 when readings exist but nothing was due.</param>
/// <param name="IsPartial">Some of the people behind the value have no reading, so it is too low.</param>
internal sealed record KpiReading(decimal? Actual, bool HasRows, decimal? Observations = null, bool IsPartial = false);

/// <summary>One KPI of one owner over the viewed period, unrounded.</summary>
/// <param name="Actual">The latest total, today included.</param>
/// <param name="ClosedActual">The total at the closed cutoff, the only one compared with <paramref name="Expected"/>.</param>
internal sealed record KpiProgress(
    decimal? Target, decimal? Actual, decimal? ClosedActual, decimal? Expected, KpiRiskResult Risk, KpiForecast Forecast, KpiPace Pace,
    KpiSourceCheck Source, decimal? Observations, bool IsLowSample);

/// <summary>
/// The one calculation of progress, Risk, forecast and pace for a month, quarter, half year or year, shared by My Targets,
/// the employee period page and the unit dashboards (P6Z 6C/6D). It reads nothing: the caller supplies plans and readings.
/// </summary>
/// <param name="workingDays">Working days of the whole period.</param>
/// <param name="isFinal">The period is locked or closed.</param>
internal sealed class KpiProgressEvaluator(
    DateOnly start, DateOnly end, DateOnly today, IReadOnlyList<DateOnly> workingDays, bool isFinal, SystemParametersOptions settings)
{
    private readonly DateOnly requiredThrough = KpiSourceMarks.RequiredThrough(workingDays, end, today);

    public KpiPeriodClock Clock { get; } = KpiPeriodClock.At(workingDays, start, end, today);

    public DateOnly? ClosedThrough { get; } = workingDays.Where(d => d < today).Select(d => (DateOnly?)d).LastOrDefault();

    /// <param name="target">The target of the viewed period; null when none was assigned.</param>
    /// <param name="readThrough">The owner's reading from the start of the period through the given day.</param>
    public KpiProgress Evaluate(
        KpiDefinition kpi, decimal? target, IReadOnlyList<KpiMonthPlan> plans, KpiSourceMarks marks, Func<DateOnly, KpiReading> readThrough)
    {
        // A late source is judged on the last day it is complete, so actual and E stay on the same date.
        var source = marks.Check(kpi, requiredThrough, isFinal);
        var cutoffDay = source.CutoffDay(start, today);
        var clock = cutoffDay == today ? Clock : KpiPeriodClock.At(workingDays, start, end, cutoffDay);
        var isSum = kpi.AggregationType == KpiAggregationType.Sum;
        var isBalance = kpi.AggregationType == KpiAggregationType.Balance;

        var latest = readThrough(end);
        var closed = isBalance || cutoffDay > end ? latest : readThrough(cutoffDay.AddDays(-1));
        var actual = latest.Actual;
        if (isSum && !latest.HasRows && source.IsProven && start < today)
        {
            // A confirmed source without rows is a real 0; without the confirmation it stays "no data".
            actual = 0m;
        }

        var closedActual = isSum && !closed.HasRows && actual.HasValue ? 0m : closed.Actual;
        var policy = KpiRiskPolicy.For(kpi.Code, settings);
        var isLowSample = policy.IsLowSample(closed.Observations);
        if (target is not decimal goal)
        {
            return new KpiProgress(null, actual, closedActual, null, new KpiRiskResult(KpiRiskStatus.NoTarget),
                new KpiForecast(null, null, null, false, KpiForecastReason.NoTarget), new KpiPace(null, null, null), source,
                closed.Observations, isLowSample);
        }

        var supportsPace = isSum && kpi.Direction == KpiDirection.HigherBetter;
        var expected = isBalance ? ExpectedBalance(plans)
            : !supportsPace || goal <= 0m ? null
            : clock.Phase == KpiPeriodPhase.Ended ? goal
            : ExpectedVolume(plans, cutoffDay);
        var opening = isBalance ? plans.FirstOrDefault(p => p.End.AddDays(1) == start)?.Target : null;
        var input = new KpiRiskInput(goal, closedActual, expected, clock, opening, closed.HasRows ? closed.Observations : null, end);
        var risk = KpiRiskClassifier.Classify(kpi, input, settings);
        if (risk.Status == KpiRiskStatus.NoData && actual.HasValue)
        {
            // The only readings are from today, which is not closed yet.
            risk = new KpiRiskResult(KpiRiskStatus.Unclassified, Reason: KpiRiskReason.NoClosedDay);
        }

        risk = source.Apply(kpi, risk);
        if (closed.IsPartial && risk.Status != KpiRiskStatus.Met && KpiRiskStatus.IsConcluded(risk.Status))
        {
            risk = new KpiRiskResult(KpiRiskStatus.Unclassified, Reason: KpiRiskReason.SourcePartial);
        }

        var forecast = source.Reason is string reason && policy.SupportsForecast
            ? new KpiForecast(null, null, null, false, reason)
            : KpiForecastCalculator.Forecast(kpi, input, settings);
        var pace = supportsPace && source.Reason is null && actual < goal
            ? KpiForecastCalculator.Pace(input)
            : new KpiPace(null, null, null);
        return new KpiProgress(goal, actual, closedActual, expected, risk, forecast, pace, source, closed.Observations, isLowSample);
    }

    /// <summary>E of a SUM KPI: past months in full and the current month to date; unknown when a needed month has no plan (P6X-02).</summary>
    private decimal? ExpectedVolume(IReadOnlyList<KpiMonthPlan> plans, DateOnly cutoffDay)
    {
        var months = new List<decimal?>();
        for (var month = start; month <= end && month <= cutoffDay; month = month.AddMonths(1))
        {
            var plan = plans.FirstOrDefault(p => p.Start == month);
            months.Add(plan is null ? null
                : plan.End < cutoffDay ? plan.Target
                : KpiExpectedProgress.ForMonth(plan.Versions, DaysOf(plan), cutoffDay));
        }

        return KpiExpectedProgress.ForMonths(months);
    }

    /// <summary>E of a BALANCE KPI: today's point on the path of the current month (P6X-03).</summary>
    private decimal? ExpectedBalance(IReadOnlyList<KpiMonthPlan> plans)
    {
        var current = plans.FirstOrDefault(p => p.Start <= today && p.End >= today);
        if (current is null)
        {
            return null;
        }

        var opening = plans.FirstOrDefault(p => p.End.AddDays(1) == current.Start)?.Target;
        return KpiExpectedProgress.ForBalance(opening, current.Target,
            KpiPeriodClock.At(workingDays, current.Start, current.End, today).ClosedShare);
    }

    private List<DateOnly> DaysOf(KpiMonthPlan month) => workingDays.Where(d => d >= month.Start && d <= month.End).ToList();
}
