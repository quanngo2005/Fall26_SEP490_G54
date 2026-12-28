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

        if (subjects.FirstOrDefault(s => !EvaluationProfileSelection.IsUsable(s.Profile, period)) is { } refused)
        {
            throw new ValidationException(
                $"Chưa có hồ sơ đánh giá đã duyệt có hiệu lực trọn kỳ {period.Name} cho vị trí {refused.Profile.JobPosition?.Title ?? refused.Profile.Name}.");
        }

        var roots = subjects.ToDictionary(
            s => s.EmployeeId,
            s => EvaluationProfileTree.Build(s.Profile.EvaluationProfileItems, period.EndDate));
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
        var distinctKpiIds = leaves.Where(leaf => leaf.Kpi is not null && KpiDistinctCustomerReader.Applies(leaf.Kpi))
            .Select(leaf => leaf.Kpi!.Id).ToHashSet();
        var progress = (await LoadProgressAsync(period, employeeIds, distinctKpiIds, cancellationToken))
            .ToLookup(row => row.EmployeeId);
        var needsRatings = leaves.Any(leaf => leaf.Kpi is not null && ServiceRatingKpi.ReadsRatings(leaf.Kpi));
        var ratings = !needsRatings ? [] : await ServiceRatingKpi.ReadDaysAsync(db.ServiceRatings
            .Where(r => employeeIds.Contains(r.EmployeeId) && r.RatingDate >= period.StartDate && r.RatingDate <= period.EndDate), cancellationToken);
        var ratingsByEmployee = ratings.ToLookup(r => r.EmployeeId);
        var sources = await LoadSourcesAsync(period, leaves, departmentIds, cancellationToken);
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
                ratingsByEmployee[subject.EmployeeId],
                risks[subject.EmployeeId].OrderByDescending(r => r.OccurredAt).ToList(),
                period, closingDate, balanceByEmployee[subject.EmployeeId], sources);
        }

        return results;
    }

    private PerformanceScoreResult ScoreSubject(
        PerformanceScoreSubject subject,
        IReadOnlyList<ProfileNode> roots,
        List<TargetRow> targets,
        IReadOnlyDictionary<Guid, decimal> baseMultipliers,
        List<ProgressRow> progress,
        IEnumerable<ServiceRatingDay> ratings,
        List<RiskEvent> risks,
        EvaluationPeriod period,
        DateOnly closingDate,
        IEnumerable<KpiBalanceSnapshot> balances,
        HashSet<(Guid DepartmentId, Guid KpiDefinitionId)> sources)
    {
        // Every version of a KPI in effect during the period is its own segment (BR-15): one ScoredKpi per segment,
        // its weight, and a cumulative (SUM) target, prorated to the days it covers. A KPI with a single segment spanning the whole
        // period (the common case, and every case before BR-15) scores exactly as before.
        var segmentsByKpi = new Dictionary<Guid, List<ScoredKpi>>();
        foreach (var leaf in roots.SelectMany(EvaluationProfileTree.ActiveLeaves))
        {
            var kpi = leaf.Kpi!;
            var targetRows = ResolveTargets(targets, subject, kpi);
            var baseMultiplier = baseMultipliers.GetValueOrDefault(kpi.Id, PointMath.Effective(kpi));
            if (kpi.AggregationType == KpiAggregationType.Balance)
            {
                var target = targetRows.Where(t => t.EffectiveFrom <= closingDate && (t.EffectiveTo == null || t.EffectiveTo >= closingDate))
                    .OrderByDescending(t => t.EffectiveFrom).ThenByDescending(t => t.Version).FirstOrDefault();
                var value = balances.FirstOrDefault(s => s.KpiDefinitionId == kpi.Id)?.BalanceValue;
                segmentsByKpi[kpi.Id] = [ScoreSegment(leaf, kpi,
                    target is null ? null : (target, 1m, leaf.Item.WeightPercent), [], baseMultiplier, hasSource: false, value)];
                continue;
            }

            // KPI-CALC P3D-08: ratings replace the ledger rows of a rating KPI, with or without a target.
            var kpiProgress = ServiceRatingKpi.ReadsRatings(kpi)
                ? ratings.Select(r => new ProgressRow(null, r.EmployeeId, kpi.Id, null, r.Date, r.ValueOf(kpi), r.ValueOf(kpi), r.ValueOf(kpi), r.Count)).ToList()
                : progress.Where(row => row.KpiDefinitionId == kpi.Id).ToList();
            segmentsByKpi[kpi.Id] = ScoreKpi(leaf, kpi, targetRows, kpiProgress, period, baseMultiplier,
                sources.Contains((subject.DepartmentId, kpi.Id)));
        }

        // Each segment's score is a rate against its own target. Weight it by its share of the full leaf; a segment that is
        // validly N/A leaves its days to the others.
        GroupScorePart ScoreLeaf(ProfileNode leaf)
        {
            var segments = segmentsByKpi[leaf.Item.KpiDefinitionId!.Value];
            var scored = segments.Where(s => s.ComponentScore.HasValue).ToList();
            var weight = leaf.Item.WeightPercent - segments.Where(IsNotApplicable).Sum(s => s.ItemWeightPercent);
            var isMissing = segments.Any(s => s.Status is KpiScoreStatus.MissingTarget or KpiScoreStatus.MissingSource);
            return new GroupScorePart(
                leaf.Item.WeightPercent,
                isMissing || scored.Count == 0 || weight <= 0m ? null : scored.Sum(s => s.ComponentScore!.Value * s.ItemWeightPercent) / weight,
                isMissing);
        }

        var groups = new List<ScoredGroup>();
        var blockers = new List<ScoreBlockerDto>();
        foreach (var root in roots)
        {
            var isQualitative = EvaluationProfileTree.IsQualitative(root);
            QualitativeScoreInputDto? qualitative = null;
            decimal? score;
            if (isQualitative)
            {
                subject.QualitativeScores.TryGetValue(root.Item.Id, out qualitative);
                score = RoundScore(qualitative?.Score);
            }
            else
            {
                score = ScoreNode(root, ScoreLeaf).Score;
            }

            var shares = EvaluationProfileTree.LeafShares(root);
            var appliedShares = EvaluationProfileTree.LeafShares(root, segmentsByKpi.Where(s => s.Value.All(IsNotApplicable)).Select(s => s.Key).ToHashSet());
            var kpis = EvaluationProfileTree.ActiveLeaves(root)
                .SelectMany(leaf =>
                {
                    var kpiId = leaf.Item.KpiDefinitionId!.Value;
                    return segmentsByKpi[kpiId].Select(segment =>
                    {
                        // The segment's share of the root follows the same day-fraction the segment's weight does.
                        var fraction = leaf.Item.WeightPercent > 0m ? segment.ItemWeightPercent / leaf.Item.WeightPercent : 1m;
                        return segment with
                        {
                            SharePercent = shares.GetValueOrDefault(kpiId) * fraction,
                            AppliedSharePercent = appliedShares.GetValueOrDefault(kpiId) * fraction,
                        };
                    });
                })
                .ToList();

            var name = EvaluationProfileTree.NodeName(root);
            groups.Add(new ScoredGroup(
                root.Item.Id,
                name,
                EvaluationProfileTree.CatalogGroupCode(root),
                root.Item.WeightPercent,
                isQualitative,
                qualitative?.Score,
                qualitative?.Notes,
                score,
                kpis));

            var blocking = kpis.Where(k => k.BlocksTotal)
                .Select(k => new ScoreBlockerDto(k.Status.ToEnumString(), name, k.Code, k.Name)).Distinct().ToList();
            blockers.AddRange(blocking);
            if (blocking.Count == 0 && !score.HasValue && root.Item.WeightPercent > 0m)
            {
                blockers.Add(new ScoreBlockerDto(isQualitative ? ScoreBlockerDto.GroupNotScored : ScoreBlockerDto.GroupNotApplicable, name, null, null));
            }
        }

        // P5D-04: the groups that can be scored keep their score, the total waits until every group has one.
        var weighted = blockers.Count > 0 ? null : RoundScore(formula.CalculateTotal(
            groups.Select(g => new GroupScoreEntry(g.EvaluationProfileItemId, g.WeightPercent, g.Score)).ToList()));
        var penalty = risks.Sum(r => EvaluationService.RiskPenalty(r, parameters?.Value));
        decimal? total = weighted.HasValue
            ? RoundScore(Math.Max(0m, weighted.Value - penalty))
            : null;

        var quantitativeGroups = groups.Where(g => !g.IsQualitative).ToList();
        var quantitative = quantitativeGroups.Any(g => !g.Score.HasValue || g.Kpis.Any(k => k.BlocksTotal))
            ? null
            : RoundScore(EvaluationProfileTree.WeightedMean(quantitativeGroups.Select(g => (g.WeightPercent, g.Score))));

        return new PerformanceScoreResult(subject.EmployeeId, groups, weighted, risks, penalty, total, quantitative) { Blockers = blockers };
    }

    private static bool IsNotApplicable(ScoredKpi kpi) => kpi.Status is KpiScoreStatus.NotApplicable or KpiScoreStatus.NoSample;

    /// <summary>
    /// Scores a node of the profile tree: a KPI leaf through <paramref name="leafScore"/>, a group through the formula from
    /// its children weighted among siblings. An inactive or validly N/A KPI is left out and the others normalised; a KPI
    /// without its target or source leaves every group above it without a score.
    /// </summary>
    private GroupScorePart ScoreNode(ProfileNode node, Func<ProfileNode, GroupScorePart> leafScore)
    {
        var weight = node.Item.WeightPercent;
        if (node.IsLeaf)
        {
            return node.Counts ? leafScore(node) : new GroupScorePart(weight, null);
        }

        var parts = node.Children.Select(child => ScoreNode(child, leafScore)).ToList();
        var score = RoundScore(formula.CalculateGroup(new GroupScoreInput(
            node.Item.Id, EvaluationProfileTree.NodeName(node), weight, parts)));
        return new GroupScorePart(weight, score, parts.Any(p => p.IsMissing && p.WeightPercent > 0m));
    }

    /// <summary>
    /// One <see cref="ScoredKpi"/> per version of the KPI's target in effect during <paramref name="period"/> (BR-15
    /// segments), ordered by effective date. The leaf's weight is prorated to the fraction of the period a version
    /// covers, and so is a cumulative (SUM) target; a rate or an average keeps its threshold. Its actual is aggregated only from the progress whose
    /// <see cref="ProgressRow.ProgressDate"/> falls within that version's window. The next version owns its first day
    /// when effective dates overlap. Matching by date rather than by
    /// the exact <see cref="ProgressRow.TargetAssignmentId"/> it was recorded against also keeps counting progress
    /// attached to an older carrier row (e.g. after a plain reallocation) towards whichever segment covers its date.
    /// No target at all still yields one row (actual only, no score), as before BR-15.
    /// </summary>
    private List<ScoredKpi> ScoreKpi(ProfileNode leaf, KpiDefinition kpi, List<TargetRow> targetRows, List<ProgressRow> rows,
        EvaluationPeriod period, decimal baseMultiplier, bool branchHasSource)
    {
        // Rows in one segment also prove the source for the others.
        var hasSource = branchHasSource || rows.Count > 0;
        if (targetRows.Count == 0)
        {
            return [ScoreSegment(leaf, kpi, null, rows, baseMultiplier, hasSource, periodClosed: period.Status == PeriodStatus.Closed)];
        }

        var periodStart = period.StartDate.DayNumber;
        var periodDays = period.EndDate.DayNumber - periodStart + 1;
        var ordered = targetRows.OrderBy(t => t.EffectiveFrom).ThenBy(t => t.Version).ToArray();
        var segments = new List<ScoredKpi>();
        // EX06B: a customer counts once per evaluation period, in the segment holding its earliest business date.
        var firstSeen = KpiDistinctCustomerReader.Applies(kpi)
            ? rows.Where(r => r.Cifs is not null)
                .SelectMany(r => r.Cifs!.Items.Where(c => c.RawValue > 0m).Select(c => (c.Cif, Day: r.ProgressDate.DayNumber)))
                .GroupBy(x => x.Cif, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Min(x => x.Day), StringComparer.Ordinal)
            : null;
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
            if (firstSeen is not null)
            {
                segmentRows = segmentRows.Select(r => r.Cifs is null ? r : r with
                {
                    Cifs = r.Cifs with
                    {
                        Items = r.Cifs.Items.Where(c => firstSeen.TryGetValue(c.Cif, out var day) && day >= start && day < endExclusive).ToList(),
                    },
                }).ToList();
            }

            var startOffset = start - periodStart;
            var endOffset = endExclusive - periodStart;
            // Use differences of cumulative fractions and weights so adjacent windows add up exactly.
            var fraction = (decimal)endOffset / periodDays - (decimal)startOffset / periodDays;
            var weight = leaf.Item.WeightPercent;
            var segmentWeight = weight * endOffset / periodDays - weight * startOffset / periodDays;
            segments.Add(ScoreSegment(leaf, kpi, (target, fraction, segmentWeight), segmentRows, baseMultiplier, hasSource, periodClosed: period.Status == PeriodStatus.Closed));
        }

        return segments.Count > 0 ? segments : [ScoreSegment(leaf, kpi, null, rows, baseMultiplier, hasSource, periodClosed: period.Status == PeriodStatus.Closed)];
    }

    /// <summary>The half-open scoring window expressed in day numbers.</summary>
    private static (int Start, int EndExclusive) SegmentWindow(TargetRow target, DateOnly? nextStart, EvaluationPeriod period)
    {
        var start = Math.Max(target.EffectiveFrom.DayNumber, period.StartDate.DayNumber);
        var endExclusive = Math.Min((target.EffectiveTo ?? period.EndDate).DayNumber, period.EndDate.DayNumber) + 1;
        return (start, Math.Min(endExclusive, nextStart?.DayNumber ?? endExclusive));
    }

    private ScoredKpi ScoreSegment(ProfileNode leaf, KpiDefinition kpi, (TargetRow Target, decimal Fraction, decimal Weight)? segment,
        List<ProgressRow> rows, decimal baseMultiplier, bool hasSource, decimal? balance = null, bool periodClosed = false)
    {
        var (actual, status) = balance.HasValue
            ? (new ActualAggregate(balance.Value, null), KpiScoreStatus.Scored)
            : ResolveActual(kpi.AggregationType, rows, hasSource);

        // The product multiplier (BR-48) converts the real amount to points only here; other aggregations score the real
        // actual. An amount without a recorded multiplier counts at the base one.
        decimal Points() => rows.Sum(r => r.RecordedPoints + (r.Value - r.RecordedAmount) * baseMultiplier);
        var weightedActual = actual is not null && kpi.AggregationType == KpiAggregationType.Sum
            ? Points()
            : actual?.Value;

        // EX06B: only the Actual changes, to the number of distinct customers in this segment. Points keep the average
        // multiplier the results were recorded with, so the score formula and its multiplier are untouched.
        if (!balance.HasValue && rows.Count > 0 && KpiDistinctCustomerReader.Applies(kpi))
        {
            var distinct = KpiDistinctCustomerReader.Count(
                rows.Select(r => new DistinctProgressRow(r.ProgressId!.Value, r.EmployeeId, r.Value)).ToList(),
                rows.Where(r => r.Cifs is not null).ToDictionary(r => r.ProgressId!.Value, r => r.Cifs!), periodClosed);
            if (!distinct.Legacy)
            {
                var recorded = rows.Sum(r => r.Value);
                actual = distinct.Actual.Actual is { } customers ? new ActualAggregate(customers, null) : null;
                status = actual is null ? KpiScoreStatus.MissingSource : status;
                weightedActual = actual is null ? null
                    : recorded > 0m ? actual.Value * Points() / recorded : actual.Value;
            }
        }
        // Rounded to the column's own precision (numeric(18,4)): a day-fraction multiplication otherwise leaves
        // decimal residue (e.g. 310m * 15m / 31m) that a single-segment target (fraction == 1) never had.
        var targetValue = segment is { } s
            ? Math.Round(s.Target.TargetValue * (kpi.AggregationType == KpiAggregationType.Sum ? s.Fraction : 1m), 4, MidpointRounding.ToEven)
            : (decimal?)null;
        var resolvedActual = RoundScore(
            PerformanceScoreFormula.ResolveActual(kpi.AggregationType, kpi.Unit, actual?.Value, actual?.Denominator));
        var standardPoints = kpi.StandardPoints ?? (parameters?.Value ?? new SystemParametersOptions()).EvalStandardKpiPoints;
        // P5X-02: a target of 0 is N/A whatever the source says; no target at all is a gap, not N/A.
        if (targetValue is null && kpi.BaselineValue is null)
        {
            status = KpiScoreStatus.MissingTarget;
        }
        else if (targetValue <= 0m && kpi.Direction != KpiDirection.LowerBetter)
        {
            status = KpiScoreStatus.NotApplicable;
        }

        // P5X-06: the plan is worth the approved base multiplier, each result the multiplier recorded with it.
        var score = status is KpiScoreStatus.Scored or KpiScoreStatus.Partial
            ? RoundScore(formula.CalculateKpi(new KpiScoreInput(
                kpi.Id,
                kpi.Code,
                kpi.Unit,
                kpi.Direction,
                kpi.AggregationType,
                kpi.MaxAchievementPercent,
                targetValue,
                weightedActual!.Value,
                actual!.Denominator,
                kpi.BaselineValue,
                actual.Value,
                baseMultiplier,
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
            score?.BaselinePoints,
            status);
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
            .Select(wtk => new { wtk.KpiDefinitionId, wtk.EffectiveFrom, wtk.KpiDefinition.PointsPerUnit, wtk.KpiDefinition.UnitSize, wtk.Multiplier })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.KpiDefinitionId)
            .ToDictionary(g => g.Key, g =>
            {
                // The rate in force on the first day; a KPI first mapped during the period uses its earliest rate.
                var from = g.Any(r => r.EffectiveFrom <= period.StartDate) ? period.StartDate : g.Min(r => r.EffectiveFrom);
                return g.Where(r => r.EffectiveFrom <= from).Min(r => PointMath.Effective(r.PointsPerUnit, r.UnitSize, r.Multiplier));
            });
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
            .Select(t => new TargetRow(t.Id, t.KpiDefinitionId, t.EmployeeId, t.DepartmentId, t.ParentAssignmentId, t.Version, t.TargetValue, t.EffectiveFrom, t.EffectiveTo, t.CreatedAt))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Valid progress recorded against each employee's own targets within the period. Progress rows are written when
    /// results are verified, so scoring only reads them.
    /// </summary>
    private async Task<List<ProgressRow>> LoadProgressAsync(
        EvaluationPeriod period,
        List<Guid> employeeIds,
        HashSet<Guid> distinctKpiIds,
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
        var recordedByProgress = (await db.WorkResultItems.AsNoTracking()
                .Where(i => progressIds.Contains(i.ActualProgressId)
                    && i.VerifiedWorkResult.Status == VerifiedResultStatus.Valid)
                .Select(i => new { i.ActualProgressId, i.RawValue, i.Value })
                .ToListAsync(cancellationToken))
            .GroupBy(i => i.ActualProgressId)
            .ToDictionary(g => g.Key, g => (Amount: g.Sum(i => i.RawValue), Points: g.Sum(i => i.Value)));
        // EX06B: the CIFs behind eBank / Auto Saving rows, so each segment counts distinct customers.
        var cifs = await KpiDistinctCustomerReader.LoadAsync(db.WorkResultItems, rows.Where(r => distinctKpiIds.Contains(r.KpiDefinitionId))
            .Select(r => new DistinctProgressRow(r.Id, r.EmployeeId, r.Value)).ToList(), cancellationToken);

        return rows
            .Select(r => new ProgressRow(
                r.Id,
                r.EmployeeId,
                r.KpiDefinitionId,
                r.TargetAssignmentId,
                r.ProgressDate,
                r.Value,
                recordedByProgress.GetValueOrDefault(r.Id).Amount,
                recordedByProgress.GetValueOrDefault(r.Id).Points,
                r.Denominator)
            { Cifs = cifs.GetValueOrDefault(r.Id) })
            .ToList();
    }

    /// <summary>
    /// The (department, KPI) pairs whose branch has at least one result of the KPI in the period. The database holds no
    /// "import complete" mark, so this is the evidence that an employee without a row really has none (P5X-03).
    /// </summary>
    private async Task<HashSet<(Guid DepartmentId, Guid KpiDefinitionId)>> LoadSourcesAsync(
        EvaluationPeriod period, ProfileNode[] leaves, List<Guid> departmentIds, CancellationToken cancellationToken)
    {
        var kpis = leaves.Select(leaf => leaf.Kpi!).Where(k => k.AggregationType != KpiAggregationType.Balance).DistinctBy(k => k.Id).ToList();
        if (kpis.Count == 0)
        {
            return [];
        }

        var rated = kpis.Where(ServiceRatingKpi.ReadsRatings).Select(k => k.Id).ToHashSet();
        var kpiIds = kpis.Select(k => k.Id).Where(id => !rated.Contains(id)).ToList();
        var recorded = await db.ActualProgresses.AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid
                && a.ProgressDate >= period.StartDate
                && a.ProgressDate <= period.EndDate
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId))
            .Select(a => new
            {
                a.TargetAssignment.KpiDefinitionId,
                DepartmentId = a.TargetAssignment.Employee != null ? a.TargetAssignment.Employee.DepartmentId : a.TargetAssignment.DepartmentId,
            })
            .Distinct()
            .ToListAsync(cancellationToken);
        var ratedDepartments = rated.Count == 0 ? [] : await db.ServiceRatings.AsNoTracking()
            .Where(r => r.RatingDate >= period.StartDate && r.RatingDate <= period.EndDate)
            .Select(r => r.Employee.DepartmentId).Distinct().ToListAsync(cancellationToken);

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments, cancellationToken);
        Guid Branch(Guid id) => hierarchy.Nodes.ContainsKey(id) ? hierarchy.BranchRoot(id) : id;
        var found = recorded.Where(r => r.DepartmentId.HasValue).Select(r => (Branch: Branch(r.DepartmentId!.Value), r.KpiDefinitionId))
            .Concat(ratedDepartments.SelectMany(d => rated.Select(k => (Branch: Branch(d), KpiDefinitionId: k))))
            .ToHashSet();
        return departmentIds.SelectMany(d => kpis.Where(k => found.Contains((Branch(d), k.Id))).Select(k => (d, k.Id))).ToHashSet();
    }

    /// <summary>The risk events that count in the period (<see cref="RiskEventRules"/>).</summary>
    private async Task<List<RiskEvent>> LoadRiskEventsAsync(
        EvaluationPeriod period,
        List<Guid> employeeIds,
        CancellationToken cancellationToken)
    {
        return await db.RiskEvents.AsNoTracking()
            .Where(re => employeeIds.Contains(re.EmployeeId))
            .Counted()
            .OccurredIn(period)
            .ToListAsync(cancellationToken);
    }

    // ----- Targets & aggregation ------------------------------------------------------------

    /// <summary>
    /// Employee-level targets win over department-level ones; every version at the winning level is returned as a
    /// segment, except the still-open (ACTIVE, <c>EffectiveTo == null</c>) rows: the database allows one per department
    /// target, so two are the parts of someone who changed departments and make one target together
    /// (<see cref="EmployeeTargetRows"/>). More than one under the same parent is bad data, and the highest version wins
    /// (same precedence as before BR-15).
    /// </summary>
    private static List<TargetRow> ResolveTargets(List<TargetRow> targets, PerformanceScoreSubject subject, KpiDefinition kpi)
    {
        var candidates = targets
            .Where(t => t.KpiDefinitionId == kpi.Id
                && (t.EmployeeId == subject.EmployeeId
                    || (t.EmployeeId is null && t.DepartmentId == subject.DepartmentId)))
            .ToList();
        var employeeLevel = candidates.Where(t => t.EmployeeId.HasValue).ToList();
        var winners = employeeLevel.Count > 0 ? employeeLevel : candidates;

        var closedSegments = winners.Where(t => t.EffectiveTo is not null).ToList();
        var openEnded = winners.Where(t => t.EffectiveTo is null).ToList();
        if (openEnded.Count > 1)
        {
            var perDepartment = openEnded.GroupBy(t => t.ParentId).Select(g => g.OrderByDescending(t => t.Version).First()).ToList();
            openEnded =
            [
                perDepartment.MinBy(t => t.EffectiveFrom)! with
                {
                    TargetValue = EmployeeTargetRows.TargetOf(kpi.AggregationType, perDepartment, t => t.TargetValue, t => t.CreatedAt),
                },
            ];
        }

        return [.. closedSegments, .. openEnded];
    }

    /// <summary>The Actual of the rows and whether its source is complete; no row is 0 only for a sum with a proven source.</summary>
    private static (ActualAggregate? Actual, KpiScoreStatus Status) ResolveActual(KpiAggregationType type, List<ProgressRow> rows, bool hasSource)
    {
        var averages = type is KpiAggregationType.Avg or KpiAggregationType.Ratio;
        if (rows.Count == 0)
        {
            return !hasSource ? (null, KpiScoreStatus.MissingSource)
                : type == KpiAggregationType.Sum ? (new ActualAggregate(0m, null), KpiScoreStatus.Scored)
                : (null, averages ? KpiScoreStatus.NoSample : KpiScoreStatus.MissingSource);
        }

        var actual = Aggregate(type, rows);
        var incomplete = type == KpiAggregationType.Ratio && rows.Any(r => r.Denominator is null);
        return (actual, actual is null
            ? averages && !incomplete ? KpiScoreStatus.NoSample : KpiScoreStatus.MissingSource
            : incomplete ? KpiScoreStatus.Partial : KpiScoreStatus.Scored);
    }

    private static ActualAggregate? Aggregate(KpiAggregationType type, List<ProgressRow> rows)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        // KPI-CALC Phase 4D: the shared calculator does the arithmetic; RATIO hands N/D to the score formula, which scales it.
        var result = KpiActualCalculator.Aggregate(type, string.Empty, rows.Select(r => new KpiActualRow(r.Value, r.Denominator)).ToList());
        if (result.Status != KpiActualStatus.Ok)
        {
            return null;
        }

        return type switch
        {
            KpiAggregationType.Sum => new ActualAggregate(result.Actual!.Value, null),
            KpiAggregationType.Avg => new ActualAggregate(Math.Round(result.Actual!.Value, ScoreDecimals, MidpointRounding.ToEven), null),
            _ => new ActualAggregate(result.Numerator!.Value, result.Denominator),
        };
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
        Guid? ParentId,
        int Version,
        decimal TargetValue,
        DateOnly EffectiveFrom,
        DateOnly? EffectiveTo,
        DateTimeOffset CreatedAt);

    private sealed record ProgressRow(
        Guid? ProgressId,
        Guid EmployeeId,
        Guid KpiDefinitionId,
        Guid? TargetAssignmentId,
        DateOnly ProgressDate,
        decimal Value,
        decimal RecordedAmount,
        decimal RecordedPoints,
        decimal? Denominator)
    {
        public ProgressCifs? Cifs { get; init; }
    }

    private sealed record ActualAggregate(decimal Value, decimal? Denominator);
}
