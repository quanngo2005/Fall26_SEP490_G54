namespace G54.BLL.Common;

/// <summary>What the priority score of a KPI still lacks; a missing part is never read as 0.</summary>
public static class KpiPriorityMissing
{
    public const string Weight = "WEIGHT";
    public const string Focus = "FOCUS";
}

/// <param name="Weight">Applied weight over the largest applied weight of the whole profile, 0 to 1; null outside the profile.</param>
/// <param name="IsFocus">Null when the period does not say which KPIs are in focus.</param>
/// <param name="HasMandatoryViolation">
/// A confirmed violation the regulation ties to this KPI (P6P-04). No operating source provides one yet (P6Z-02), so no caller
/// sets it; it is never derived from an open event, a zero target or a KPI name.
/// </param>
public sealed record KpiPriorityCandidate(
    Guid KpiId, string Code, string Status, decimal? GapRatio, decimal? Weight, bool? IsFocus, bool HasMandatoryViolation = false);

/// <param name="Score">50R + 30W + 20F, 0 to 100; null when a part is missing or the period is over.</param>
public sealed record KpiPriority(Guid KpiId, decimal? Score, IReadOnlyList<string> Missing);

/// <summary>
/// Order of the KPIs that need attention (P6P-02 to P6P-05). It ranks KPIs only: no status, score or employee rank depends on it.
/// </summary>
public static class KpiPriorityRanker
{
    private const decimal RiskPoints = 50m;
    private const decimal WeightPoints = 30m;
    private const decimal FocusPoints = 20m;

    /// <summary>
    /// KPIs with a mandatory violation come before every other one, whatever their status. Then scored KPIs first, by score, adverse gap and code; then the KPIs without a score, by status, gap and code. After the
    /// period the unmet KPIs are listed by gap, without a score.
    /// </summary>
    public static IReadOnlyList<KpiPriority> Rank(IEnumerable<KpiPriorityCandidate> candidates)
    {
        var rows = candidates
            .Where(c => c.HasMandatoryViolation || HasRisk(c) || c.Status == KpiRiskStatus.NotMet)
            .Select(c => (Candidate: c, Priority: Evaluate(c)))
            .ToLookup(r => r.Candidate.HasMandatoryViolation);
        return [.. Order(rows[true].ToList()), .. Order(rows[false].ToList())];
    }

    private static IEnumerable<KpiPriority> Order(List<(KpiPriorityCandidate Candidate, KpiPriority Priority)> rows) =>
        rows.Where(r => r.Priority.Score.HasValue).GroupBy(r => r.Priority.Score!.Value).OrderByDescending(g => g.Key)
            .Concat(rows.Where(r => r.Priority.Score is null).GroupBy(r => RiskFactor(r.Candidate.Status)).OrderByDescending(g => g.Key))
            .SelectMany(BreakTie)
            .Select(r => r.Priority);

    /// <summary>The largest positive weight of the profile becomes 1 (P6P-03).</summary>
    public static IReadOnlyDictionary<Guid, decimal> Normalize(IReadOnlyDictionary<Guid, decimal> appliedWeights)
    {
        var max = appliedWeights.Values.DefaultIfEmpty(0m).Max();
        return max <= 0m ? new Dictionary<Guid, decimal>() : appliedWeights.ToDictionary(w => w.Key, w => w.Value / max);
    }

    private static KpiPriority Evaluate(KpiPriorityCandidate c)
    {
        if (!HasRisk(c))
        {
            return new KpiPriority(c.KpiId, null, []);
        }

        var missing = new List<string>();
        if (c.Weight is null)
        {
            missing.Add(KpiPriorityMissing.Weight);
        }

        if (c.IsFocus is null)
        {
            missing.Add(KpiPriorityMissing.Focus);
        }

        decimal? score = missing.Count > 0
            ? null
            : RiskPoints * RiskFactor(c.Status) + WeightPoints * c.Weight + FocusPoints * (c.IsFocus == true ? 1m : 0m);
        return new KpiPriority(c.KpiId, score, missing);
    }

    private static bool HasRisk(KpiPriorityCandidate c) => c.Status is KpiRiskStatus.AtRisk or KpiRiskStatus.Slow;

    private static decimal RiskFactor(string status) => status == KpiRiskStatus.Slow ? 0.5m : 1m;

    /// <summary>The gap is compared only when every KPI of the tie has one.</summary>
    private static IEnumerable<(KpiPriorityCandidate Candidate, KpiPriority Priority)> BreakTie(
        IEnumerable<(KpiPriorityCandidate Candidate, KpiPriority Priority)> tie)
    {
        var rows = tie.ToList();
        var comparable = rows.All(r => r.Candidate.GapRatio.HasValue);
        return rows.OrderByDescending(r => comparable ? r.Candidate.GapRatio : null)
            .ThenBy(r => r.Candidate.Code, StringComparer.Ordinal);
    }
}
