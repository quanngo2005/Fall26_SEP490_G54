using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

/// <summary>
/// Distinct-customer Actual plus the CIFs held by more than one employee. Legacy is true when the amount could not be traced
/// to CIFs and the period is closed, so the recorded sum is kept unverified (internal flag, not on the API yet).
/// </summary>
public sealed record KpiDistinctCustomerResult(KpiActualResult Actual, IReadOnlyList<string> SharedCifs, bool Legacy = false);

/// <summary>The CIFs one actual_progress row was built from; Complete is false when part of its value has no CIF.</summary>
public sealed record ProgressCifs(bool Complete, IReadOnlyList<(string Cif, Guid EmployeeId, decimal RawValue)> Items);

/// <summary>One VALID actual_progress row as a reader already loaded it.</summary>
public sealed record DistinctProgressRow(Guid ProgressId, Guid EmployeeId, decimal Value);

/// <summary>
/// EX06B (Phase 4 business decision, option B): eBank activation and Auto Saving count distinct customers (CIF) per KPI,
/// level and period. The set of CIFs is rebuilt for every level and period; child counts are never added. A CIF held by
/// two employees counts once for their parent and is reported for reconciliation; no employee is chosen, nothing is split.
/// Order of rules: fully traced to CIFs -> distinct (closed periods too); not fully traced and the period is closed -> the
/// recorded sum, flagged Legacy and never mixed into a distinct set; not fully traced and the period is open -> MissingData.
/// The KPI is recognised by its stable code; renaming the code in the KPI catalogue turns the rule off (known limit).
/// </summary>
public static class KpiDistinctCustomerReader
{
    private static readonly HashSet<string> Codes = new(StringComparer.Ordinal) { "KPI_EBANK_ACTIVE", "KPI_AUTO_SAVING" };

    public static bool Applies(KpiDefinition kpi) => Applies(kpi.Code);

    public static bool Applies(string kpiCode) => Codes.Contains(kpiCode);

    /// <summary>
    /// Batched CIF lookup: actual_progress -> work_result_item -> verified_work_result (VALID) -> verification ->
    /// result_submission -> work, or -> work_transaction -> work. A progress value equals the sum of its items' RawValue
    /// (VerifiedResultRecorder adds RawValue; the multiplier only affects item.Value), so any gap means an untraced amount.
    /// </summary>
    public static async Task<IReadOnlyDictionary<Guid, ProgressCifs>> LoadAsync(
        IQueryable<WorkResultItem> workResultItems, IReadOnlyCollection<DistinctProgressRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.ProgressId).Distinct().ToArray();
        var items = ids.Length == 0 ? [] : await workResultItems.AsNoTracking()
            .Where(i => ids.Contains(i.ActualProgressId) && i.VerifiedWorkResult.Status == VerifiedResultStatus.Valid)
            .Select(i => new
            {
                i.ActualProgressId,
                i.EmployeeId,
                i.RawValue,
                Cif = i.VerifiedWorkResult.Verification != null
                    ? i.VerifiedWorkResult.Verification.ResultSubmission.Work.CustomerCif
                    : i.VerifiedWorkResult.WorkTransaction != null ? i.VerifiedWorkResult.WorkTransaction.Work.CustomerCif : null,
            })
            .ToListAsync(ct);
        var byProgress = items.ToLookup(i => i.ActualProgressId);
        return rows.GroupBy(r => r.ProgressId).ToDictionary(g => g.Key, g =>
        {
            var traced = byProgress[g.Key].ToList();
            var complete = traced.Sum(i => i.RawValue) == g.First().Value && traced.All(i => !string.IsNullOrWhiteSpace(i.Cif));
            return new ProgressCifs(complete, traced.Where(i => !string.IsNullOrWhiteSpace(i.Cif))
                .Select(i => (i.Cif!.Trim().ToUpperInvariant(), g.First().EmployeeId, i.RawValue)).ToList());
        });
    }

    /// <summary>Applies the three rules to the rows of one level and period (rows already filtered by scope and dates).</summary>
    public static KpiDistinctCustomerResult Count(
        IReadOnlyCollection<DistinctProgressRow> rows, IReadOnlyDictionary<Guid, ProgressCifs> cifs, bool periodClosed)
    {
        if (rows.Count == 0)
        {
            return new KpiDistinctCustomerResult(KpiActualResult.NoData, []);
        }

        var traced = rows.Select(r => cifs.TryGetValue(r.ProgressId, out var c) ? c : null).ToList();
        if (traced.Any(c => c is null || !c.Complete))
        {
            if (!periodClosed)
            {
                return new KpiDistinctCustomerResult(KpiActualResult.MissingData, []);
            }

            var recorded = rows.Sum(r => r.Value);
            return new KpiDistinctCustomerResult(new KpiActualResult(recorded, recorded, null, KpiActualStatus.Ok), [], Legacy: true);
        }

        // A CIF counts while its net contribution is positive, so a fully reversed opening drops out.
        var perCif = traced.SelectMany(c => c!.Items)
            .GroupBy(i => i.Cif, StringComparer.Ordinal)
            .Where(g => g.Sum(i => i.RawValue) > 0m)
            .ToList();
        var shared = perCif.Where(g => g.Select(i => i.EmployeeId).Distinct().Count() > 1).Select(g => g.Key)
            .Order(StringComparer.Ordinal).ToList();
        // Rows exist and are fully traced: no new customer is a real 0, not missing data.
        decimal count = perCif.Count;
        return new KpiDistinctCustomerResult(new KpiActualResult(count, count, null, KpiActualStatus.Ok), shared);
    }

    /// <summary>
    /// Counts many buckets (e.g. month, quarter and year of each owner) from one batch: each row lists every bucket it
    /// belongs to and each bucket rebuilds its own CIF set, so a year is never the sum of its quarters.
    /// </summary>
    public static Dictionary<TKey, decimal?> CountGroups<TKey>(
        IEnumerable<(DistinctProgressRow Row, TKey Key)> memberships, IReadOnlyDictionary<Guid, ProgressCifs> cifs, Func<TKey, bool> periodClosed)
        where TKey : notnull =>
        memberships.GroupBy(m => m.Key).ToDictionary(g => g.Key, g => Count(g.Select(m => m.Row).ToList(), cifs, periodClosed(g.Key)).Actual.Actual);

    /// <summary>True when a CLOSED period among <paramref name="periods"/> holds the whole range.</summary>
    public static bool IsClosed(IEnumerable<EvaluationPeriod> periods, DateOnly start, DateOnly end) =>
        periods.Any(p => p.Status == PeriodStatus.Closed && p.StartDate <= start && p.EndDate >= end);
}
