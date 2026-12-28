using G54.BLL.Common.Validation;
using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>
/// The one definition of which risk events count against an employee, so the score, the tier cap, the ranking, the ledger
/// and the dashboards always read the same set.
/// </summary>
internal static class RiskEventRules
{
    /// <summary>Only a confirmed or resolved violation that was not reversed is penalised or caps a tier (P5Y-01).</summary>
    public static IQueryable<RiskEvent> Counted(this IQueryable<RiskEvent> events) =>
        events.Where(r => (r.Status == RiskEventStatus.Confirmed || r.Status == RiskEventStatus.Resolved) && r.ReversedAt == null);

    /// <summary>In-memory form of <see cref="Counted"/>.</summary>
    public static bool IsCounted(RiskEvent riskEvent) =>
        riskEvent.Status is RiskEventStatus.Confirmed or RiskEventStatus.Resolved && riskEvent.ReversedAt is null;

    /// <summary>Events that occurred in the period, by Vietnamese calendar day, whenever they were confirmed (P5Y-04).</summary>
    public static IQueryable<RiskEvent> OccurredIn(this IQueryable<RiskEvent> events, EvaluationPeriod period)
    {
        var (start, endExclusive) = ResultSubmissionPeriodScope.Bounds(period.StartDate, period.EndDate);
        return events.Where(r => r.OccurredAt >= start && r.OccurredAt < endExclusive);
    }
}
