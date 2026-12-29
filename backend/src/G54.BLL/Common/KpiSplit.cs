using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>
/// How the target of a KPI is split. A cumulative KPI (SUM) and a balance (BALANCE) are shared out: the departments add up
/// to the branch and the employees to the department, and every quarter has a number of its own. The difference is time:
/// cumulative quarters add up to the year, while a balance is the one at the end of the period, so the year is its last
/// quarter and a quarter its last month. Any other KPI has one level for everybody.
/// </summary>
internal static class KpiSplit
{
    public static bool IsSplit(this KpiAggregationType aggregation) =>
        aggregation is KpiAggregationType.Sum or KpiAggregationType.Balance;

    /// <summary>The number of a period from its parts in order: the quarters of a year or the months of a quarter.</summary>
    public static decimal Total(this KpiAggregationType aggregation, IEnumerable<decimal> parts) =>
        aggregation == KpiAggregationType.Balance ? parts.LastOrDefault() : parts.Sum();

    /// <summary>The 3 month-end balances of a quarter: a straight line from the balance before it to its own.</summary>
    public static List<decimal> MonthPath(decimal opening, decimal closing) =>
        [opening + PartOf(closing - opening, 0), opening + PartOf(closing - opening, 1), closing];

    /// <summary>What a month (0-2) takes of a change of its quarter's balance: a third, two thirds, all of it.</summary>
    public static decimal PartOf(decimal change, int month) => month == 2 ? change : Math.Round(change * (month + 1) / 3m, 0);
}
