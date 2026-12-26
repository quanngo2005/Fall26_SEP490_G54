namespace G54.BLL.Common;

/// <summary>Where the viewed period stands on the business date.</summary>
public enum KpiPeriodPhase
{
    NotStarted,
    Running,
    Ended,
}

/// <summary>
/// Working days of a period at the closed cutoff (P6D-01, P6D-04): only finished days count, so today is still remaining.
/// </summary>
public sealed record KpiPeriodClock(KpiPeriodPhase Phase, int TotalDays, int ClosedDays)
{
    public int RemainingDays => TotalDays - ClosedDays;

    /// <summary>Closed days over all working days, 0 to 1; null when the calendar has no working day.</summary>
    public decimal? ClosedShare => TotalDays == 0 ? null : (decimal)ClosedDays / TotalDays;

    public static KpiPeriodClock At(IEnumerable<DateOnly> workingDays, DateOnly start, DateOnly end, DateOnly today)
    {
        var days = workingDays.Where(d => d >= start && d <= end).ToArray();
        var phase = today < start ? KpiPeriodPhase.NotStarted : today > end ? KpiPeriodPhase.Ended : KpiPeriodPhase.Running;
        return new KpiPeriodClock(phase, days.Length, days.Count(d => d < today));
    }
}

/// <summary>A target value and the first day it applies.</summary>
public sealed record KpiTargetVersion(DateOnly EffectiveFrom, decimal Target);

/// <summary>Expected value E at the closed cutoff (Phase 6 calculation spec, section 2). Never rounded; null means it cannot be known.</summary>
public static class KpiExpectedProgress
{
    /// <summary>
    /// E of one month for a SUM KPI. A new version continues from the E reached before it took effect and spreads the rest
    /// over the days left; a target below that E applies at once (P6X-07). The boundary day belongs to the newer version.
    /// </summary>
    /// <param name="versions">The versions of the month, oldest first; the first one counts from the start of the month.</param>
    /// <param name="monthDays">Working days of the whole month.</param>
    /// <param name="today">The business date; days before it are closed.</param>
    public static decimal? ForMonth(
        IReadOnlyList<KpiTargetVersion> versions, IReadOnlyCollection<DateOnly> monthDays, DateOnly today)
    {
        if (versions.Count == 0 || monthDays.Count == 0)
        {
            return null;
        }

        var expected = 0m;
        for (var i = 0; i < versions.Count; i++)
        {
            var from = i == 0 ? DateOnly.MinValue : versions[i].EffectiveFrom;
            var next = i + 1 < versions.Count ? versions[i + 1].EffectiveFrom : DateOnly.MaxValue;
            if (from > today)
            {
                break;
            }

            // Replaced before it was ever used.
            if (next <= from)
            {
                continue;
            }

            var target = versions[i].Target;
            if (target <= expected)
            {
                expected = target;
                continue;
            }

            var left = monthDays.Count(d => d >= from);
            if (left == 0)
            {
                return null;
            }

            expected += (target - expected) * monthDays.Count(d => d >= from && d < next && d < today) / left;
        }

        return expected;
    }

    /// <summary>E of a SUM KPI over several months: past months in full, the current month to date, nothing for later ones (P6X-02).</summary>
    /// <param name="months">E of every month of the period up to the current one; null when the month has no plan.</param>
    public static decimal? ForMonths(IReadOnlyCollection<decimal?> months) =>
        months.Count == 0 || months.Any(m => m is null) ? null : months.Sum();

    /// <summary>E of a BALANCE KPI: the planned path from the opening to the closing balance of the month (P6X-03).</summary>
    public static decimal? ForBalance(decimal? openingPlan, decimal closingPlan, decimal? closedShare) =>
        openingPlan is decimal opening && closedShare is decimal share ? opening + (closingPlan - opening) * share : null;
}
