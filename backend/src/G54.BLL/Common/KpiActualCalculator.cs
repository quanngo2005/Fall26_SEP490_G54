using G54.DAL.Entities;

namespace G54.BLL.Common;

/// <summary>Why an Actual is or is not available. Missing input is never turned into zero.</summary>
public enum KpiActualStatus
{
    Ok,

    /// <summary>The source is present but no row falls in scope/period (or a ratio denominator is zero).</summary>
    NoData,

    /// <summary>The caller could not prove the source is complete; Actual stays null.</summary>
    MissingData,
}

/// <summary>One stored Actual row: a SUM delta, an AVG (sum, count) pair or a RATIO (numerator, denominator) pair.</summary>
public sealed record KpiActualRow(decimal Value, decimal? Denominator);

/// <summary>Unrounded Actual plus the N/D pair it came from, so readers round only for display.</summary>
public sealed record KpiActualResult(decimal? Actual, decimal? Numerator, decimal? Denominator, KpiActualStatus Status)
{
    public static readonly KpiActualResult NoData = new(null, null, null, KpiActualStatus.NoData);
    public static readonly KpiActualResult MissingData = new(null, null, null, KpiActualStatus.MissingData);
}

/// <summary>A source event before netting: business key, optional key of the original it reverses, value, date.</summary>
public sealed record KpiSourceEvent(string Key, string? ReversesKey, Guid EmployeeId, DateOnly BusinessDate, decimal Value, string? CustomerCif = null);

/// <summary>Netting outcome with reconciliation counts (accepted, replayed, conflicting, rejected).</summary>
public sealed record KpiNetResult(
    decimal Total,
    IReadOnlyList<KpiSourceEvent> Accepted,
    int Replays,
    IReadOnlyList<string> Conflicts,
    IReadOnlyList<string> Rejected);

/// <summary>
/// Phase 4 shared Actual calculator (pure, no I/O). Readers filter by permitted scope and period before calling it.
/// AVG rows already carry percent points (100 per met observation) so they are never multiplied again; RATIO rows carry
/// raw counts and are multiplied by 100 exactly once when the unit is "%".
/// </summary>
public static class KpiActualCalculator
{
    public static KpiActualResult Aggregate(KpiAggregationType type, string unit, IReadOnlyCollection<KpiActualRow> rows)
    {
        if (rows.Count == 0)
        {
            return KpiActualResult.NoData;
        }

        var sum = rows.Sum(r => r.Value);
        switch (type)
        {
            case KpiAggregationType.Sum:
                return new KpiActualResult(sum, sum, null, KpiActualStatus.Ok);
            case KpiAggregationType.Avg:
                // A row without a count is one entry.
                var entries = rows.Sum(r => r.Denominator ?? 1m);
                return entries == 0m ? KpiActualResult.NoData : new KpiActualResult(sum / entries, sum, entries, KpiActualStatus.Ok);
            case KpiAggregationType.Ratio:
                var denominator = rows.Sum(r => r.Denominator ?? 0m);
                if (denominator == 0m)
                {
                    return KpiActualResult.NoData;
                }

                var ratio = sum / denominator;
                return new KpiActualResult(unit.Trim() == "%" ? ratio * 100m : ratio, sum, denominator, KpiActualStatus.Ok);
            default:
                // BALANCE and NO_AGGREGATION are closing-date values, never summed over days.
                return KpiActualResult.MissingData;
        }
    }

    /// <summary>
    /// Nets events by business key: an identical replay counts once, a different payload under the same key is a conflict
    /// (first kept, reported). A reversal (P4A-04) reduces its original by its absolute amount, so 100 − 30 − 20 leaves 50;
    /// an original reduced to zero drops out. A reversal whose original is missing is rejected. When the reversals of an
    /// original add up to more than the original, all of them are rejected and the original is kept whole (never clamped),
    /// so the result does not depend on arrival order. COUNT KPIs refuse negative originals; signed SUM (CASA) accepts them.
    /// Rejected and Conflicts both need reconciliation: on a conflict the first payload is kept, so a caller must not treat
    /// Total as settled while either list is non-empty.
    /// </summary>
    public static KpiNetResult Net(IEnumerable<KpiSourceEvent> events, bool isCount)
    {
        var byKey = new Dictionary<string, KpiSourceEvent>(StringComparer.Ordinal);
        var conflicts = new List<string>();
        var rejected = new List<string>();
        var replays = 0;

        foreach (var e in events)
        {
            if (byKey.TryGetValue(e.Key, out var seen))
            {
                if (seen == e)
                {
                    replays++;
                }
                else
                {
                    conflicts.Add(e.Key);
                }

                continue;
            }

            if (e.ReversesKey is null && isCount && e.Value < 0m)
            {
                rejected.Add(e.Key);
                continue;
            }

            byKey[e.Key] = e;
        }

        var remaining = byKey.Values.Where(e => e.ReversesKey is null).ToDictionary(e => e.Key, e => Math.Abs(e.Value), StringComparer.Ordinal);
        foreach (var group in byKey.Values.Where(e => e.ReversesKey is not null).GroupBy(e => e.ReversesKey!).ToList())
        {
            foreach (var e in group)
            {
                byKey.Remove(e.Key);
            }

            var reversed = group.Sum(e => Math.Abs(e.Value));
            if (!remaining.TryGetValue(group.Key, out var original) || reversed > original)
            {
                rejected.AddRange(group.Select(e => e.Key));
                continue;
            }

            remaining[group.Key] = original - reversed;
        }

        var accepted = byKey.Values
            .Where(e => remaining[e.Key] != 0m)
            .Select(e => e with { Value = Math.Sign(e.Value) * remaining[e.Key] })
            .ToList();
        return new KpiNetResult(accepted.Sum(e => e.Value), accepted, replays, conflicts, rejected);
    }

    /// <summary>Keeps events inside [start, end] (VN business dates, both ends inclusive, periods disjoint) and in scope.</summary>
    public static IEnumerable<KpiSourceEvent> InScope(
        IEnumerable<KpiSourceEvent> events, IReadOnlySet<Guid> permittedEmployees, DateOnly start, DateOnly end) =>
        events.Where(e => permittedEmployees.Contains(e.EmployeeId) && e.BusinessDate >= start && e.BusinessDate <= end);

    /// <summary>EX06: distinct CIF is rebuilt per level and period as a union; child distinct counts are never added.
    /// Events without a CIF make the result MissingData rather than being dropped.</summary>
    public static KpiActualResult DistinctCustomers(IReadOnlyCollection<KpiSourceEvent> accepted)
    {
        if (accepted.Count == 0)
        {
            return KpiActualResult.NoData;
        }

        if (accepted.Any(e => string.IsNullOrWhiteSpace(e.CustomerCif)))
        {
            return KpiActualResult.MissingData;
        }

        decimal count = accepted.Select(e => e.CustomerCif!.Trim().ToUpperInvariant()).Distinct(StringComparer.Ordinal).Count();
        return new KpiActualResult(count, count, null, KpiActualStatus.Ok);
    }

    /// <summary>BALANCE: each owner's latest revision dated exactly on the cutoff, summed across owners; an earlier balance is not carried forward.</summary>
    public static KpiActualResult Balance(IEnumerable<(Guid EmployeeId, DateOnly BusinessDate, int Revision, decimal Value)> snapshots, DateOnly cutoff)
    {
        var latest = snapshots
            .Where(s => s.BusinessDate == cutoff)
            .GroupBy(s => s.EmployeeId)
            .Select(g => g.OrderByDescending(s => s.Revision).First().Value)
            .ToList();
        return latest.Count == 0 ? KpiActualResult.MissingData : new KpiActualResult(latest.Sum(), latest.Sum(), null, KpiActualStatus.Ok);
    }
}
