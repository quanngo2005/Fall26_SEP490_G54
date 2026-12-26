using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>One VALID actual_progress row of an employee, and how a set of them becomes a reading.</summary>
internal sealed record KpiProgressRow(Guid Id, Guid EmployeeId, DateOnly Date, decimal Value, decimal? Denominator)
{
    public DistinctProgressRow ToDistinct() => new(Id, EmployeeId, Value);

    /// <param name="rows">Rows already limited to the owner and the dates.</param>
    /// <param name="cifs">The CIFs behind the rows of a distinct-customer KPI (EX06B); unused for the others.</param>
    public static KpiReading Read(
        KpiDefinition kpi, IReadOnlyCollection<KpiProgressRow> rows, IReadOnlyDictionary<Guid, ProgressCifs>? cifs, bool periodClosed)
    {
        if (rows.Count == 0)
        {
            return new KpiReading(null, false);
        }

        if (KpiDistinctCustomerReader.Applies(kpi))
        {
            return new KpiReading(KpiDistinctCustomerReader.Count(
                rows.Select(r => r.ToDistinct()).ToList(), cifs ?? new Dictionary<Guid, ProgressCifs>(), periodClosed).Actual.Actual, true);
        }

        if (kpi.AggregationType == KpiAggregationType.NoAggregation)
        {
            // A closing-date KPI shows its latest reading; a unit adds the latest one of each person.
            return new KpiReading(rows.GroupBy(r => r.EmployeeId).Sum(g => g.OrderByDescending(r => r.Date).ThenBy(r => r.Id).First().Value), true);
        }

        var actual = KpiActualCalculator.Aggregate(
            kpi.AggregationType, kpi.Unit, rows.Select(r => new KpiActualRow(r.Value, r.Denominator)).ToList()).Actual;
        decimal? observations = kpi.AggregationType switch
        {
            KpiAggregationType.Avg => rows.Sum(r => r.Denominator ?? 1m),
            KpiAggregationType.Ratio => rows.Sum(r => r.Denominator ?? 0m),
            _ => null,
        };
        return new KpiReading(actual, true, observations);
    }
}
