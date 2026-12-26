using G54.BLL.Common;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Evaluation;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed class PerformanceScoreCalculator(
    AppDbContext db,
    IPerformanceScoreFormula formula,
    IOptions<SystemParametersOptions>? parameters = null,
    TimeProvider? time = null) : IPerformanceScoreCalculator
{
    /// <summary>Decimal places of the score columns (numeric(10,4)); every score is rounded to it once, here.</summary>
    internal const int ScoreDecimals = 4;

    public async Task<IReadOnlyDictionary<Guid, PerformanceScoreResult>> CalculateAsync(
        IReadOnlyCollection<PerformanceScoreSubject> subjects,
        EvaluationPeriod period,
        CancellationToken cancellationToken = default)
    {
        var results = new Dictionary<Guid, PerformanceScoreResult>();
        if (subjects.Count == 0)
        {
            return results;
        }

        if (subjects.Any(s => s.Profile.Status != EvaluationProfileStatus.Active
            && (s.Profile.Status != EvaluationProfileStatus.Inactive || s.Profile.ApprovedAt is null)))
        {
            throw new ValidationException("Chỉ chấm điểm bằng hồ sơ đánh giá đã được duyệt.");
        }

        if (subjects.Any(s => s.Profile.EffectiveFrom > period.EndDate || s.Profile.EffectiveTo < period.StartDate))
        {
            throw new ValidationException("Hồ sơ đánh giá không có hiệu lực trong kỳ chấm điểm.");
        }

        var roots = subjects.ToDictionary(
            s => s.EmployeeId,
            s => EvaluationProfileTree.Build(s.Profile.EvaluationProfileItems));
        var employeeIds = roots.Keys.ToList();
        var departmentIds = subjects.Select(s => s.DepartmentId).Distinct().ToList();
        var leaves = roots.Values.SelectMany(r => r).SelectMany(EvaluationProfileTree.ActiveLeaves).ToArray();
        var kpiIds = leaves.Select(leaf => leaf.Item.KpiDefinitionId!.Value).Distinct().ToList();
        var balanceIds = leaves.Where(leaf => leaf.Kpi?.AggregationType == KpiAggregationType.Balance)
            .Select(leaf => leaf.Item.KpiDefinitionId!.Value).Distinct().ToArray();
        var closingDate = KpiBalanceSnapshotReader.ClosingDate(period.EndDate, (time ?? TimeProvider.System).GetBusinessToday());
        var balances = balanceIds.Length == 0 ? [] : await KpiBalanceSnapshotReader.LatestRevisions(db.KpiBalanceSnapshots.AsNoTracking()
                .Where(s => s.BusinessDate == closingDate && employeeIds.Contains(s.EmployeeId) && balanceIds.Contains(s.KpiDefinitionId)))
            .ToListAsync(cancellationToken);
        var balanceByEmployee = balances.ToLookup(s => s.EmployeeId);

        var targets = await LoadTargetsAsync(period, employeeIds, departmentIds, kpiIds, cancellationToken);
        var baseMultipliers = await LoadBaseMultipliersAsync(kpiIds, period, cancellationToken);
        var progress = (await LoadProgressAsync(period, employeeIds, cancellationToken))
            .ToLookup(row => row.EmployeeId);
        var risks = (await LoadRiskEventsAsync(period, employeeIds, cancellationToken))
            .ToLookup(risk => risk.EmployeeId);

        foreach (var subject in subjects)
        {
            results[subject.EmployeeId] = ScoreSubject(
                subject,
                roots[subject.EmployeeId],
                targets,
                baseMultipliers,
                progress[subject.EmployeeId].ToList(),
                risks[subject.EmployeeId].OrderByDescending(r => r.OccurredAt).ToList(),
                period, closingDate, balanceByEmployee[subject.EmployeeId]);
        }

        return results;
    }

    private PerformanceScoreResult ScoreSubject(
        PerformanceScoreSubject subject,
        IReadOnlyList<ProfileNode> roots,
        List<TargetRow> targets,
        IReadOnlyDictionary<Guid, decimal> baseMultipliers,
        List<ProgressRow> progress,
        List<RiskEvent> risks,
        EvaluationPeriod period,
        DateOnly closingDate,
        IEnumerable<KpiBalanceSnapshot> balances)
    {
        // Every version of a KPI in effect during the period is its own segment (BR-15): one ScoredKpi per segment,
        // its target and weight prorated to the days it covers. A KPI with a single segment spanning the whole
        // period (the common case, and every case before BR-15) scores exactly as before.
        var segmentsByKpi = new Dictionary<Guid, List<ScoredKpi>>();
        foreach (var leaf in roots.SelectMany(EvaluationProfileTree.ActiveLeaves))
        {
            var kpi = leaf.Kpi!;
            var targetRows = ResolveTargets(targets, subject, kpi.Id);
            var baseMultiplier = baseMultipliers.GetValueOrDefault(kpi.Id, PointMath.Effective(kpi));
            if (kpi.AggregationType == KpiAggregationType.Balance)
            {
                var target = targetRows.Where(t => t.EffectiveFrom <= closingDate && (t.EffectiveTo == null || t.EffectiveTo >= closingDate))
                    .OrderByDescending(t => t.EffectiveFrom).ThenByDescending(t => t.Version).FirstOrDefault();
                var value = balances.FirstOrDefault(s => s.KpiDefinitionId == kpi.Id)?.BalanceValue;
                segmentsByKpi[kpi.Id] = [ScoreSegment(leaf, kpi,
                    target is null ? null : (target, 1m, leaf.Item.WeightPercent), [], baseMultiplier, value)];
                continue;
            }

            var kpiProgress = progress.Where(row => row.KpiDefinitionId == kpi.Id).ToList();
            segmentsByKpi[kpi.Id] = ScoreKpi(leaf, kpi, targetRows, kpiProgress, period, baseMultiplier);
        }

        // Each segment's score is a rate against its own target. Weight it by its share of the full leaf.
        decimal? AggregateKpiScore(ProfileNode leaf)
        {
            var segments = segmentsByKpi[leaf.Item.KpiDefinitionId!.Value];
            if (!segments.Any(s => s.ComponentScore.HasValue))
            {
                return null;
            }

            return leaf.Item.WeightPercent == 0m
                ? 0m
                : segments.Sum(s => (s.ComponentScore ?? 0m) * s.ItemWeightPercent) / leaf.Item.WeightPercent;
        }

        var groups = new List<ScoredGroup>();
        foreach (var root in roots)
        {
            var isQualitative = EvaluationProfileTree.IsQualitative(root);
            QualitativeScoreInputDto? qualitative = null;
            decimal? score;
            if (isQualitative)
            {
                // A group the reviewer has not scored yet counts as 0, never as a full score (awaiting BA confirmation).
                subject.QualitativeScores.TryGetValue(root.Item.Id, out qualitative);
                score = RoundScore(qualitative?.Score ?? 0m);
            }
            else
            {
                score = ScoreNode(root, leaf => leaf.Kpi is { Status: KpiStatus.Active }
                    ? AggregateKpiScore(leaf)
                    : null);
            }

            var shares = EvaluationProfileTree.LeafShares(root);
            var kpis = EvaluationProfileTree.ActiveLeaves(root)
                .SelectMany(leaf =>
                {
                    var kpiId = leaf.Item.KpiDefinitionId!.Value;
                    var share = shares.GetValueOrDefault(kpiId);
                    return segmentsByKpi[kpiId].Select(segment =>
                    {
                        // The segment's share of the root follows the same day-fraction the segment's weight does.
                        var fraction = leaf.Item.WeightPercent > 0m ? segment.ItemWeightPercent / leaf.Item.WeightPercent : 1m;
                        return segment with { SharePercent = share * fraction };
                    });
                })
                .ToList();

            groups.Add(new ScoredGroup(
                root.Item.Id,
                EvaluationProfileTree.NodeName(root),
                EvaluationProfileTree.CatalogGroupCode(root),
                root.Item.WeightPercent,
                isQualitative,
                qualitative?.Score,
                qualitative?.Notes,
                score,
                kpis));
        }

        var weighted = RoundScore(formula.CalculateTotal(
            groups.Select(g => new GroupScoreEntry(g.EvaluationProfileItemId, g.WeightPercent, g.Score)).ToList()));
        var penalty = risks.Sum(r => EvaluationService.RiskPenalty(r, parameters?.Value));
        decimal? total = weighted.HasValue
            ? RoundScore(Math.Max(0m, weighted.Value - penalty))
            : null;

        var quantitative = RoundScore(EvaluationProfileTree.WeightedMean(
            groups.Where(g => !g.IsQualitative).Select(g => (g.WeightPercent, g.Score))));

        return new PerformanceScoreResult(subject.EmployeeId, groups, weighted, risks, penalty, total, quantitative);
    }

    /// <summary>
    /// Scores a node of the profile tree: a KPI leaf through <paramref name="leafScore"/> and
    /// <see cref="EvaluationProfileTree.ScoredLeaf"/> (an active KPI that cannot be scored counts as 0), a group through
    /// the formula from its children weighted among siblings. Only an inactive KPI is left out and the others normalised.
    /// </summary>
    private decimal? ScoreNode(ProfileNode node, Func<ProfileNode, decimal?> leafScore)
    {
        if (node.IsLeaf)
        {
            return EvaluationProfileTree.ScoredLeaf(node, leafScore(node));
        }

        var parts = node.Children
            .Select(child => new GroupScorePart(child.Item.WeightPercent, ScoreNode(child, leafScore)))
            .ToList();

        return RoundScore(formula.CalculateGroup(new GroupScoreInput(
            node.Item.Id,
            EvaluationProfileTree.NodeName(node),
            node.Item.WeightPercent,
            parts)));
    }

    /// <summary>
    /// One <see cref="ScoredKpi"/> per version of the KPI's target in effect during <paramref name="period"/> (BR-15
    /// segments), ordered by effective date. A version's target value and the leaf's weight are prorated to the
    /// fraction of the period it covers; its actual is aggregated only from the progress whose
    /// <see cref="ProgressRow.ProgressDate"/> falls within that version's window. The next version owns its first day
    /// when effective dates overlap. Matching by date rather than by
    /// the exact <see cref="ProgressRow.TargetAssignmentId"/> it was recorded against also keeps counting progress
    /// attached to an older carrier row (e.g. after a plain reallocation) towards whichever segment covers its date.
    /// No target at all still yields one row (actual only, no score), as before BR-15.
    /// </summary>
    private List<ScoredKpi> ScoreKpi(ProfileNode leaf, KpiDefinition kpi, List<TargetRow> targetRows, List<ProgressRow> rows, EvaluationPeriod period, decimal baseMultiplier)
    {
        if (targetRows.Count == 0)
        {
            return [ScoreSegment(leaf, kpi, null, rows, baseMultiplier)];
        }

        var periodStart = period.StartDate.DayNumber;
        var periodDays = period.EndDate.DayNumber - periodStart + 1;
        var ordered = targetRows.OrderBy(t => t.EffectiveFrom).ThenBy(t => t.Version).ToArray();
        var segments = new List<ScoredKpi>();
        for (var i = 0; i < ordered.Length; i++)
        {
            var target = ordered[i];
            var nextStart = i + 1 < ordered.Length ? ordered[i + 1].EffectiveFrom : (DateOnly?)null;
            var (start, endExclusive) = SegmentWindow(target, nextStart, period);
            if (endExclusive <= start)
            {
                continue;
            }

            var segmentRows = rows.Where(r => r.ProgressDate.DayNumber >= start && r.ProgressDate.DayNumber < endExclusive).ToList();
            var startOffset = start - periodStart;
            var endOffset = endExclusive - periodStart;
            // Use differences of cumulative fractions and weights so adjacent windows add up exactly.
            var fraction = (decimal)endOffset / periodDays - (decimal)startOffset / periodDays;
            var weight = leaf.Item.WeightPercent;
            var segmentWeight = weight * endOffset / periodDays - weight * startOffset / periodDays;
            segments.Add(ScoreSegment(leaf, kpi, (target, fraction, segmentWeight), segmentRows, baseMultiplier));
        }

        return segments.Count > 0 ? segments : [ScoreSegment(leaf, kpi, null, rows, baseMultiplier)];
    }

    /// <summary>The half-open scoring window expressed in day numbers.</summary>
    private static (int Start, int EndExclusive) SegmentWindow(TargetRow target, DateOnly? nextStart, EvaluationPeriod period)
    {
        var start = Math.Max(target.EffectiveFrom.DayNumber, period.StartDate.DayNumber);
        var endExclusive = Math.Min((target.EffectiveTo ?? period.EndDate).DayNumber, period.EndDate.DayNumber) + 1;
        return (start, Math.Min(endExclusive, nextStart?.DayNumber ?? endExclusive));
    }

    private ScoredKpi ScoreSegment(ProfileNode leaf, KpiDefinition kpi, (TargetRow Target, decimal Fraction, decimal Weight)? segment,
        List<ProgressRow> rows, decimal baseMultiplier, decimal? balance = null)
    {
        var actual = balance.HasValue ? new ActualAggregate(balance.Value, null) : Aggregate(kpi.AggregationType, rows);

        // The product multiplier (BR-48) converts the real amount to points only here; other aggregations score the real actual.
        var weightedActual = actual is not null && kpi.AggregationType == KpiAggregationType.Sum
            ? rows.Sum(r => r.WeightedValue)
            : actual?.Value;
        // Rounded to the column's own precision (numeric(18,4)): a day-fraction multiplication otherwise leaves
        // decimal residue (e.g. 310m * 15m / 31m) that a single-segment target (fraction == 1) never had.
        var targetValue = segment is { } s ? Math.Round(s.Target.TargetValue * s.Fraction, 4, MidpointRounding.ToEven) : (decimal?)null;
        var resolvedActual = RoundScore(
            PerformanceScoreFormula.ResolveActual(kpi.AggregationType, kpi.Unit, actual?.Value, actual?.Denominator));
        var standardPoints = kpi.StandardPoints ?? (parameters?.Value ?? new SystemParametersOptions()).EvalStandardKpiPoints;
        // The baseline in points uses the multiplier the results were actually recorded with (their average), so a
        // conversion changed mid-period or several work types with different multipliers cannot skew the ratio.
        var scoringMultiplier = kpi.AggregationType == KpiAggregationType.Sum && actual is { Value: > 0m } && weightedActual.HasValue
            ? weightedActual.Value / actual.Value
            : baseMultiplier;
        var score = actual is not null
            ? RoundScore(formula.CalculateKpi(new KpiScoreInput(
                kpi.Id,
                kpi.Code,
                kpi.Unit,
                kpi.Direction,
                kpi.AggregationType,
                kpi.MaxAchievementPercent,
                targetValue,
                weightedActual!.Value,
                actual.Denominator,
                kpi.BaselineValue,
                actual.Value,
                scoringMultiplier,
                kpi.AllowIncentive,
                standardPoints)))
            : null;

        // The KPI is identified through its progress; the latest row anchors the aggregate.
        var anchor = rows
            .OrderByDescending(r => r.ProgressDate)
            .ThenByDescending(r => r.ProgressId)
            .FirstOrDefault();
        var weightShare = segment?.Weight ?? leaf.Item.WeightPercent;

        return new ScoredKpi(
            kpi.Id,
            kpi.Code,
            kpi.Name,
            kpi.Unit,
            weightShare,
            0m,
            segment?.Target.Id,
            targetValue,
            segment?.Target.Version,
            actual?.Value,
            weightedActual,
            actual?.Denominator,
            anchor?.ProgressId,
            score?.AchievementPercentRaw,
            score?.AchievementPercentCapped,
            score?.ComponentScore,
            resolvedActual,
            score?.IsBaselineMet ?? false,
            score?.IsIncentiveEligible ?? false,
            score?.CapPoints,
            score?.BaselinePoints);
    }

    private async Task<Dictionary<Guid, decimal>> LoadBaseMultipliersAsync(
        List<Guid> kpiIds,
        EvaluationPeriod period,
        CancellationToken cancellationToken)
    {
        if (kpiIds.Count == 0)
        {
            return [];
        }

        var rows = await db.WorkTypeKpis.AsNoTracking()
            .Where(wtk => kpiIds.Contains(wtk.KpiDefinitionId)
                && wtk.EffectiveFrom <= period.EndDate
                && (wtk.EffectiveTo == null || wtk.EffectiveTo >= period.StartDate)
                && wtk.Multiplier > 0m)
            .Select(wtk => new { wtk.KpiDefinitionId, wtk.KpiDefinition.PointsPerUnit, wtk.KpiDefinition.UnitSize, wtk.Multiplier })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.KpiDefinitionId)
            .ToDictionary(g => g.Key, g => g.Min(r => PointMath.Effective(r.PointsPerUnit, r.UnitSize, r.Multiplier)));
    }

    // ----- Data (one query per table for all subjects) --------------------------------------

    /// <summary>Every version of a target in effect at some point in the period: ACTIVE, and SUPERSEDED versions that
    /// carry a real BR-15 effective-dated window (<c>EffectiveTo != null</c>). A SUPERSEDED row with no
    /// <c>EffectiveTo</c> was replaced before BR-15 (or by a plain reallocation) and is not a scoring segment.</summary>
    private async Task<List<TargetRow>> LoadTargetsAsync(
        EvaluationPeriod period,
        List<Guid> employeeIds,
        List<Guid> departmentIds,
        List<Guid> kpiIds,
        CancellationToken cancellationToken) =>
        await db.TargetAssignments.AsNoTracking()
            .Where(t => t.EvaluationPeriodId == period.Id
                && kpiIds.Contains(t.KpiDefinitionId)
                && ((t.EmployeeId != null && employeeIds.Contains(t.EmployeeId.Value))
                    || (t.EmployeeId == null && t.DepartmentId != null && departmentIds.Contains(t.DepartmentId.Value)))
                && (t.Status == TargetAssignmentStatus.Active
                    || (t.Status == TargetAssignmentStatus.Superseded && t.EffectiveTo != null)))
            .Select(t => new TargetRow(t.Id, t.KpiDefinitionId, t.EmployeeId, t.DepartmentId, t.Version, t.TargetValue, t.EffectiveFrom, t.EffectiveTo))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Valid progress recorded against each employee's own targets within the period. Progress rows are written when
    /// results are verified, so scoring only reads them.
    /// </summary>
    private async Task<List<ProgressRow>> LoadProgressAsync(
        EvaluationPeriod period,
        List<Guid> employeeIds,
        CancellationToken cancellationToken)
    {
        var rows = await db.ActualProgresses.AsNoTracking()
            .Where(a => a.TargetAssignment.EmployeeId != null
                && employeeIds.Contains(a.TargetAssignment.EmployeeId.Value)
                && a.Status == ActualProgressStatus.Valid
                && a.ProgressDate >= period.StartDate
                && a.ProgressDate <= period.EndDate)
            .Select(a => new
            {
                a.Id,
                EmployeeId = a.TargetAssignment.EmployeeId!.Value,
                a.TargetAssignment.KpiDefinitionId,
                a.TargetAssignmentId,
                a.ProgressDate,
                a.Value,
                a.Denominator,
            })
            .ToListAsync(cancellationToken);

        // Points = the real amount of each verified result times the multiplier it was approved with.
        var progressIds = rows.Select(r => r.Id).ToList();
        var weightedByProgress = (await db.WorkResultItems.AsNoTracking()
                .Where(i => progressIds.Contains(i.ActualProgressId)
                    && i.VerifiedWorkResult.Status == VerifiedResultStatus.Valid)
                .Select(i => new { i.ActualProgressId, i.Value })
                .ToListAsync(cancellationToken))
            .GroupBy(i => i.ActualProgressId)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.Value));

        return rows
            .Select(r => new ProgressRow(
                r.Id,
                r.EmployeeId,
                r.KpiDefinitionId,
                r.TargetAssignmentId,
                r.ProgressDate,
                r.Value,
                weightedByProgress.GetValueOrDefault(r.Id, r.Value),
                r.Denominator))
            .ToList();
    }

    /// <summary>Risk events that happened inside the period and were not dismissed.</summary>
    private async Task<List<RiskEvent>> LoadRiskEventsAsync(
        EvaluationPeriod period,
        List<Guid> employeeIds,
        CancellationToken cancellationToken)
    {
        var periodStart = period.StartDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var periodEnd = period.EndDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);

        return await db.RiskEvents.AsNoTracking()
            .Where(re => employeeIds.Contains(re.EmployeeId)
                && re.OccurredAt >= periodStart
                && re.OccurredAt <= periodEnd
                && re.Status != RiskEventStatus.Dismissed)
            .ToListAsync(cancellationToken);
    }

    // ----- Targets & aggregation ------------------------------------------------------------

    /// <summary>
    /// Employee-level targets win over department-level ones; every version at the winning level is returned as a
    /// segment, except the still-open (ACTIVE, <c>EffectiveTo == null</c>) row: the database allows only one such row
    /// per KPI/period/owner, so more than one here is bad data, and the highest version wins (same precedence as
    /// before BR-15) rather than becoming two overlapping segments.
    /// </summary>
    private static List<TargetRow> ResolveTargets(List<TargetRow> targets, PerformanceScoreSubject subject, Guid kpiId)
    {
        var candidates = targets
            .Where(t => t.KpiDefinitionId == kpiId
                && (t.EmployeeId == subject.EmployeeId
                    || (t.EmployeeId is null && t.DepartmentId == subject.DepartmentId)))
            .ToList();
        var employeeLevel = candidates.Where(t => t.EmployeeId.HasValue).ToList();
        var winners = employeeLevel.Count > 0 ? employeeLevel : candidates;

        var closedSegments = winners.Where(t => t.EffectiveTo is not null).ToList();
        var openEnded = winners.Where(t => t.EffectiveTo is null).ToList();
        if (openEnded.Count > 1)
        {
            openEnded = [openEnded.OrderByDescending(t => t.Version).First()];
        }

        return [.. closedSegments, .. openEnded];
    }

    private static ActualAggregate? Aggregate(KpiAggregationType type, List<ProgressRow> rows)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        switch (type)
        {
            case KpiAggregationType.Sum:
                return new ActualAggregate(rows.Sum(r => r.Value), null);
            case KpiAggregationType.Avg:
                // A day row stores the sum of its entries and their count; a row without a count is one entry.
                var entryCount = rows.Sum(r => r.Denominator ?? 1m);
                return entryCount > 0m
                    ? new ActualAggregate(Math.Round(rows.Sum(r => r.Value) / entryCount, ScoreDecimals, MidpointRounding.ToEven), null)
                    : null;
            case KpiAggregationType.Ratio:
                var denominator = rows.Sum(r => r.Denominator ?? 0m);
                return denominator > 0m ? new ActualAggregate(rows.Sum(r => r.Value), denominator) : null;
            default:
                return null;
        }
    }

    // ----- Scores ---------------------------------------------------------------------------

    private static decimal? RoundScore(decimal? value) =>
        value.HasValue ? Math.Round(value.Value, ScoreDecimals, MidpointRounding.ToEven) : null;

    private static KpiScoreResult RoundScore(KpiScoreResult result) => new(
        RoundScore(result.AchievementPercentRaw),
        RoundScore(result.AchievementPercentCapped),
        RoundScore(result.ComponentScore),
        result.IsBaselineMet,
        result.IsIncentiveEligible,
        RoundScore(result.CapPoints),
        RoundScore(result.BaselinePoints));

    // ----- Private shapes -------------------------------------------------------------------

    private sealed record TargetRow(
        Guid Id,
        Guid KpiDefinitionId,
        Guid? EmployeeId,
        Guid? DepartmentId,
        int Version,
        decimal TargetValue,
        DateOnly EffectiveFrom,
        DateOnly? EffectiveTo);

    private sealed record ProgressRow(
        Guid ProgressId,
        Guid EmployeeId,
        Guid KpiDefinitionId,
        Guid TargetAssignmentId,
        DateOnly ProgressDate,
        decimal Value,
        decimal WeightedValue,
        decimal? Denominator);

    private sealed record ActualAggregate(decimal Value, decimal? Denominator);
}
