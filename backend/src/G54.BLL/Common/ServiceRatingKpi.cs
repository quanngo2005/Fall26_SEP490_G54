using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

/// <summary>
/// The one place that says how a service-rating KPI reads the ratings (SA17, Phase 4). CSAT is the average score; the
/// 1-star rate is the share of 1-star ratings over the same ratings, in percent.
/// </summary>
internal static class ServiceRatingKpi
{
    public const string OneStarRateCode = "KPI_1STAR_RATE";

    public static bool ReadsRatings(KpiDefinition kpi) =>
        kpi is { DataSource: KpiDataSource.ServiceRating, AggregationType: KpiAggregationType.Avg };

    public static bool IsOneStarRate(KpiDefinition kpi) =>
        ReadsRatings(kpi) && string.Equals(kpi.Code, OneStarRateCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The ledger without the readings the ratings replace: a rating KPI counts its ledger rows only for the days before the
    /// first rating (2025 was closed before ratings were imported). Every other KPI keeps all its rows.
    /// </summary>
    public static IQueryable<ActualProgress> LedgerRows(IQueryable<ActualProgress> actuals, IQueryable<ServiceRating> ratings) =>
        actuals.Where(a => a.TargetAssignment.KpiDefinition.DataSource != KpiDataSource.ServiceRating
            || a.TargetAssignment.KpiDefinition.AggregationType != KpiAggregationType.Avg
            || !ratings.Any(r => r.RatingDate <= a.ProgressDate));

    /// <summary>The ratings per employee and day. Totals and counts are kept so each rating weighs the same across days (P3D-08).</summary>
    public static Task<List<ServiceRatingDay>> ReadDaysAsync(IQueryable<ServiceRating> ratings, CancellationToken ct) =>
        ratings.AsNoTracking()
            .GroupBy(r => new { r.EmployeeId, r.RatingDate })
            .Select(g => new ServiceRatingDay(g.Key.EmployeeId, g.Key.RatingDate, g.Sum(r => (decimal)r.Score), g.Count(), g.Count(r => r.Score == 1)))
            .ToListAsync(ct);
}

/// <summary>The ratings an employee received on one day; <see cref="Count"/> is the denominator of both rating KPIs.</summary>
internal sealed record ServiceRatingDay(Guid EmployeeId, DateOnly Date, decimal Total, int Count, int OneStar)
{
    /// <summary>The numerator: the score total, or 100 per 1-star rating so the average is their share in percent (SA17).</summary>
    public decimal ValueOf(KpiDefinition kpi) => ServiceRatingKpi.IsOneStarRate(kpi) ? 100m * OneStar : Total;
}
