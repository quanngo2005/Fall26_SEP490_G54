using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.Department;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Implementation of target quarter split, allocation, and publish (Phase 2, docs/api/TARGET_ALLOCATION_CONTRACT.md, 2.A).
/// </summary>
public sealed partial class TargetSetupService(
    IUnitOfWork uow, IPermissionService permissions, ITargetChangeLogService changeLog,
    INotifier notifier, IDepartmentService departmentService, ITargetPlanDraftService drafts,
    TimeProvider? time = null) : ITargetSetupService
{
    // 5D item 9: the business date follows the configured clock (Fixed in a demo), never the machine clock alone.
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    private const string AuditEntityName = "BranchYearTargetImport";

    /// <summary>Only the quarters of a SUM KPI add up to the year; see <see cref="KpiSplit"/> for what is shared out at all.</summary>
    private static bool IsPeriodAdditive(KpiAggregationType aggregation) => aggregation == KpiAggregationType.Sum;

    // KPI-CALC Phase 4D: AVG and RATIO come from the shared calculator (rounded to 4); other KPIs keep their sum.
    private static decimal SetupActual(KpiDefinition kpi, IEnumerable<(decimal Value, decimal? Denominator)> rows)
    {
        var list = rows.ToList();
        if (kpi.AggregationType is not (KpiAggregationType.Avg or KpiAggregationType.Ratio))
        {
            return list.Sum(r => r.Value);
        }

        var actual = KpiActualCalculator.Aggregate(kpi.AggregationType, kpi.Unit, list.Select(r => new KpiActualRow(r.Value, r.Denominator)).ToList()).Actual;
        return actual is null ? 0m : Math.Round(actual.Value, 4);
    }

    /// <summary>
    /// A department or employee row with 0 on a SUM KPI where more is better is not assigned that KPI. On a
    /// lower-is-better KPI (risk events, complaints) 0 is a real target and stays.
    /// </summary>
    private static bool IsUnassigned(TargetAssignment row, KpiDefinition kpi) =>
        row.TargetValue == 0 && kpi.AggregationType.IsSplit() && kpi.Direction == KpiDirection.HigherBetter;

    /// <summary>All 4 quarters (in order) are present and match the year: their total when the KPI is split, each value otherwise.</summary>
    private static bool QuartersMatch(KpiAggregationType aggregation, decimal yearValue, List<decimal> quarters) =>
        quarters.Count == 4 && (aggregation.IsSplit() ? aggregation.Total(quarters) == yearValue : quarters.All(q => q == yearValue));

    /// <summary>
    /// A KPI with one level has nothing to split: each branch quarter is the year value. Resets existing branch-quarter rows that
    /// hold another value (e.g. split under the old rule) and adds the missing DRAFT rows, which are returned; the caller saves.
    /// </summary>
    private async Task<List<TargetAssignment>> EnsureFixedQuartersAsync(
        Guid branchId,
        IEnumerable<TargetAssignment> branchYearRows,
        IReadOnlyList<EvaluationPeriod> quarterPeriods,
        CancellationToken cancellationToken)
    {
        var fixedRows = branchYearRows.Where(r => !r.KpiDefinition.AggregationType.IsSplit()).ToList();
        var fixedIds = fixedRows.Select(r => r.Id).ToList();
        var existingRows = await uow.TargetAssignments.Query(false)
            .Where(t => t.SplitDimension == TargetSplitDimension.Period
                && t.ParentAssignmentId != null
                && fixedIds.Contains(t.ParentAssignmentId.Value))
            .ToListAsync(cancellationToken);
        var existing = existingRows.Select(r => (r.ParentAssignmentId!.Value, r.EvaluationPeriodId)).ToHashSet();

        var added = new List<TargetAssignment>();
        var now = DateTimeOffset.UtcNow;
        foreach (var branchYearRow in fixedRows)
        {
            foreach (var row in existingRows.Where(r => r.ParentAssignmentId == branchYearRow.Id && r.TargetValue != branchYearRow.TargetValue))
            {
                row.TargetValue = branchYearRow.TargetValue;
            }

            foreach (var quarter in quarterPeriods.Where(q => !existing.Contains((branchYearRow.Id, q.Id))))
            {
                var row = new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    ParentAssignmentId = branchYearRow.Id,
                    DepartmentId = branchId,
                    KpiDefinitionId = branchYearRow.KpiDefinitionId,
                    EvaluationPeriodId = quarter.Id,
                    TargetValue = branchYearRow.TargetValue,
                    SplitDimension = TargetSplitDimension.Period,
                    Status = TargetAssignmentStatus.Draft,
                    Version = 1,
                    CreatedAt = now,
                    AssignedAt = now,
                    EffectiveFrom = quarter.StartDate
                };
                await uow.TargetAssignments.AddAsync(row, cancellationToken);
                added.Add(row);
            }
        }

        return added;
    }

    /// <summary>
    /// Loads and validates a branch-year target assignment; returns the validated assignment, branch ID, year, year period ID, and year period.
    /// Throws NotFoundException if not found or invalid, or ForbiddenException if user lacks access.
    /// </summary>
    private async Task<(TargetAssignment branchYear, Guid branchId, int year, Guid yearPeriodId, EvaluationPeriod yearPeriod)>
        LoadAndValidateBranchYearAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken)
    {
        var branchYear = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.EvaluationPeriod)
            .Include(t => t.KpiDefinition)
            .FirstOrDefaultAsync(t => t.Id == branchYearId, cancellationToken)
            ?? throw new NotFoundException("Branch-year target not found.");

        // Must be a branch-level (SplitDimension = null), year-period assignment with no parent
        if (branchYear.SplitDimension is not null || branchYear.ParentAssignmentId is not null
            || branchYear.EvaluationPeriod.PeriodType != PeriodType.Year)
        {
            throw new NotFoundException("Invalid branch-year target.");
        }

        if (branchYear.DepartmentId is null)
        {
            throw new NotFoundException("Branch-year target must have a department assigned.");
        }

        // Check department access
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, branchYear.DepartmentId, cancellationToken);

        var branchId = branchYear.DepartmentId.Value;
        var year = branchYear.EvaluationPeriod.StartDate.Year;
        var yearPeriodId = branchYear.EvaluationPeriodId;
        var yearPeriod = branchYear.EvaluationPeriod;

        return (branchYear, branchId, year, yearPeriodId, yearPeriod);
    }

    public async Task<QuarterSplitDto> GetQuartersAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken)
    {
        // 1. Load and validate the branch-year TargetAssignment
        var (branchYear, branchId, year, yearPeriodId, yearPeriod) = await LoadAndValidateBranchYearAsync(branchYearId, userId, cancellationToken);

        // 2. Load all branch-year rows for this branch+year with their KPI definitions (one query)
        var branchYearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition).ThenInclude(k => k.KpiGroup)
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriodId
                && t.ParentAssignmentId == null
                && t.SplitDimension == null)
            .OrderBy(t => t.KpiDefinition.KpiGroup.Code)
            .ThenBy(t => t.KpiDefinition.Code)
            .ToListAsync(cancellationToken);

        var branchYearById = branchYearRows.ToDictionary(r => r.Id);

        // 3. Load the 4 QUARTER periods for this year by date range (one query)
        var today = clock.GetBusinessToday();
        var quarterPeriods = await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken);

        var quartersByPeriodId = quarterPeriods.ToDictionary(p => p.Id);

        // 4. Load DRAFT/ACTIVE quarter child rows with SplitDimension = PERIOD for all branch-year rows (one query)
        var quarterChildRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId != null
                && t.SplitDimension == TargetSplitDimension.Period
                && (t.Status == TargetAssignmentStatus.Draft || t.Status == TargetAssignmentStatus.Active)
                && t.ParentAssignmentId != null && branchYearById.Keys.Contains(t.ParentAssignmentId.Value))
            .ToListAsync(cancellationToken);

        // Index by parent ID and period ID
        var quartersByParentAndPeriod = quarterChildRows
            .GroupBy(t => (t.ParentAssignmentId!.Value, t.EvaluationPeriodId))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault());

        // 5. Load previous year quarters ACTIVE rows for this branch (one query)
        var previousYearPeriod = await uow.EvaluationPeriods.GetYearAsync(year - 1, cancellationToken);
        var previousYearQuarters = new Dictionary<(Guid kpiId, Guid periodId), TargetAssignment>();
        var prevQByNum = new Dictionary<int, EvaluationPeriod>();
        var previousYearValueByKpi = new Dictionary<Guid, decimal>();
        var previousYearActualByKpi = new Dictionary<Guid, decimal[]>();
        if (previousYearPeriod is not null)
        {
            previousYearValueByKpi = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.DepartmentId == branchId
                    && t.EvaluationPeriodId == previousYearPeriod.Id
                    && t.ParentAssignmentId == null
                    && t.SplitDimension == null
                    && t.Status == TargetAssignmentStatus.Active)
                .GroupBy(t => t.KpiDefinitionId)
                .Select(g => new { KpiId = g.Key, Value = g.OrderByDescending(t => t.Version).First().TargetValue })
                .ToDictionaryAsync(x => x.KpiId, x => x.Value, cancellationToken);

            var prevQuarterPeriods = await uow.EvaluationPeriods.GetInRangeAsync(
                PeriodType.Quarter, previousYearPeriod.StartDate, previousYearPeriod.EndDate, cancellationToken);
            prevQByNum = prevQuarterPeriods
                .Select((p, idx) => (Number: idx + 1, Period: p))
                .ToDictionary(x => x.Number, x => x.Period);
            var prevQuarterPeriodIds = new HashSet<Guid>(prevQuarterPeriods.Select(p => p.Id));

            var prevQuarterRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.DepartmentId == branchId
                    && t.Status == TargetAssignmentStatus.Active
                    && t.SplitDimension == TargetSplitDimension.Period
                    && prevQuarterPeriodIds.Contains(t.EvaluationPeriodId))
                .ToListAsync(cancellationToken);

            previousYearQuarters = prevQuarterRows
                .GroupBy(t => (t.KpiDefinitionId, t.EvaluationPeriodId))
                .ToDictionary(g => g.Key, g => g.FirstOrDefault()!);

            // 5b. Load previous year VALID actual progress for this branch, summed per KPI and quarter.
            // Actuals sit on descendant TargetAssignments (department/team/employee, month/week/day splits), not on
            // the branch-year row itself, so walk the parent-assignment tree down from the branch's previous-year
            // roots (one query per level, ~5 levels) to collect every assignment id in scope before summing.
            var prevRootIds = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.DepartmentId == branchId
                    && t.ParentAssignmentId == null
                    && t.EvaluationPeriodId == previousYearPeriod.Id)
                .Select(t => t.Id)
                .ToListAsync(cancellationToken);

            var prevTreeIds = new HashSet<Guid>(prevRootIds);
            var prevCurrentLevelIds = prevRootIds;
            while (prevCurrentLevelIds.Count > 0)
            {
                var nextLevelIds = await uow.TargetAssignments.Query(false)
                    .AsNoTracking()
                    .Where(t => t.ParentAssignmentId != null && prevCurrentLevelIds.Contains(t.ParentAssignmentId.Value))
                    .Select(t => t.Id)
                    .ToListAsync(cancellationToken);
                if (nextLevelIds.Count == 0)
                {
                    break;
                }

                foreach (var id in nextLevelIds)
                {
                    prevTreeIds.Add(id);
                }

                prevCurrentLevelIds = nextLevelIds;
            }

            var prevActualRows = await uow.ActualProgresses.Query(false)
                .AsNoTracking()
                .Where(a => a.Status == ActualProgressStatus.Valid
                    && prevTreeIds.Contains(a.TargetAssignmentId)
                    && a.ProgressDate >= previousYearPeriod.StartDate
                    && a.ProgressDate <= previousYearPeriod.EndDate)
                .Select(a => new { a.Id, a.TargetAssignment.KpiDefinitionId, a.TargetAssignment.KpiDefinition.Code, a.TargetAssignment.EmployeeId, a.ProgressDate, a.Value })
                .ToListAsync(cancellationToken);
            var prevCifs = await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false), prevActualRows
                .Where(a => KpiDistinctCustomerReader.Applies(a.Code)).Select(a => new DistinctProgressRow(a.Id, a.EmployeeId ?? Guid.Empty, a.Value)).ToList(),
                cancellationToken);

            foreach (var group in prevActualRows.GroupBy(x => x.KpiDefinitionId))
            {
                if (KpiDistinctCustomerReader.Applies(group.First().Code))
                {
                    // EX06B: each quarter of last year rebuilds its own CIF set.
                    var lastYear = prevQByNum.OrderBy(kv => kv.Key).Take(4).Select(kv => KpiDistinctCustomerReader.Count(
                            group.Where(a => a.ProgressDate >= kv.Value.StartDate && a.ProgressDate <= kv.Value.EndDate)
                                .Select(a => new DistinctProgressRow(a.Id, a.EmployeeId ?? Guid.Empty, a.Value)).ToList(),
                            prevCifs, kv.Value.Status == PeriodStatus.Closed || previousYearPeriod.Status == PeriodStatus.Closed).Actual).ToList();
                    // P5X-03: a quarter whose customers cannot be traced is unknown, so last year is not shown with a made-up 0.
                    if (lastYear.All(q => q.Status != KpiActualStatus.MissingData))
                    {
                        previousYearActualByKpi[group.Key] = lastYear.Select(q => q.Actual ?? 0m).Concat(Enumerable.Repeat(0m, 4)).Take(4).ToArray();
                    }

                    continue;
                }

                var sums = new decimal[4];
                foreach (var item in group)
                {
                    var quarterEntry = prevQByNum.FirstOrDefault(kv =>
                        item.ProgressDate >= kv.Value.StartDate && item.ProgressDate <= kv.Value.EndDate);
                    if (quarterEntry.Key is >= 1 and <= 4)
                    {
                        sums[quarterEntry.Key - 1] += item.Value;
                    }
                }

                previousYearActualByKpi[group.Key] = sums;
            }
        }

        // 6. Load file ratios from AuditLog for this branch+year
        var fileRatios = await LoadFileRatiosAsync(branchId, year, cancellationToken);

        // 7. Build the result - quarters indexed by quarter number (1-4) derived from date
        var quartersByNumber = quarterPeriods
            .Select((p, idx) => (Number: idx + 1, Period: p))
            .ToDictionary(x => x.Number, x => x.Period);

        var rows = new List<QuarterSplitRowDto>();
        foreach (var branchYearRow in branchYearRows)
        {
            var kpi = branchYearRow.KpiDefinition;
            var isRatio = !kpi.AggregationType.IsSplit();

            decimal? q1 = null, q2 = null, q3 = null, q4 = null;

            if (isRatio)
            {
                // An average / ratio KPI keeps the year value in every quarter
                q1 = q2 = q3 = q4 = branchYearRow.TargetValue;
            }
            else
            {
                // Load actual quarter values if they exist - key by period ID
                if (quartersByNumber.TryGetValue(1, out var q1Period) && quartersByParentAndPeriod.TryGetValue((branchYearRow.Id, q1Period.Id), out var q1Row))
                    q1 = q1Row?.TargetValue;
                if (quartersByNumber.TryGetValue(2, out var q2Period) && quartersByParentAndPeriod.TryGetValue((branchYearRow.Id, q2Period.Id), out var q2Row))
                    q2 = q2Row?.TargetValue;
                if (quartersByNumber.TryGetValue(3, out var q3Period) && quartersByParentAndPeriod.TryGetValue((branchYearRow.Id, q3Period.Id), out var q3Row))
                    q3 = q3Row?.TargetValue;
                if (quartersByNumber.TryGetValue(4, out var q4Period) && quartersByParentAndPeriod.TryGetValue((branchYearRow.Id, q4Period.Id), out var q4Row))
                    q4 = q4Row?.TargetValue;
            }

            // Calculate sum and matching
            decimal sum = isRatio ? branchYearRow.TargetValue : kpi.AggregationType.Total([q1 ?? 0, q2 ?? 0, q3 ?? 0, q4 ?? 0]);
            decimal diff = branchYearRow.TargetValue - sum;
            bool matched = diff == 0m;

            // Get previous year quarters if they exist - indexed by KPI and period ID
            QuarterPreviousYearDto? previousYear_ = null;
            if (previousYearPeriod is not null)
            {
                decimal prevQ1 = prevQByNum.TryGetValue(1, out var p1) && previousYearQuarters.TryGetValue((branchYearRow.KpiDefinitionId, p1.Id), out var r1) ? r1.TargetValue : 0m;
                decimal prevQ2 = prevQByNum.TryGetValue(2, out var p2) && previousYearQuarters.TryGetValue((branchYearRow.KpiDefinitionId, p2.Id), out var r2) ? r2.TargetValue : 0m;
                decimal prevQ3 = prevQByNum.TryGetValue(3, out var p3) && previousYearQuarters.TryGetValue((branchYearRow.KpiDefinitionId, p3.Id), out var r3) ? r3.TargetValue : 0m;
                decimal prevQ4 = prevQByNum.TryGetValue(4, out var p4) && previousYearQuarters.TryGetValue((branchYearRow.KpiDefinitionId, p4.Id), out var r4) ? r4.TargetValue : 0m;

                if (prevQ1 > 0 || prevQ2 > 0 || prevQ3 > 0 || prevQ4 > 0)
                {
                    previousYear_ = new QuarterPreviousYearDto(prevQ1, prevQ2, prevQ3, prevQ4);
                }
            }

            // Previous year ACTUAL results: only for non-ratio SUM-aggregation KPIs with at least one quarter > 0
            QuarterPreviousYearDto? previousYearActual = null;
            if (!isRatio && IsPeriodAdditive(kpi.AggregationType)
                && previousYearActualByKpi.TryGetValue(branchYearRow.KpiDefinitionId, out var actualSums)
                && (actualSums[0] > 0 || actualSums[1] > 0 || actualSums[2] > 0 || actualSums[3] > 0))
            {
                previousYearActual = new QuarterPreviousYearDto(actualSums[0], actualSums[1], actualSums[2], actualSums[3]);
            }

            rows.Add(new QuarterSplitRowDto(
                KpiId: branchYearRow.KpiDefinitionId,
                KpiCode: kpi.Code,
                KpiName: kpi.Name,
                Unit: kpi.Unit,
                GroupCode: kpi.KpiGroup.Code,
                GroupName: kpi.KpiGroup.Name,
                AggregationType: kpi.AggregationType.ToEnumString(),
                IsRatio: isRatio,
                YearValue: branchYearRow.TargetValue,
                Q1: q1,
                Q2: q2,
                Q3: q3,
                Q4: q4,
                PreviousYearValue: previousYearValueByKpi.TryGetValue(branchYearRow.KpiDefinitionId, out var previousYearValue) ? previousYearValue : null,
                PreviousYear: previousYear_,
                PreviousYearActual: previousYearActual,
                Sum: sum,
                Diff: diff,
                Matched: matched));
        }

        // Build quarters metadata
        var quarters = new List<QuarterDto>();
        for (int qNum = 1; qNum <= 4; qNum++)
        {
            if (quartersByNumber.TryGetValue(qNum, out var quarter))
            {
                bool locked = quarter.Status != PeriodStatus.Open || quarter.EndDate < today;
                quarters.Add(new QuarterDto(quarter.Id, qNum, locked));
            }
        }

        return new QuarterSplitDto(
            BranchYearId: branchYearId,
            Year: year,
            Status: branchYearRows.All(r => r.Status == TargetAssignmentStatus.Active) ? "ACTIVE" : "DRAFT",
            ImportedAt: branchYear.CreatedAt,
            FileRatios: fileRatios,
            Quarters: quarters,
            Rows: rows);
    }

    /// <summary>
    /// Counts eligible employees per (KPI, department) pair in one pass (fixed queries, no N+1).
    /// Returns Dictionary<(kpiId, deptId), headcount>.
    /// </summary>
    private async Task<Dictionary<(Guid kpiId, Guid deptId), int>>
        CountEligibleHeadcountBatchAsync(List<Guid> kpiIds, List<Guid> departmentIds, DateOnly asOf, CancellationToken cancellationToken)
    {
        var result = new Dictionary<(Guid, Guid), int>();

        if (kpiIds.Count == 0 || departmentIds.Count == 0)
        {
            return result;
        }

        // 1. Load active employees in the requested departments and their subtrees.
        var hierarchy = await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), cancellationToken);
        var subtrees = departmentIds.ToDictionary(id => id, hierarchy.Subtree);
        var employeeDepartmentIds = subtrees.Values.SelectMany(ids => ids).ToHashSet();
        var employees = await uow.Employees.Query(false)
            .AsNoTracking()
            .Where(e => employeeDepartmentIds.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
            .Select(e => new { e.DepartmentId, e.JobPositionId })
            .ToListAsync(cancellationToken);

        if (employees.Count == 0)
        {
            return result;
        }

        var employeesByDept = employees.ToLookup(e => e.DepartmentId);
        var jobPositionIds = employees.Select(e => e.JobPositionId).Distinct().ToList();

        // 2. Load all KPI links for the represented positions to determine fallback eligibility.
        var positionLinks = await uow.JobPositions.Query(false)
            .AsNoTracking()
            .Where(p => jobPositionIds.Contains(p.Id) && p.KpiDefinitions.Any())
            .Select(p => new { p.Id, KpiIds = p.KpiDefinitions.Where(k => kpiIds.Contains(k.Id)).Select(k => k.Id).ToList() })
            .ToListAsync(cancellationToken);

        var kpisByJobPos = positionLinks.ToDictionary(p => p.Id, p => p.KpiIds.ToHashSet());

        // 3. For job positions without KPI links, check WorkType fallback.
        var positionsWithoutKpiLinks = jobPositionIds.Where(jp => !kpisByJobPos.ContainsKey(jp)).ToList();

        if (positionsWithoutKpiLinks.Count > 0)
        {
            var workTypeKpiLinks = await uow.WorkTypeKpis.Query(false)
                .AsNoTracking()
                .Where(wk => kpiIds.Contains(wk.KpiDefinitionId)
                    && wk.EffectiveFrom <= asOf
                    && (wk.EffectiveTo == null || wk.EffectiveTo >= asOf))
                .ToListAsync(cancellationToken);

            if (workTypeKpiLinks.Count > 0)
            {
                var workTypeIds = workTypeKpiLinks.Select(wk => wk.WorkTypeId).ToHashSet();

                var jobPosWorkTypes = await uow.JobPositionWorkTypes.Query(false)
                    .AsNoTracking()
                    .Where(jpwt => positionsWithoutKpiLinks.Contains(jpwt.JobPositionId)
                        && workTypeIds.Contains(jpwt.WorkTypeId))
                    .ToListAsync(cancellationToken);

                foreach (var jpwt in jobPosWorkTypes)
                {
                    foreach (var link in workTypeKpiLinks.Where(wk => wk.WorkTypeId == jpwt.WorkTypeId))
                    {
                        if (!kpisByJobPos.TryGetValue(jpwt.JobPositionId, out var kpis))
                        {
                            kpis = new HashSet<Guid>();
                            kpisByJobPos[jpwt.JobPositionId] = kpis;
                        }
                        kpis.Add(link.KpiDefinitionId);
                    }
                }
            }
        }

        // 4. Count eligible employees per (KPI, department)
        foreach (var (deptId, subtree) in subtrees)
        {
            foreach (var emp in subtree.SelectMany(id => employeesByDept[id]))
            {
                if (kpisByJobPos.TryGetValue(emp.JobPositionId, out var eligibleKpis))
                {
                    foreach (var kpiId in eligibleKpis)
                    {
                        var key = (kpiId, deptId);
                        result.TryGetValue(key, out var count);
                        result[key] = count + 1;
                    }
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Counts eligible employees per department for a given KPI (delegates to batched version).
    /// </summary>
    private async Task<(Dictionary<Guid, int> HeadcountByDept, string MostCommonJobPositionName)>
        CountEligibleHeadcountAsync(List<Guid> departmentIds, Guid kpiId, DateOnly asOf, CancellationToken cancellationToken)
    {
        var batchResult = await CountEligibleHeadcountBatchAsync(new List<Guid> { kpiId }, departmentIds, asOf, cancellationToken);

        var result = new Dictionary<Guid, int>();
        var jobPositionCounts = new Dictionary<Guid, (string Title, int Count)>();

        foreach (var ((_, deptId), count) in batchResult)
        {
            result[deptId] = count;
        }

        // Reload to get job position titles for most common calculation (only used for display)
        if (result.Count > 0)
        {
            var employees = await uow.Employees.Query(false)
                .AsNoTracking()
                .Include(e => e.JobPosition)
                .Where(e => departmentIds.Contains(e.DepartmentId) && e.Status == EmployeeStatus.Active)
                .ToListAsync(cancellationToken);

            var jobPositionIds = employees.Select(e => e.JobPositionId).Distinct().ToList();
            var profiles = await uow.EvaluationProfiles.Query(false)
                .AsNoTracking()
                .Include(p => p.EvaluationProfileItems)
                .Where(p => jobPositionIds.Contains(p.JobPositionId)
                    && p.Status == EvaluationProfileStatus.Active
                    && p.EffectiveFrom <= asOf
                    && (p.EffectiveTo == null || p.EffectiveTo >= asOf))
                .ToListAsync(cancellationToken);

            var eligibleJobPosIds = new HashSet<Guid>();
            foreach (var profile in profiles)
            {
                if (profile.EvaluationProfileItems.Any(i => i.KpiDefinitionId == kpiId))
                {
                    eligibleJobPosIds.Add(profile.JobPositionId);
                }
            }

            foreach (var emp in employees.Where(e => eligibleJobPosIds.Contains(e.JobPositionId)))
            {
                if (!jobPositionCounts.TryGetValue(emp.JobPositionId, out _))
                {
                    jobPositionCounts[emp.JobPositionId] = (emp.JobPosition.Title, 0);
                }
                var (title, cnt) = jobPositionCounts[emp.JobPositionId];
                jobPositionCounts[emp.JobPositionId] = (title, cnt + 1);
            }
        }

        var mostCommonJobPositionName = string.Empty;
        if (jobPositionCounts.Count > 0)
        {
            mostCommonJobPositionName = jobPositionCounts.Values.MaxBy(x => x.Count).Title;
        }

        return (result, mostCommonJobPositionName);
    }

    /// <summary>
    /// Get department allocation grids for every allocatable KPI of a branch-year: ratio/no-aggregation KPIs
    /// (branch-wide, not split to departments) are excluded, and KPIs whose quarter split is not yet matched to
    /// the year value are omitted (they have nothing stable to allocate against yet; they simply appear once
    /// their quarter split is saved). Ordered the same way as quarter-split rows (KPI group code, then KPI code).
    /// </summary>
    public async Task<IReadOnlyList<KpiAllocationDto>> GetAllAllocationsAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken)
    {
        // 1. Load and validate branch-year (one access check for every KPI)
        var (branchYear, branchId, year, yearPeriodId, yearPeriod) = await LoadAndValidateBranchYearAsync(branchYearId, userId, cancellationToken);

        // 2. Load all branch-year KPI rows, same ordering as GetQuartersAsync
        var branchYearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition).ThenInclude(k => k.KpiGroup)
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriodId
                && t.ParentAssignmentId == null
                && t.SplitDimension == null)
            .OrderBy(t => t.KpiDefinition.KpiGroup.Code)
            .ThenBy(t => t.KpiDefinition.Code)
            .ToListAsync(cancellationToken);

        var quarterPeriods = await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken);

        var results = new List<KpiAllocationDto>();
        foreach (var branchYearRow in branchYearRows)
        {
            // Ratio/no-aggregation KPIs are one branch-wide value and are never allocated to departments.
            if (!branchYearRow.KpiDefinition.AggregationType.IsSplit())
            {
                continue;
            }

            // Quarter split not finished yet: omit until the branch quarters match the year value.
            if (!await IsQuarterSplitReadyAsync(branchYearRow, quarterPeriods, cancellationToken))
            {
                continue;
            }

            results.Add(await BuildKpiAllocationAsync(branchYearRow, branchId, year, yearPeriod, quarterPeriods, cancellationToken));
        }

        return results;
    }

    /// <summary>
    /// True when the branch quarters for this KPI's row are fully populated and match the year value
    /// (same rule as the 409 TARGET_QUARTERS_NOT_READY check in SaveAllocationAsync, but non-throwing).
    /// </summary>
    private async Task<bool> IsQuarterSplitReadyAsync(
        TargetAssignment branchYearKpiRow,
        IReadOnlyList<EvaluationPeriod> quarterPeriods,
        CancellationToken cancellationToken)
    {
        var aggregation = branchYearKpiRow.KpiDefinition.AggregationType;

        var branchQuarterRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId == branchYearKpiRow.Id
                && t.SplitDimension == TargetSplitDimension.Period
                && t.KpiDefinitionId == branchYearKpiRow.KpiDefinitionId)
            .ToListAsync(cancellationToken);

        var branchQuarterByPeriod = branchQuarterRows.ToDictionary(r => r.EvaluationPeriodId, r => r.TargetValue);

        var branchQuarterValues = new List<decimal>();
        foreach (var quarter in quarterPeriods)
        {
            if (!aggregation.IsSplit())
            {
                branchQuarterValues.Add(branchYearKpiRow.TargetValue);
            }
            else if (branchQuarterByPeriod.TryGetValue(quarter.Id, out var qValue))
            {
                branchQuarterValues.Add(qValue);
            }
            else
            {
                return false;
            }
        }

        return QuartersMatch(aggregation, branchYearKpiRow.TargetValue, branchQuarterValues);
    }

    /// <summary>
    /// Builds the per-KPI department allocation grid (headcount, year/quarter values, totals, remaining).
    /// Shared by GetAllocationAsync (single KPI) and GetAllAllocationsAsync (every allocatable KPI).
    /// </summary>
    private async Task<KpiAllocationDto> BuildKpiAllocationAsync(
        TargetAssignment branchYearKpiRow,
        Guid branchId,
        int year,
        EvaluationPeriod yearPeriod,
        IReadOnlyList<EvaluationPeriod> quarterPeriods,
        CancellationToken cancellationToken)
    {
        var kpi = branchYearKpiRow.KpiDefinition;
        var kpiId = branchYearKpiRow.KpiDefinitionId;

        // 3. Get branch values (year and quarters)
        var quartersByNumber = quarterPeriods
            .Select((p, idx) => (Number: idx + 1, Period: p))
            .ToDictionary(x => x.Number, x => x.Period);

        // Load branch quarter values
        var branchQuarterRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId == branchYearKpiRow.Id
                && t.SplitDimension == TargetSplitDimension.Period
                && t.KpiDefinitionId == kpiId)
            .ToListAsync(cancellationToken);

        var branchQuarterByPeriod = branchQuarterRows
            .ToDictionary(r => r.EvaluationPeriodId, r => r.TargetValue);

        var branchQ1 = quartersByNumber.TryGetValue(1, out var q1Period) && branchQuarterByPeriod.TryGetValue(q1Period.Id, out var q1Val) ? q1Val : 0m;
        var branchQ2 = quartersByNumber.TryGetValue(2, out var q2Period) && branchQuarterByPeriod.TryGetValue(q2Period.Id, out var q2Val) ? q2Val : 0m;
        var branchQ3 = quartersByNumber.TryGetValue(3, out var q3Period) && branchQuarterByPeriod.TryGetValue(q3Period.Id, out var q3Val) ? q3Val : 0m;
        var branchQ4 = quartersByNumber.TryGetValue(4, out var q4Period) && branchQuarterByPeriod.TryGetValue(q4Period.Id, out var q4Val) ? q4Val : 0m;
        if (!kpi.AggregationType.IsSplit())
        {
            // An average / ratio KPI keeps the year value in every quarter, whatever is stored
            branchQ1 = branchQ2 = branchQ3 = branchQ4 = branchYearKpiRow.TargetValue;
        }

        // 4. Get departments and headcount
        var departments = await uow.Departments.Query(false)
            .AsNoTracking()
            .Where(d => d.ParentDepartmentId == branchId
                && d.LevelType == DepartmentLevelType.Department)
            .OrderBy(d => d.Code)
            .ToListAsync(cancellationToken);

        var departmentIds = departments.Select(d => d.Id).ToList();

        var yearStartDate = yearPeriod.StartDate;
        var (headcountByDept, mostCommonJobPositionName) = await CountEligibleHeadcountAsync(
            departmentIds, kpiId, yearStartDate, cancellationToken);

        // 5. Filter out departments with 0 headcount
        var eligibleDepartments = departments.Where(d => headcountByDept.TryGetValue(d.Id, out var hc) && hc > 0).ToList();
        var hiddenDepartments = new List<DepartmentAllocationMetadataDto>();

        foreach (var dept in departments)
        {
            if (!headcountByDept.TryGetValue(dept.Id, out var hc) || hc == 0)
            {
                hiddenDepartments.Add(new DepartmentAllocationMetadataDto(dept.Id, dept.Name, "no_headcount"));
            }
        }

        // 6. Load existing allocation for eligible departments
        var deptYearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId == branchYearKpiRow.Id
                && t.SplitDimension == TargetSplitDimension.Org
                && t.KpiDefinitionId == kpiId
                && t.Status != TargetAssignmentStatus.Superseded
                && eligibleDepartments.Select(d => d.Id).Contains(t.DepartmentId!.Value))
            .ToListAsync(cancellationToken);

        var deptYearByDeptId = deptYearRows.ToDictionary(r => r.DepartmentId!.Value, r => r);

        // Load department quarter rows
        var deptYearIds = deptYearRows.Select(r => r.Id).ToHashSet();
        var deptQuarterRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.SplitDimension == TargetSplitDimension.Period
                && t.KpiDefinitionId == kpiId
                && t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value))
            .ToListAsync(cancellationToken);

        var deptQuarterByDeptAndPeriod = deptQuarterRows
            .GroupBy(r => (r.ParentAssignmentId!.Value, r.EvaluationPeriodId))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault()?.TargetValue ?? 0m);

        // 7. Load previous year values
        var previousYearValuesByDept = new Dictionary<Guid, decimal>();
        var previousYearActualByDept = new Dictionary<Guid, decimal>();
        var previousYearPeriod = await uow.EvaluationPeriods.GetYearAsync(year - 1, cancellationToken);

        if (previousYearPeriod is not null)
        {
            var prevDeptYearRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.ParentAssignmentId != null
                    && t.SplitDimension == TargetSplitDimension.Org
                    && t.KpiDefinitionId == kpiId
                    && t.Status == TargetAssignmentStatus.Active
                    && eligibleDepartments.Select(d => d.Id).Contains(t.DepartmentId!.Value)
                    && t.EvaluationPeriodId == previousYearPeriod.Id)
                .ToListAsync(cancellationToken);

            foreach (var row in prevDeptYearRows)
            {
                previousYearValuesByDept[row.DepartmentId!.Value] = row.TargetValue;
            }

            // Previous year ACTUAL results per department: real actuals sit on descendant assignments of the
            // department's previous-year row (quarter/employee splits), not on the row itself, so walk the
            // parent-assignment tree down from each department's previous-year root before summing.
            if (prevDeptYearRows.Count > 0)
            {
                var rootToDept = prevDeptYearRows.ToDictionary(r => r.Id, r => r.DepartmentId!.Value);
                var idToRootId = new Dictionary<Guid, Guid>(rootToDept.Keys.Select(id => new KeyValuePair<Guid, Guid>(id, id)));
                var currentLevelIds = rootToDept.Keys.ToList();

                while (currentLevelIds.Count > 0)
                {
                    var children = await uow.TargetAssignments.Query(false)
                        .AsNoTracking()
                        .Where(t => t.ParentAssignmentId != null && currentLevelIds.Contains(t.ParentAssignmentId.Value))
                        .Select(t => new { t.Id, t.ParentAssignmentId })
                        .ToListAsync(cancellationToken);

                    if (children.Count == 0)
                    {
                        break;
                    }

                    var nextLevelIds = new List<Guid>();
                    foreach (var child in children)
                    {
                        if (idToRootId.TryGetValue(child.ParentAssignmentId!.Value, out var rootId))
                        {
                            idToRootId[child.Id] = rootId;
                            nextLevelIds.Add(child.Id);
                        }
                    }

                    currentLevelIds = nextLevelIds;
                }

                var treeIds = idToRootId.Keys.ToList();
                var actualRows = await uow.ActualProgresses.Query(false)
                    .AsNoTracking()
                    .Where(a => a.Status == ActualProgressStatus.Valid
                        && treeIds.Contains(a.TargetAssignmentId)
                        && a.ProgressDate >= previousYearPeriod.StartDate
                        && a.ProgressDate <= previousYearPeriod.EndDate)
                    .Select(a => new { a.Id, a.TargetAssignmentId, a.TargetAssignment.EmployeeId, a.Value })
                    .ToListAsync(cancellationToken);
                if (KpiDistinctCustomerReader.Applies(kpi))
                {
                    // EX06B: each unit's last-year CIF set, rebuilt from its own rows.
                    var rows = actualRows.Select(a => (Dept: rootToDept[idToRootId[a.TargetAssignmentId]],
                        Row: new DistinctProgressRow(a.Id, a.EmployeeId ?? Guid.Empty, a.Value))).ToList();
                    var cifs = await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false), rows.Select(r => r.Row).ToList(), cancellationToken);
                    foreach (var group in rows.GroupBy(r => r.Dept))
                    {
                        // Missing CIF evidence leaves the unit without a last-year figure rather than a false 0.
                        if (KpiDistinctCustomerReader.Count(group.Select(r => r.Row).ToList(), cifs,
                            previousYearPeriod.Status == PeriodStatus.Closed).Actual.Actual is { } customers)
                        {
                            previousYearActualByDept[group.Key] = customers;
                        }
                    }
                }
                else
                {
                    foreach (var group in actualRows.GroupBy(a => idToRootId[a.TargetAssignmentId]))
                    {
                        var deptId = rootToDept[group.Key];
                        previousYearActualByDept[deptId] = previousYearActualByDept.GetValueOrDefault(deptId) + group.Sum(x => x.Value);
                    }
                }
            }
        }

        // 8. Build department rows and calculate totals
        var departmentRows = new List<DepartmentAllocationRowDto>();
        decimal totalsYear = 0m, totalsQ1 = 0m, totalsQ2 = 0m, totalsQ3 = 0m, totalsQ4 = 0m;

        foreach (var dept in eligibleDepartments)
        {
            if (!headcountByDept.TryGetValue(dept.Id, out var headcount))
            {
                continue;
            }

            var deptYear = deptYearByDeptId.TryGetValue(dept.Id, out var deptYearRow) ? deptYearRow.TargetValue : 0m;
            var deptQ1 = quartersByNumber.TryGetValue(1, out var q1P) && deptYearByDeptId.TryGetValue(dept.Id, out var dy1)
                ? (deptQuarterByDeptAndPeriod.TryGetValue((dy1.Id, q1P.Id), out var q1v) ? q1v : 0m)
                : 0m;
            var deptQ2 = quartersByNumber.TryGetValue(2, out var q2P) && deptYearByDeptId.TryGetValue(dept.Id, out var dy2)
                ? (deptQuarterByDeptAndPeriod.TryGetValue((dy2.Id, q2P.Id), out var q2v) ? q2v : 0m)
                : 0m;
            var deptQ3 = quartersByNumber.TryGetValue(3, out var q3P) && deptYearByDeptId.TryGetValue(dept.Id, out var dy3)
                ? (deptQuarterByDeptAndPeriod.TryGetValue((dy3.Id, q3P.Id), out var q3v) ? q3v : 0m)
                : 0m;
            var deptQ4 = quartersByNumber.TryGetValue(4, out var q4P) && deptYearByDeptId.TryGetValue(dept.Id, out var dy4)
                ? (deptQuarterByDeptAndPeriod.TryGetValue((dy4.Id, q4P.Id), out var q4v) ? q4v : 0m)
                : 0m;

            decimal? prevYear = previousYearValuesByDept.TryGetValue(dept.Id, out var pv) && pv > 0 ? pv : null;
            decimal? prevYearActual = previousYearActualByDept.TryGetValue(dept.Id, out var pva) ? pva : null;

            // matched = quarters match the year value (sum for SUM KPIs, each quarter otherwise)
            var matched = deptYear > 0 && QuartersMatch(kpi.AggregationType, deptYear, [deptQ1, deptQ2, deptQ3, deptQ4]);

            departmentRows.Add(new DepartmentAllocationRowDto(
                DepartmentId: dept.Id,
                DepartmentName: dept.Name,
                Headcount: headcount,
                Year: deptYear,
                Q1: deptQ1,
                Q2: deptQ2,
                Q3: deptQ3,
                Q4: deptQ4,
                PreviousYear: prevYear,
                PreviousYearActual: prevYearActual,
                Matched: matched,
                DeptYearId: deptYearByDeptId.TryGetValue(dept.Id, out var dyForId) ? dyForId.Id : null));

            totalsYear += deptYear;
            totalsQ1 += deptQ1;
            totalsQ2 += deptQ2;
            totalsQ3 += deptQ3;
            totalsQ4 += deptQ4;
        }

        // 9. Calculate remaining values
        var remainingYear = branchYearKpiRow.TargetValue - totalsYear;
        var remainingQ1 = branchQ1 - totalsQ1;
        var remainingQ2 = branchQ2 - totalsQ2;
        var remainingQ3 = branchQ3 - totalsQ3;
        var remainingQ4 = branchQ4 - totalsQ4;

        return new KpiAllocationDto(
            KpiId: kpiId,
            KpiName: kpi.Name,
            Unit: kpi.Unit,
            WorkType: mostCommonJobPositionName,
            Branch: new BranchTargetValuesDto(branchYearKpiRow.TargetValue, branchQ1, branchQ2, branchQ3, branchQ4),
            Departments: departmentRows,
            Totals: new AllocationTotalsDto(totalsYear, totalsQ1, totalsQ2, totalsQ3, totalsQ4),
            Remaining: new AllocationRemainingDto(remainingYear, remainingQ1, remainingQ2, remainingQ3, remainingQ4),
            HiddenDepartments: hiddenDepartments);
    }

    public async Task<TargetSetupDto> GetSetupAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken)
    {
        // 1. Validate branch exists and check access
        var branch = await uow.Departments.Query(false)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == branchId && d.LevelType == DepartmentLevelType.Branch, cancellationToken)
            ?? throw new NotFoundException($"Branch {branchId} not found or is not a Branch level.");

        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, branchId, cancellationToken);

        // 2. Get year period
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken);

        if (yearPeriod == null)
        {
            return new TargetSetupDto(
                BranchYearId: null,
                HasBranchYear: false,
                ImportedAt: null,
                RowCount: 0,
                Step: "IMPORT",
                Status: "NONE",
                Quarters: new TargetSetupQuartersMetadataDto(0, 0),
                Allocation: new TargetSetupAllocationMetadataDto(0, 0),
                CanPublish: false,
                Blockers: new List<TargetSetupKpiBlockerDto>()
            );
        }

        // 3. Load all top-level branch-year rows (ParentAssignmentId null, SplitDimension null, Draft or Active)
        var branchYearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition)
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.ParentAssignmentId == null
                && t.SplitDimension == null
                && (t.Status == TargetAssignmentStatus.Draft || t.Status == TargetAssignmentStatus.Active))
            .ToListAsync(cancellationToken);

        int rowCount = branchYearRows.Count;
        bool hasBranchYear = rowCount > 0;

        // 4. Load ImportedAt from AuditLog (latest import for this branch+year)
        var auditLog = await uow.AuditLogs.Query(false)
            .AsNoTracking()
            .Where(a => a.EntityName == AuditEntityName && a.EntityId == $"{branchId}:{year}")
            .OrderByDescending(a => a.OccurredAt)
            .FirstOrDefaultAsync(cancellationToken);

        var importedAt = auditLog?.OccurredAt;

        if (!hasBranchYear)
        {
            return new TargetSetupDto(
                BranchYearId: null,
                HasBranchYear: false,
                ImportedAt: null,
                RowCount: 0,
                Step: "IMPORT",
                Status: "NONE",
                Quarters: new TargetSetupQuartersMetadataDto(0, 0),
                Allocation: new TargetSetupAllocationMetadataDto(0, 0),
                CanPublish: false,
                Blockers: new List<TargetSetupKpiBlockerDto>()
            );
        }

        // 5. Determine Status (NONE / DRAFT / ACTIVE)
        var status = branchYearRows.All(r => r.Status == TargetAssignmentStatus.Active) ? "ACTIVE" : "DRAFT";

        // 6. Separate ratio and non-ratio KPIs
        // "Non-ratio" = allocated to departments (SUM and AVG); RATIO / NO_AGGREGATION stay branch-wide
        // D4 (year plan): SUM, AVG and RATIO KPIs are set per department; only NO_AGGREGATION stays branch-wide.
        var nonRatioKpis = branchYearRows.Where(r => HasDepartmentNumbers(r.KpiDefinition.AggregationType)).ToList();

        int totalNonRatioKpis = nonRatioKpis.Count;
        var allocatedKpis = nonRatioKpis;

        // 7. Get quarter periods
        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken)).OrderBy(p => p.StartDate).ToList();

        var branchYearIds = branchYearRows.Select(r => r.Id).ToHashSet();

        // 8. Load PERIOD children (branch-quarter rows) for all branch-year rows (one query)
        var quarterChildRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.SplitDimension == TargetSplitDimension.Period
                && (t.Status == TargetAssignmentStatus.Draft || t.Status == TargetAssignmentStatus.Active)
                && t.ParentAssignmentId != null && branchYearIds.Contains(t.ParentAssignmentId.Value))
            .ToListAsync(cancellationToken);

        // Index quarterly children by parent and period
        var quartersByParentAndPeriod = quarterChildRows
            .GroupBy(t => (t.ParentAssignmentId!.Value, t.EvaluationPeriodId))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault());

        // 9. Count quarters done: for each non-ratio KPI, check if all 4 quarters exist and sum to year
        var quarterDoneByKpi = new Dictionary<Guid, bool>();
        int quartersDone = 0;

        foreach (var kpiRow in nonRatioKpis)
        {
            var quarterValues = new List<decimal>();

            foreach (var quarterPeriod in quarterPeriods)
            {
                var key = (kpiRow.Id, quarterPeriod.Id);
                if (quartersByParentAndPeriod.TryGetValue(key, out var qRow) && qRow != null)
                {
                    quarterValues.Add(qRow.TargetValue);
                }
            }

            // a split KPI: all 4 quarters exist and give the year. Other KPIs have nothing to split.
            bool isDone = !IsEmptyValue(kpiRow)
                && (!kpiRow.KpiDefinition.AggregationType.IsSplit()
                    || QuartersMatch(kpiRow.KpiDefinition.AggregationType, kpiRow.TargetValue, quarterValues));
            quarterDoneByKpi[kpiRow.KpiDefinitionId] = isDone;
            if (isDone)
            {
                quartersDone++;
            }
        }

        // 10. Load ORG children (dept-year rows) and PERIOD grandchildren (dept-quarter rows) (one query each)
        var deptYearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.SplitDimension == TargetSplitDimension.Org
                && (t.Status == TargetAssignmentStatus.Draft || t.Status == TargetAssignmentStatus.Active))
            .ToListAsync(cancellationToken);

        var filteredDeptYearRows = deptYearRows.Where(r => r.ParentAssignmentId.HasValue && branchYearIds.Contains(r.ParentAssignmentId.Value)).ToList();
        deptYearRows = filteredDeptYearRows;
        var deptYearIds = deptYearRows.Select(r => r.Id).ToHashSet();

        var deptQuarterRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.SplitDimension == TargetSplitDimension.Period)
            .ToListAsync(cancellationToken);

        var filteredDeptQuarterRows = deptQuarterRows.Where(r => r.ParentAssignmentId.HasValue && deptYearIds.Contains(r.ParentAssignmentId.Value)).ToList();
        deptQuarterRows = filteredDeptQuarterRows;

        var deptQuarterByDeptYearAndPeriod = deptQuarterRows
            .GroupBy(r => (r.ParentAssignmentId!.Value, r.EvaluationPeriodId))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault());

        // 11. Get all departments as list
        var allDepartments = await uow.Departments.Query(false)
            .AsNoTracking()
            .Where(d => d.ParentDepartmentId == branchId && d.LevelType == DepartmentLevelType.Department)
            .ToListAsync(cancellationToken);

        var allDeptIds = allDepartments.Select(d => d.Id).ToList();

        // 12. Get headcount for all non-ratio KPIs in one batch query
        var kpiIdsToCheck = nonRatioKpis.Select(k => k.KpiDefinitionId).ToList();
        var headcountBatch = await CountEligibleHeadcountBatchAsync(kpiIdsToCheck, allDeptIds, yearPeriod.StartDate, cancellationToken);

        // 13. Build map of eligible departments per KPI
        var eligibleDeptsByKpi = new Dictionary<Guid, List<Guid>>();
        foreach (var kpiId in kpiIdsToCheck)
        {
            var eligible = new List<Guid>();
            foreach (var deptId in allDeptIds)
            {
                if (headcountBatch.TryGetValue((kpiId, deptId), out var count) && count > 0)
                {
                    eligible.Add(deptId);
                }
            }
            eligibleDeptsByKpi[kpiId] = eligible;
        }

        // 14. Count allocation done: for each non-ratio KPI that has quarters done
        var allocationDoneByKpi = new Dictionary<Guid, bool>();
        var kpisWithNoEligibleDepts = new HashSet<Guid>();
        int allocationDone = 0;

        foreach (var kpiRow in allocatedKpis)
        {
            // Only check allocation for KPIs with quarters done
            if (!quarterDoneByKpi.GetValueOrDefault(kpiRow.KpiDefinitionId, false))
            {
                allocationDoneByKpi[kpiRow.KpiDefinitionId] = false;
                continue;
            }

            var eligibleDepts = eligibleDeptsByKpi.GetValueOrDefault(kpiRow.KpiDefinitionId, new List<Guid>());

            // An average / ratio KPI no department works on stays one branch number: nothing to allocate (D4)
            if (eligibleDepts.Count == 0 && !kpiRow.KpiDefinition.AggregationType.IsSplit())
            {
                allocationDoneByKpi[kpiRow.KpiDefinitionId] = true;
                allocationDone++;
                continue;
            }

            // A SUM KPI with NO eligible departments = blocker (allocation not done)
            if (eligibleDepts.Count == 0)
            {
                allocationDoneByKpi[kpiRow.KpiDefinitionId] = false;
                kpisWithNoEligibleDepts.Add(kpiRow.KpiDefinitionId);
                continue;
            }

            // Check if all eligible departments have complete allocations
            var kpiDeptYearRows = deptYearRows.Where(r => r.KpiDefinitionId == kpiRow.KpiDefinitionId).ToList();
            var kpiDeptYearByDeptId = kpiDeptYearRows.ToDictionary(r => r.DepartmentId!.Value, r => r);

            bool allocationComplete = true;

            // Check the departments that are assigned the KPI: no number (or 0 on a SUM KPI) means not assigned
            // (0 is a real number on a lower-is-better KPI). A department given the KPI without a number is still open.
            if (kpiDeptYearRows.Any(IsEmptyValue)
                || (!kpiDeptYearRows.Any(r => !IsUnassigned(r, kpiRow.KpiDefinition)) && !IsUnassigned(kpiRow, kpiRow.KpiDefinition)))
            {
                allocationComplete = false;
            }

            foreach (var deptId in eligibleDepts)
            {
                if (!kpiDeptYearByDeptId.TryGetValue(deptId, out var deptYear) || IsUnassigned(deptYear, kpiRow.KpiDefinition))
                {
                    continue;
                }

                // Check dept-year's quarters match its value
                var deptQuarterValues = new List<decimal>();

                foreach (var quarterPeriod in quarterPeriods)
                {
                    var key = (deptYear.Id, quarterPeriod.Id);
                    if (deptQuarterByDeptYearAndPeriod.TryGetValue(key, out var dq) && dq != null)
                    {
                        deptQuarterValues.Add(dq.TargetValue);
                    }
                }

                if (!QuartersMatch(kpiRow.KpiDefinition.AggregationType, deptYear.TargetValue, deptQuarterValues))
                {
                    allocationComplete = false;
                    break;
                }
            }

            // Check that all dept-years sum to branch-year value (an average / ratio KPI has one number per department with
            // no total to match, D4)
            var additiveKpi = kpiRow.KpiDefinition.AggregationType.IsSplit();
            if (allocationComplete && additiveKpi)
            {
                decimal allDeptSum = kpiDeptYearRows.Sum(r => r.TargetValue);
                allocationComplete = allDeptSum == kpiRow.TargetValue;
            }

            // ...and that each branch quarter is matched by the department quarters (G16 "Còn lại 0")
            if (allocationComplete && additiveKpi)
            {
                foreach (var quarterPeriod in quarterPeriods)
                {
                    var branchQuarterValue =
                        quartersByParentAndPeriod.TryGetValue((kpiRow.Id, quarterPeriod.Id), out var branchQuarter) && branchQuarter != null
                            ? branchQuarter.TargetValue
                            : 0m;
                    var deptQuarterTotal = kpiDeptYearRows.Sum(r =>
                        deptQuarterByDeptYearAndPeriod.TryGetValue((r.Id, quarterPeriod.Id), out var deptQuarter) && deptQuarter != null
                            ? deptQuarter.TargetValue
                            : 0m);

                    if (deptQuarterTotal != branchQuarterValue)
                    {
                        allocationComplete = false;
                        break;
                    }
                }
            }

            allocationDoneByKpi[kpiRow.KpiDefinitionId] = allocationComplete;
            if (allocationComplete)
            {
                allocationDone++;
            }
        }

        // 13. Build blockers (KPIs not fully done)
        var blockers = new List<TargetSetupKpiBlockerDto>();
        foreach (var kpiRow in nonRatioKpis)
        {
            bool quartersDoneForKpi = quarterDoneByKpi.GetValueOrDefault(kpiRow.KpiDefinitionId, false);
            bool allocationDoneForKpi = allocationDoneByKpi.GetValueOrDefault(kpiRow.KpiDefinitionId, false);

            if (!quartersDoneForKpi || !allocationDoneForKpi)
            {
                blockers.Add(new TargetSetupKpiBlockerDto(
                    KpiId: kpiRow.KpiDefinitionId,
                    KpiCode: kpiRow.KpiDefinition.Code,
                    KpiName: kpiRow.KpiDefinition.Name
                ));
            }
        }

        // A branch-wide KPI picked for the year with no number yet also blocks publishing
        foreach (var kpiRow in branchYearRows.Where(r => !HasDepartmentNumbers(r.KpiDefinition.AggregationType) && IsEmptyValue(r)))
        {
            blockers.Add(new TargetSetupKpiBlockerDto(kpiRow.KpiDefinitionId, kpiRow.KpiDefinition.Code, kpiRow.KpiDefinition.Name));
        }

        // 14. Determine Step
        string step;
        if (status == "ACTIVE")
        {
            step = "PUBLISHED";
        }
        else if (totalNonRatioKpis == 0)
        {
            step = "PUBLISH";  // No non-ratio KPIs to split/allocate
        }
        else if (quartersDone < totalNonRatioKpis)
        {
            step = "QUARTER";
        }
        else if (allocationDone < allocatedKpis.Count)
        {
            step = "ALLOCATE";
        }
        else
        {
            step = "PUBLISH";
        }

        bool canPublish = step == "PUBLISH" && blockers.Count == 0;

        return new TargetSetupDto(
            BranchYearId: branchYearRows[0].Id,
            HasBranchYear: true,
            ImportedAt: importedAt,
            RowCount: rowCount,
            Step: step,
            Status: status,
            Quarters: new TargetSetupQuartersMetadataDto(quartersDone, totalNonRatioKpis),
            Allocation: new TargetSetupAllocationMetadataDto(allocationDone, allocatedKpis.Count),
            CanPublish: canPublish,
            Blockers: blockers
        );
    }

    /// <summary>The change log entry of a published year number. They are saved together: one save each took most of the publish.</summary>
    private static TargetChangeLog PublishedLog(TargetAssignment row, int tier, string unit, Guid? departmentId, int year) => new()
    {
        Action = TargetChangeLogAction.Publish,
        Tier = tier,
        KpiDefinitionId = row.KpiDefinitionId,
        Unit = unit,
        Period = "YEAR",
        NewValue = row.TargetValue,
        Basis = "MANUAL",
        EmployeeId = row.EmployeeId,
        DepartmentId = departmentId,
        Year = year,
    };

    public async Task<PublishResultDto> PublishAsync(Guid branchYearId, Guid userId, CancellationToken cancellationToken)
    {
        // 1. Load and validate branch-year
        var (branchYear, branchId, year, yearPeriodId, yearPeriod) = await LoadAndValidateBranchYearAsync(branchYearId, userId, cancellationToken);

        // 2. Check not already Active (any Draft means we can proceed; if all Active, reject)
        var allBranchYearRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriodId
                && t.ParentAssignmentId == null
                && t.SplitDimension == null)
            .ToListAsync(cancellationToken);

        if (allBranchYearRows.Count > 0 && allBranchYearRows.All(r => r.Status == TargetAssignmentStatus.Active))
        {
            throw new ConflictException("Chỉ tiêu năm của chi nhánh đã được phát hành.", ErrorCodes.TargetInvalidState);
        }

        // 3. Recompute H7 state to check CanPublish
        var setupState = await GetSetupAsync(branchId, year, userId, cancellationToken);

        if (!setupState.CanPublish)
        {
            // Build error message listing blockers
            var blockerNames = string.Join(", ", setupState.Blockers.Select(b => b.KpiName));
            var message = $"Cannot publish: incomplete KPIs: {blockerNames}";

            throw new BusinessRuleException(
                ErrorCodes.TargetPublishBlocked,
                message,
                statusCode: 422);
        }

        // 3b. Every SUM quarter must have its months: the BM's DRAFT months or last year's actuals of the same months
        var (monthPlans, monthBlockers) = await PlanPublishMonthsAsync(branchId, year, yearPeriod, cancellationToken);
        if (monthBlockers.Count > 0)
        {
            throw new BusinessRuleException(
                ErrorCodes.TargetPublishBlocked,
                $"Chưa chia được tháng: {string.Join("; ", monthBlockers)}",
                statusCode: 422);
        }

        List<Guid> coveredDeptIds = [];

        // 4. In ONE transaction: set all rows to Active and ApprovedAt = now
        await uow.ExecuteInTransactionAsync(async ct =>
        {
            // Load all tracked branch-year rows and their children
            var branchYearRowsTracked = await uow.TargetAssignments.Query(false)
                .Include(t => t.KpiDefinition)
                .Where(t => t.DepartmentId == branchId
                    && t.EvaluationPeriodId == yearPeriodId
                    && t.ParentAssignmentId == null
                    && t.SplitDimension == null)
                .ToListAsync(ct);

            var branchYearIds = branchYearRowsTracked.Select(r => r.Id).ToHashSet();

            // Get all PERIOD children (branch-quarter rows)
            var periodChildren = await uow.TargetAssignments.Query(false)
                .Where(t => t.SplitDimension == TargetSplitDimension.Period
                    && t.ParentAssignmentId != null
                    && branchYearIds.Contains(t.ParentAssignmentId.Value))
                .ToListAsync(ct);

            // Non-SUM KPIs never split by the user still get their 4 branch-quarter rows (year value each)
            var quarterPeriods = await uow.EvaluationPeriods.GetInRangeAsync(
                PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, ct);
            periodChildren.AddRange(await EnsureFixedQuartersAsync(branchId, branchYearRowsTracked, quarterPeriods, ct));

            // Get all ORG children (dept-year rows)
            var orgChildren = await uow.TargetAssignments.Query(false)
                .Where(t => t.SplitDimension == TargetSplitDimension.Org
                    && t.ParentAssignmentId != null
                    && branchYearIds.Contains(t.ParentAssignmentId.Value))
                .ToListAsync(ct);

            coveredDeptIds = orgChildren.Select(r => r.DepartmentId!.Value).Distinct().ToList();
            var deptYearIds = orgChildren.Select(r => r.Id).ToHashSet();

            // Get all PERIOD grandchildren (dept-quarter rows)
            var periodGrandchildren = await uow.TargetAssignments.Query(false)
                .Where(t => t.SplitDimension == TargetSplitDimension.Period
                    && t.ParentAssignmentId != null
                    && deptYearIds.Contains(t.ParentAssignmentId.Value))
                .ToListAsync(ct);

            // Taken after the fixed quarter rows above are created: approved_at must not be before created_at
            // (ck_target_assignment_approved_by_time).
            var now = DateTimeOffset.UtcNow;

            // Set all to Active and ApprovedAt
            foreach (var row in branchYearRowsTracked)
            {
                row.Status = TargetAssignmentStatus.Active;
                row.ApprovedAt = now;
            }

            foreach (var row in periodChildren)
            {
                row.Status = TargetAssignmentStatus.Active;
                row.ApprovedAt = now;
            }

            // A department with 0 on a SUM KPI is not assigned it: its rows are dropped instead of published
            var kpiOf = branchYearRowsTracked.ToDictionary(r => r.Id, r => r.KpiDefinition);
            var unassignedDeptYears = orgChildren
                .Where(r => IsUnassigned(r, kpiOf[r.ParentAssignmentId!.Value]))
                .Select(r => r.Id)
                .ToHashSet();
            var unassignedQuarterIds = periodGrandchildren
                .Where(r => unassignedDeptYears.Contains(r.ParentAssignmentId!.Value))
                .Select(r => r.Id)
                .ToList();
            uow.TargetAssignments.RemoveRange(await uow.TargetAssignments.Query(false)
                .Where(t => t.ParentAssignmentId != null && unassignedQuarterIds.Contains(t.ParentAssignmentId.Value))
                .ToListAsync(ct));
            uow.TargetAssignments.RemoveRange(periodGrandchildren.Where(r => unassignedDeptYears.Contains(r.ParentAssignmentId!.Value)));
            uow.TargetAssignments.RemoveRange(orgChildren.Where(r => unassignedDeptYears.Contains(r.Id)));

            foreach (var row in orgChildren.Where(r => !unassignedDeptYears.Contains(r.Id)))
            {
                row.Status = TargetAssignmentStatus.Active;
                row.ApprovedAt = now;
            }

            foreach (var row in periodGrandchildren.Where(r => !unassignedDeptYears.Contains(r.ParentAssignmentId!.Value)))
            {
                row.Status = TargetAssignmentStatus.Active;
                row.ApprovedAt = now;
            }

            await uow.SaveChangesAsync(ct);

            // 4b. The months: the missing MONTH periods, the month rows of every published quarter, then version #1
            var monthPeriods = await EnsureMonthPeriodsAsync(yearPeriod, now, ct);
            var publishedDeptYears = orgChildren.Where(r => !unassignedDeptYears.Contains(r.Id)).ToList();
            var publishedQuarters = periodChildren
                .Concat(periodGrandchildren.Where(r => !unassignedDeptYears.Contains(r.ParentAssignmentId!.Value)))
                .ToList();
            var monthRows = await PublishMonthsAsync(
                publishedQuarters, branchYearRowsTracked.ToDictionary(r => r.KpiDefinitionId, r => r.KpiDefinition),
                monthPlans, monthPeriods, now, ct);
            await drafts.AddPublishedAsync(
                branchId, year, $"Ban hành {year}",
                VersionLines(branchYearRowsTracked.Concat(publishedDeptYears).Concat(publishedQuarters).Concat(monthRows), branchId),
                userId, now, ct);

            // 5. Add AuditLog entry
            var branchYearCount = branchYearRowsTracked.Count;
            var quarterCount = periodChildren.Count;
            var deptYearCount = orgChildren.Count;
            var deptQuarterCount = periodGrandchildren.Count;

            var newValuesJson = JsonSerializer.Serialize(new
            {
                branchYearCount,
                quarterCount,
                deptYearCount,
                deptQuarterCount
            });

            var auditLog = new AuditLog
            {
                Id = Guid.NewGuid(),
                EntityName = "BranchYearTargetPublish",
                EntityId = $"{branchId}:{year}",
                Action = "Publish",
                NewValues = newValuesJson,
                ActorId = userId,
                OccurredAt = now
            };

            await uow.AuditLogs.AddAsync(auditLog, ct);
            await uow.SaveChangesAsync(ct);

            // D10/D20: a PUBLISH change-log entry per KPI (tier 1) and per department-year row (tier 2), plus a
            // notification to each covered department's manager.
            var kpiUnitById = branchYearRowsTracked.ToDictionary(r => r.KpiDefinitionId, r => r.KpiDefinition.Unit);
            await changeLog.LogAllAsync(
                userId,
                branchYearRowsTracked.Select(r => (Tier: 1, Row: r)).Concat(orgChildren.Select(r => (Tier: 2, Row: r)))
                    .Select(x => PublishedLog(x.Row, x.Tier, kpiUnitById.GetValueOrDefault(x.Row.KpiDefinitionId, "?"), x.Row.DepartmentId, year))
                    .ToList(),
                ct);
        }, cancellationToken);

        // told after the commit, so a screen that reloads on the notification reads the published numbers
        var deptNotifyDrafts = new List<NotificationDraft>();
        foreach (var deptId in coveredDeptIds)
        {
            try
            {
                var detail = await departmentService.GetDepartmentAsync(userId, deptId, cancellationToken);
                if (detail.Manager is not null)
                {
                    deptNotifyDrafts.Add(new NotificationDraft(
                        detail.Manager.Id,
                        NotificationType.TargetRevised,
                        "Chỉ tiêu phòng ban đã được phát hành",
                        $"Chỉ tiêu KPI năm {year} của phòng {detail.Name} đã được phát hành. Vui lòng phân bổ chỉ tiêu nhân viên.",
                        NotificationSeverity.Important,
                        NotificationRelatedType.Target,
                        deptId));
                }
            }
            catch (Exception ex) when (ex is NotFoundException or ForbiddenException)
            {
                // Department resolution is best-effort for this notification; never block the publish on it.
            }
        }

        if (deptNotifyDrafts.Count > 0)
        {
            await notifier.TryPublishAsync(deptNotifyDrafts, cancellationToken);
        }

        // 6. Load updated counts and return result
        var now2 = DateTimeOffset.UtcNow;
        var finalBranchYearRows = await uow.TargetAssignments.Query(false)
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriodId
                && t.ParentAssignmentId == null
                && t.SplitDimension == null
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);

        var finalBranchYearIds = finalBranchYearRows.Select(r => r.Id).ToHashSet();

        var finalPeriodChildren = await uow.TargetAssignments.Query(false)
            .Where(t => t.ParentAssignmentId != null && finalBranchYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);

        var finalOrgChildren = await uow.TargetAssignments.Query(false)
            .Where(t => t.ParentAssignmentId != null && finalBranchYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Org
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);

        var finalDeptYearIds = finalOrgChildren.Select(r => r.Id).ToHashSet();

        var finalPeriodGrandchildren = await uow.TargetAssignments.Query(false)
            .Where(t => t.ParentAssignmentId != null && finalDeptYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);

        return new PublishResultDto(
            PublishedAt: now2,
            BranchYearCount: finalBranchYearRows.Count,
            QuarterCount: finalPeriodChildren.Count,
            DepartmentYearCount: finalOrgChildren.Count,
            DepartmentQuarterCount: finalPeriodGrandchildren.Count
        );
    }

    private async Task<QuarterRatiosDto?> LoadFileRatiosAsync(Guid branchId, int year, CancellationToken cancellationToken)
    {
        var auditLog = await uow.AuditLogs.Query(false)
            .AsNoTracking()
            .Where(a => a.EntityName == AuditEntityName && a.EntityId == $"{branchId}:{year}")
            .OrderByDescending(a => a.OccurredAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (auditLog?.NewValues is null)
        {
            return null;
        }

        try
        {
            var doc = JsonDocument.Parse(auditLog.NewValues);
            if (doc.RootElement.TryGetProperty("quarterRatios", out var ratiosElement))
            {
                // The reader stores the quarters as Q1..Q4; older audit rows may use lower case.
                decimal? GetRatio(string key)
                {
                    foreach (var property in ratiosElement.EnumerateObject())
                    {
                        if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase))
                        {
                            return property.Value.GetDecimal();
                        }
                    }

                    return null;
                }

                var q1 = GetRatio("q1");
                var q2 = GetRatio("q2");
                var q3 = GetRatio("q3");
                var q4 = GetRatio("q4");

                if (q1.HasValue && q2.HasValue && q3.HasValue && q4.HasValue)
                {
                    return new QuarterRatiosDto(q1.Value, q2.Value, q3.Value, q4.Value);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // A malformed legacy audit entry only loses the "theo tỷ lệ file" prefill, not the whole screen.
            return null;
        }

        return null;
    }

    // =========================================================================
    // Tier 3: department -> employee allocation (docs/api/TARGET_ALLOCATION_CONTRACT.md, Phase 3)
    // =========================================================================

    /// <summary>
    /// Loads and validates a department-year KPI row (the Tier-3 anchor: pins department + KPI + year).
    /// Throws NotFoundException if not found/invalid, or ForbiddenException if the user lacks department access.
    /// </summary>
    private async Task<(TargetAssignment deptYear, Guid departmentId, int year, Guid yearPeriodId, EvaluationPeriod yearPeriod)>
        LoadAndValidateDeptYearAsync(Guid deptYearId, Guid userId, CancellationToken cancellationToken)
    {
        var deptYear = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Include(t => t.KpiDefinition)
            .Include(t => t.EvaluationPeriod)
            .FirstOrDefaultAsync(t => t.Id == deptYearId, cancellationToken)
            ?? throw new NotFoundException("Department-year target not found.");

        // Must be a department-level (SplitDimension = ORG), year-period assignment with a parent (branch-year row)
        // and no employee (an employee-year row under it has EmployeeId set, not this row itself).
        if (deptYear.SplitDimension != TargetSplitDimension.Org || deptYear.ParentAssignmentId is null
            || deptYear.EmployeeId is not null || deptYear.EvaluationPeriod.PeriodType != PeriodType.Year)
        {
            throw new NotFoundException("Invalid department-year target.");
        }

        if (deptYear.DepartmentId is null)
        {
            throw new NotFoundException("Department-year target must have a department assigned.");
        }

        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, deptYear.DepartmentId, cancellationToken);

        return (deptYear, deptYear.DepartmentId.Value, deptYear.EvaluationPeriod.StartDate.Year, deptYear.EvaluationPeriodId, deptYear.EvaluationPeriod);
    }

    /// <summary>
    /// Splits a department subtree's active employees by KPI eligibility through job-position links.
    /// Positions without KPI links fall back to work-type links.
    /// </summary>
    private Task<(List<Employee> Eligible, List<Employee> Ineligible, string? MostCommonJobPositionName)>
        GetEligibleEmployeesAsync(Guid departmentId, Guid kpiId, EvaluationPeriod year, CancellationToken cancellationToken) =>
        TargetEmployeeEligibility.LoadAsync(uow, departmentId, kpiId, year, clock.GetBusinessToday(), cancellationToken);

    public async Task<EmployeeAllocationDto> GetEmployeeAllocationAsync(Guid deptYearId, Guid userId, CancellationToken cancellationToken)
    {
        var (deptYear, departmentId, year, yearPeriodId, yearPeriod) = await LoadAndValidateDeptYearAsync(deptYearId, userId, cancellationToken);

        var quarterPeriods = await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken);

        return await BuildEmployeeAllocationAsync(deptYear, departmentId, year, yearPeriod, quarterPeriods, cancellationToken);
    }

    /// <summary>
    /// Builds the per-KPI employee allocation grid (one tier below BuildKpiAllocationAsync's department grid).
    /// Shared by GetEmployeeAllocationAsync and GetAllEmployeeAllocationsAsync.
    /// </summary>
    private async Task<EmployeeAllocationDto> BuildEmployeeAllocationAsync(
        TargetAssignment deptYearRow,
        Guid departmentId,
        int year,
        EvaluationPeriod yearPeriod,
        IReadOnlyList<EvaluationPeriod> quarterPeriods,
        CancellationToken cancellationToken)
    {
        var kpi = deptYearRow.KpiDefinition;
        var kpiId = deptYearRow.KpiDefinitionId;
        var aggregation = kpi.AggregationType;

        var quartersByNumber = quarterPeriods
            .Select((p, idx) => (Number: idx + 1, Period: p))
            .ToDictionary(x => x.Number, x => x.Period);

        // Department's own quarter values (SplitDimension = PERIOD, no employee attached).
        var deptQuarterRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId == deptYearRow.Id
                && t.SplitDimension == TargetSplitDimension.Period
                && t.EmployeeId == null
                && t.KpiDefinitionId == kpiId)
            .ToListAsync(cancellationToken);

        var deptQuarterByPeriod = deptQuarterRows.ToDictionary(r => r.EvaluationPeriodId, r => r.TargetValue);

        var deptQ1 = quartersByNumber.TryGetValue(1, out var q1Period) && deptQuarterByPeriod.TryGetValue(q1Period.Id, out var q1Val) ? q1Val : 0m;
        var deptQ2 = quartersByNumber.TryGetValue(2, out var q2Period) && deptQuarterByPeriod.TryGetValue(q2Period.Id, out var q2Val) ? q2Val : 0m;
        var deptQ3 = quartersByNumber.TryGetValue(3, out var q3Period) && deptQuarterByPeriod.TryGetValue(q3Period.Id, out var q3Val) ? q3Val : 0m;
        var deptQ4 = quartersByNumber.TryGetValue(4, out var q4Period) && deptQuarterByPeriod.TryGetValue(q4Period.Id, out var q4Val) ? q4Val : 0m;
        if (!aggregation.IsSplit())
        {
            deptQ1 = deptQ2 = deptQ3 = deptQ4 = deptYearRow.TargetValue;
        }

        var department = await uow.Departments.Query(false).AsNoTracking().FirstAsync(d => d.Id == departmentId, cancellationToken);

        // Eligible employees (hold a responsible position for this KPI) and locked (ineligible) employees.
        var (eligibleEmployees, ineligibleEmployees, _) = await GetEligibleEmployeesAsync(departmentId, kpiId, yearPeriod, cancellationToken);
        var eligibleEmployeeIds = eligibleEmployees.Select(e => e.Id).ToHashSet();

        var lockedEmployees = ineligibleEmployees
            .Select(e => new EmployeeAllocationMetadataDto(e.Id, e.FullName, "not_responsible_position"))
            .ToList();

        // Existing employee-year rows for this KPI under this department-year row.
        var employeeYearRows = (await LoadEmployeeYearsAsync(deptYearRow.Id, cancellationToken)).Employees
            .Where(t => eligibleEmployeeIds.Contains(t.EmployeeId!.Value)).ToList();

        var employeeYearByEmployeeId = employeeYearRows.ToDictionary(r => r.EmployeeId!.Value, r => r);

        var employeeYearIds = employeeYearRows.Select(r => r.Id).ToHashSet();
        var employeeQuarterRows = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.SplitDimension == TargetSplitDimension.Period
                && t.KpiDefinitionId == kpiId
                && t.ParentAssignmentId != null && employeeYearIds.Contains(t.ParentAssignmentId.Value))
            .ToListAsync(cancellationToken);

        var employeeQuarterByEmployeeAndPeriod = employeeQuarterRows
            .GroupBy(r => (r.ParentAssignmentId!.Value, r.EvaluationPeriodId))
            .ToDictionary(g => g.Key, g => g.FirstOrDefault()?.TargetValue ?? 0m);

        // Previous year values and actuals per employee.
        var previousYearValuesByEmployee = new Dictionary<Guid, decimal>();
        var previousYearActualByEmployee = new Dictionary<Guid, decimal>();
        var previousYearPeriod = await uow.EvaluationPeriods.GetYearAsync(year - 1, cancellationToken);

        // The department's own previous-year target for this KPI, so the whole-year figure can show the change.
        decimal? departmentPreviousYear = null;
        if (previousYearPeriod is not null)
        {
            var previousDepartmentYear = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.SplitDimension == TargetSplitDimension.Org
                    && t.EmployeeId == null && t.DepartmentId == departmentId
                    && t.KpiDefinitionId == kpiId
                    && t.Status == TargetAssignmentStatus.Active
                    && t.EvaluationPeriodId == previousYearPeriod.Id)
                .Select(t => (decimal?)t.TargetValue)
                .FirstOrDefaultAsync(cancellationToken);
            departmentPreviousYear = previousDepartmentYear > 0 ? previousDepartmentYear : null;
        }

        if (previousYearPeriod is not null && eligibleEmployeeIds.Count > 0)
        {
            var prevEmployeeYearRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.SplitDimension == TargetSplitDimension.Org
                    && t.EmployeeId != null && eligibleEmployeeIds.Contains(t.EmployeeId.Value)
                    && t.KpiDefinitionId == kpiId
                    && t.Status == TargetAssignmentStatus.Active
                    && t.EvaluationPeriodId == previousYearPeriod.Id)
                .ToListAsync(cancellationToken);

            foreach (var row in prevEmployeeYearRows)
            {
                previousYearValuesByEmployee[row.EmployeeId!.Value] = row.TargetValue;
            }

            if (prevEmployeeYearRows.Count > 0)
            {
                var rootToEmployee = prevEmployeeYearRows.ToDictionary(r => r.Id, r => r.EmployeeId!.Value);
                var treeIds = new HashSet<Guid>(rootToEmployee.Keys);
                var idToRootId = rootToEmployee.Keys.ToDictionary(id => id, id => id);
                var currentLevelIds = rootToEmployee.Keys.ToList();

                while (currentLevelIds.Count > 0)
                {
                    var children = await uow.TargetAssignments.Query(false)
                        .AsNoTracking()
                        .Where(t => t.ParentAssignmentId != null && currentLevelIds.Contains(t.ParentAssignmentId.Value))
                        .Select(t => new { t.Id, t.ParentAssignmentId })
                        .ToListAsync(cancellationToken);

                    if (children.Count == 0)
                    {
                        break;
                    }

                    var nextLevelIds = new List<Guid>();
                    foreach (var child in children)
                    {
                        if (idToRootId.TryGetValue(child.ParentAssignmentId!.Value, out var rootId))
                        {
                            idToRootId[child.Id] = rootId;
                            treeIds.Add(child.Id);
                            nextLevelIds.Add(child.Id);
                        }
                    }

                    currentLevelIds = nextLevelIds;
                }

                var treeIdList = treeIds.ToList();
                var actualRows = await uow.ActualProgresses.Query(false)
                    .AsNoTracking()
                    .Where(a => a.Status == ActualProgressStatus.Valid
                        && treeIdList.Contains(a.TargetAssignmentId)
                        && a.ProgressDate >= previousYearPeriod.StartDate
                        && a.ProgressDate <= previousYearPeriod.EndDate)
                    .Select(a => new { a.Id, a.TargetAssignmentId, a.Value, a.Denominator })
                    .ToListAsync(cancellationToken);
                var cifs = KpiDistinctCustomerReader.Applies(kpi)
                    ? await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false),
                        actualRows.Select(a => new DistinctProgressRow(a.Id, rootToEmployee[idToRootId[a.TargetAssignmentId]], a.Value)).ToList(), cancellationToken)
                    : null;

                foreach (var group in actualRows.GroupBy(a => rootToEmployee[idToRootId[a.TargetAssignmentId]]))
                {
                    // EX06B: the employee's last-year distinct customers; missing CIF evidence leaves no figure, not 0.
                    var value = cifs is not null
                        ? KpiDistinctCustomerReader.Count(group.Select(x => new DistinctProgressRow(x.Id, group.Key, x.Value)).ToList(), cifs,
                            previousYearPeriod.Status == PeriodStatus.Closed).Actual.Actual
                        : SetupActual(kpi, group.Select(x => (x.Value, x.Denominator)));
                    if (value is { } v)
                    {
                        previousYearActualByEmployee[group.Key] = v;
                    }
                }
            }
        }

        // Build employee rows and totals.
        var employeeRows = new List<EmployeeAllocationRowDto>();
        decimal totalsYear = 0m, totalsQ1 = 0m, totalsQ2 = 0m, totalsQ3 = 0m, totalsQ4 = 0m;

        foreach (var emp in eligibleEmployees)
        {
            var empYear = employeeYearByEmployeeId.TryGetValue(emp.Id, out var empYearRow) ? empYearRow.TargetValue : 0m;
            decimal GetQuarter(int number)
            {
                if (!quartersByNumber.TryGetValue(number, out var period) || !employeeYearByEmployeeId.TryGetValue(emp.Id, out var yearRow))
                {
                    return 0m;
                }

                return employeeQuarterByEmployeeAndPeriod.TryGetValue((yearRow.Id, period.Id), out var val) ? val : 0m;
            }

            var empQ1 = GetQuarter(1);
            var empQ2 = GetQuarter(2);
            var empQ3 = GetQuarter(3);
            var empQ4 = GetQuarter(4);

            decimal? prevYear = previousYearValuesByEmployee.TryGetValue(emp.Id, out var pv) && pv > 0 ? pv : null;
            decimal? prevYearActual = previousYearActualByEmployee.TryGetValue(emp.Id, out var pva) ? pva : null;

            var matched = empYear > 0 && QuartersMatch(aggregation, empYear, [empQ1, empQ2, empQ3, empQ4]);

            employeeRows.Add(new EmployeeAllocationRowDto(
                EmployeeId: emp.Id,
                EmployeeName: emp.FullName,
                JobPositionName: emp.JobPosition.Title,
                Year: empYear,
                Q1: empQ1,
                Q2: empQ2,
                Q3: empQ3,
                Q4: empQ4,
                PreviousYear: prevYear,
                PreviousYearActual: prevYearActual,
                Matched: matched));

            totalsYear += empYear;
            totalsQ1 += empQ1;
            totalsQ2 += empQ2;
            totalsQ3 += empQ3;
            totalsQ4 += empQ4;
        }

        return new EmployeeAllocationDto(
            DeptYearId: deptYearRow.Id,
            KpiId: kpiId,
            KpiName: kpi.Name,
            Unit: kpi.Unit,
            DepartmentId: departmentId,
            DepartmentName: department.Name,
            Status: deptYearRow.Status.ToString().ToUpperInvariant(),
            Department: new DepartmentTargetValuesDto(deptYearRow.TargetValue, deptQ1, deptQ2, deptQ3, deptQ4, departmentPreviousYear),
            Employees: employeeRows,
            Totals: new AllocationTotalsDto(totalsYear, totalsQ1, totalsQ2, totalsQ3, totalsQ4),
            Remaining: new AllocationRemainingDto(
                deptYearRow.TargetValue - totalsYear, deptQ1 - totalsQ1, deptQ2 - totalsQ2, deptQ3 - totalsQ3, deptQ4 - totalsQ4),
            LockedEmployees: lockedEmployees);
    }

    /// <summary>The employee-year rows under a department-year, directly or through its teams, and the rows of those teams.</summary>
    private async Task<(List<TargetAssignment> Employees, List<TargetAssignment> Teams)> LoadEmployeeYearsAsync(Guid deptYearId, CancellationToken ct)
    {
        var employees = new List<TargetAssignment>();
        var teams = new List<TargetAssignment>();
        for (var parents = new List<Guid> { deptYearId }; parents.Count > 0;)
        {
            var level = await uow.TargetAssignments.Query(false)
                .Where(t => t.ParentAssignmentId != null && parents.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Org && t.Status != TargetAssignmentStatus.Superseded)
                .ToListAsync(ct);
            employees.AddRange(level.Where(t => t.EmployeeId != null));
            teams.AddRange(level.Where(t => t.EmployeeId == null));
            parents = level.Where(t => t.EmployeeId == null).Select(t => t.Id).ToList();
        }

        return (employees, teams);
    }

    public async Task<PublishEmployeesResultDto> PublishEmployeesAsync(Guid deptYearId, Guid userId, CancellationToken cancellationToken)
    {
        var (deptYear, departmentId, year, yearPeriodId, yearPeriod) = await LoadAndValidateDeptYearAsync(deptYearId, userId, cancellationToken);

        if (deptYear.Status != TargetAssignmentStatus.Active)
        {
            throw new ConflictException(
                "Chỉ tiêu phòng ban (cấp 2) chưa được phát hành nên chưa thể phát hành chỉ tiêu nhân viên.",
                ErrorCodes.TargetTierNotPublished);
        }

        var deptYearRows = await uow.TargetAssignments.Query(false)
            .Include(t => t.KpiDefinition)
            .Where(t => t.DepartmentId == departmentId
                && t.EvaluationPeriodId == yearPeriodId
                && t.SplitDimension == TargetSplitDimension.Org
                && t.EmployeeId == null
                && t.ParentAssignmentId != null
                && t.Status == TargetAssignmentStatus.Active)
            .ToListAsync(cancellationToken);

        var blockers = new List<string>();
        var allEmployeeYearRows = new List<TargetAssignment>();
        var allEmployeeQuarterRows = new List<TargetAssignment>();
        var unassignedRows = new List<TargetAssignment>();

        foreach (var row in deptYearRows)
        {
            var (eligibleEmployees, _, _) = await GetEligibleEmployeesAsync(departmentId, row.KpiDefinitionId, yearPeriod, cancellationToken);
            var eligibleIds = eligibleEmployees.Select(e => e.Id).ToHashSet();

            var (employeeYearRows, _) = await LoadEmployeeYearsAsync(row.Id, cancellationToken);

            if (eligibleIds.Count == 0)
            {
                // No one is responsible for this KPI in this department: nothing to publish, not a blocker.
                continue;
            }

            // An employee without a number (or with 0 on an additive KPI) is not assigned this KPI: no target row is
            // published for them. Only the assigned employees must add up to the department number.
            var additive = row.KpiDefinition.AggregationType.IsSplit();
            // A draft left by someone who is no longer responsible (gone before the year was sent) is dropped the same way.
            var zeroRows = employeeYearRows.Where(r => IsUnassigned(r, row.KpiDefinition)
                || (r.Status == TargetAssignmentStatus.Draft && !eligibleIds.Contains(r.EmployeeId!.Value))).ToList();
            employeeYearRows = employeeYearRows.Except(zeroRows).ToList();
            var sum = employeeYearRows.Sum(r => r.TargetValue);

            if (employeeYearRows.Count == 0 && row.TargetValue != 0 || additive && sum != row.TargetValue)
            {
                blockers.Add(additive && sum > row.TargetValue
                    ? $"{row.KpiDefinition.Name}: tổng chỉ tiêu chính vượt số phòng ({sum}/{row.TargetValue}); phần giao vượt hãy chuyển sang chỉ tiêu phụ."
                    : $"{row.KpiDefinition.Name}: chưa giao đủ chỉ tiêu nhân viên (tổng {sum}/{row.TargetValue}).");
                continue;
            }

            if (!additive && employeeYearRows.Any(r => r.Status == TargetAssignmentStatus.Draft
                && TargetValueRules.IsEasier(row.KpiDefinition.Direction, r.TargetValue, row.TargetValue)))
            {
                blockers.Add($"{row.KpiDefinition.Name}: có nhân viên được giao dễ hơn chỉ tiêu phòng ({row.TargetValue:0.####}). Gửi theo mức của phòng, sau đó xin Giám đốc chi nhánh duyệt ở Điều chỉnh chỉ tiêu.");
                continue;
            }

            var employeeYearIds = employeeYearRows.Select(r => r.Id).ToHashSet();
            var employeeQuarterRows = await uow.TargetAssignments.Query(false)
                .Where(t => t.SplitDimension == TargetSplitDimension.Period
                    && t.KpiDefinitionId == row.KpiDefinitionId
                    && t.ParentAssignmentId != null && employeeYearIds.Contains(t.ParentAssignmentId.Value))
                .ToListAsync(cancellationToken);

            var aggregation = row.KpiDefinition.AggregationType;
            var quarterByEmployeeYear = employeeQuarterRows
                .GroupBy(r => r.ParentAssignmentId!.Value)
                .ToDictionary(g => g.Key, g => g.ToList());

            // what was sent already may differ by quarter (a level changed later, a balance)
            var anyMismatch = employeeYearRows.Where(r => r.Status == TargetAssignmentStatus.Draft).Any(empYear =>
            {
                var quarters = quarterByEmployeeYear.TryGetValue(empYear.Id, out var q) ? q.OrderBy(x => x.EffectiveFrom).Select(x => x.TargetValue).ToList() : [];
                return quarters.Count != 4 || !QuartersMatch(aggregation, empYear.TargetValue, quarters);
            });

            if (anyMismatch)
            {
                blockers.Add($"{row.KpiDefinition.Name}: chỉ tiêu quý của nhân viên chưa khớp chỉ tiêu năm.");
                continue;
            }

            allEmployeeYearRows.AddRange(employeeYearRows);
            allEmployeeQuarterRows.AddRange(employeeQuarterRows);
            if (zeroRows.Count > 0)
            {
                var zeroIds = zeroRows.Select(r => r.Id).ToHashSet();
                unassignedRows.AddRange(await uow.TargetAssignments.Query(false)
                    .Where(t => t.ParentAssignmentId != null && zeroIds.Contains(t.ParentAssignmentId.Value))
                    .ToListAsync(cancellationToken));
                unassignedRows.AddRange(zeroRows);
            }
        }

        // secondary (DM stretch) rows are published with the primary ones; only their own quarters must add up
        var deptYearIds = deptYearRows.Select(r => r.Id).ToList();
        var secondaryYears = await uow.TargetAssignments.Query(false)
            .IgnoreQueryFilters()
            .Include(t => t.KpiDefinition)
            .Where(t => t.TargetKind == TargetKinds.Secondary && t.ParentAssignmentId != null
                && deptYearIds.Contains(t.ParentAssignmentId.Value) && t.Status == TargetAssignmentStatus.Draft)
            .ToListAsync(cancellationToken);
        var secondaryYearIds = secondaryYears.Select(r => r.Id).ToList();
        var secondaryQuarters = await uow.TargetAssignments.Query(false)
            .IgnoreQueryFilters()
            .Where(t => t.TargetKind == TargetKinds.Secondary && t.ParentAssignmentId != null
                && secondaryYearIds.Contains(t.ParentAssignmentId.Value))
            .ToListAsync(cancellationToken);
        foreach (var secondary in secondaryYears)
        {
            var quarters = secondaryQuarters.Where(q => q.ParentAssignmentId == secondary.Id).ToList();
            if (quarters.Count > 0
                && secondary.KpiDefinition.AggregationType.Total(quarters.OrderBy(q => q.EffectiveFrom).Select(q => q.TargetValue)) != secondary.TargetValue)
            {
                blockers.Add($"{secondary.KpiDefinition.Code}: các quý của chỉ tiêu phụ chưa khớp số năm.");
            }
        }

        if (blockers.Count > 0)
        {
            throw new BusinessRuleException(ErrorCodes.TargetEmployeePublishBlocked, null, 422, blockers);
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;

            // children (quarters) are listed before their 0 year row
            uow.TargetAssignments.RemoveRange(unassignedRows);

            foreach (var row in secondaryYears.Concat(secondaryQuarters))
            {
                row.Status = TargetAssignmentStatus.Active;
                row.ApprovedAt = now;
            }

            foreach (var row in allEmployeeYearRows)
            {
                row.Status = TargetAssignmentStatus.Active;
                row.ApprovedAt = now;
            }

            foreach (var row in allEmployeeQuarterRows)
            {
                row.Status = TargetAssignmentStatus.Active;
                row.ApprovedAt = now;
            }

            await uow.SaveChangesAsync(ct);

            var auditLog = new AuditLog
            {
                Id = Guid.NewGuid(),
                EntityName = "EmployeeTargetPublish",
                EntityId = $"{departmentId}:{year}",
                Action = "Publish",
                NewValues = JsonSerializer.Serialize(new
                {
                    employeeYearCount = allEmployeeYearRows.Count,
                    employeeQuarterCount = allEmployeeQuarterRows.Count
                }),
                ActorId = userId,
                OccurredAt = now
            };

            await uow.AuditLogs.AddAsync(auditLog, ct);
            await uow.SaveChangesAsync(ct);

            // Target Allocation v3 (D10, D20): create a PENDING ack for every newly-published employee that
            // does not already have one for this year, and record a PUBLISH change-log entry per KPI.
            var coveredEmployeeIds = allEmployeeYearRows.Select(r => r.EmployeeId!.Value).Distinct().ToList();
            var existingAckEmployeeIds = await uow.EmployeeTargetAcks.Query(false)
                .Where(a => a.Year == year && coveredEmployeeIds.Contains(a.EmployeeId))
                .Select(a => a.EmployeeId)
                .ToListAsync(ct);

            foreach (var employeeId in coveredEmployeeIds.Except(existingAckEmployeeIds))
            {
                await uow.EmployeeTargetAcks.AddAsync(new EmployeeTargetAck
                {
                    Id = Guid.NewGuid(),
                    EmployeeId = employeeId,
                    Year = year,
                    Status = EmployeeTargetAckStatus.Pending,
                    CreatedAt = now,
                    UpdatedAt = now
                }, ct);
            }

            await uow.SaveChangesAsync(ct);

            await changeLog.LogAllAsync(
                userId, allEmployeeYearRows.Select(r => PublishedLog(r, 3, r.KpiDefinition.Unit, departmentId, year)).ToList(), ct);
        }, cancellationToken);

        // D20: persist a notification for every employee newly covered by this publish.
        var publishDrafts = allEmployeeYearRows.Select(r => r.EmployeeId!.Value).Distinct()
            .Select(employeeId => new NotificationDraft(
                employeeId,
                NotificationType.TargetRevised,
                "Chỉ tiêu năm đã được phát hành",
                $"Chỉ tiêu KPI năm {year} của bạn đã được phát hành. Vui lòng xác nhận.",
                NotificationSeverity.Important,
                NotificationRelatedType.Target,
                null))
            .ToList();
        if (publishDrafts.Count > 0)
        {
            await notifier.TryPublishAsync(publishDrafts, cancellationToken);
        }

        await NotifyBranchAsync(
            departmentId, NotificationSeverity.Important, "đã giao chỉ tiêu cho nhân viên",
            $"Chỉ tiêu năm {year} của phòng đã được chia đủ và gửi cho nhân viên xác nhận.", cancellationToken);

        return new PublishEmployeesResultDto(
            PublishedAt: DateTimeOffset.UtcNow,
            DepartmentId: departmentId,
            Year: year,
            EmployeeYearCount: allEmployeeYearRows.Count,
            EmployeeQuarterCount: allEmployeeQuarterRows.Count);
    }

    /// <summary>Tells the branch managers what a department did with its employees' targets ("&lt;department&gt; &lt;what&gt;").</summary>
    private async Task NotifyBranchAsync(
        Guid departmentId, NotificationSeverity severity, string what, string body, CancellationToken cancellationToken)
    {
        var department = await uow.Departments.Query(false).AsNoTracking()
            .Where(d => d.Id == departmentId)
            .Select(d => new { d.Name, d.ParentDepartmentId })
            .FirstOrDefaultAsync(cancellationToken);
        if (department?.ParentDepartmentId is not { } branchId)
        {
            return;
        }

        var managers = await NotificationRecipients.ManagersOfBranchAsync(uow.Employees.Query(false), branchId, cancellationToken);
        await notifier.TryPublishAsync(
            managers.Select(id => new NotificationDraft(
                id,
                NotificationType.TargetRevised,
                $"{department.Name} {what}",
                body,
                severity,
                NotificationRelatedType.Target,
                branchId)).ToList(),
            cancellationToken);
    }

    // =========================================================================
    // Mid-term adjustment (Target Allocation v3, D12/D13): the only way to change a published target.
    // Reuses the Save*/Publish validations above, but requires the target rows to already be ACTIVE and writes
    // through versioning (SUPERSEDED + Version+1, docs/api/TARGET_ALLOCATION_CONTRACT.md R4) instead of an in-place
    // update, with an ADJUST change-log entry per changed row.
    // =========================================================================

    private async Task<Employee?> ResolveChangedByEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        await uow.Employees.Query(false)
            .AsNoTracking()
            .Where(e => e.Id == userId || (e.Account != null && e.Account.Id == userId))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<EmployeeAllocationDto> AdjustEmployeeAllocationAsync(Guid deptYearId, AdjustEmployeeAllocationRequest request, Guid userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ChangeReason))
        {
            throw new ValidationException("Lý do điều chỉnh (changeReason) là bắt buộc.");
        }

        var (deptYear, departmentId, year, yearPeriodId, yearPeriod) = await LoadAndValidateDeptYearAsync(deptYearId, userId, cancellationToken);

        if (deptYear.Status != TargetAssignmentStatus.Active)
        {
            throw new ConflictException(
                "Chỉ tiêu phòng ban (cấp 2) chưa được phát hành.",
                ErrorCodes.TargetTierNotPublished);
        }

        var aggregation = deptYear.KpiDefinition.AggregationType;
        var kpiId = deptYear.KpiDefinitionId;
        var quarterPeriods = await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken);

        var (eligibleEmployees, _, _) = await GetEligibleEmployeesAsync(departmentId, kpiId, yearPeriod, cancellationToken);
        var eligibleEmployeeIds = eligibleEmployees.Select(e => e.Id).ToHashSet();
        var employeeNameById = eligibleEmployees.ToDictionary(e => e.Id, e => e.FullName);

        // Accepts ACTIVE rows (adjusting an already-published allocation) and DRAFT rows left by a tier-2 BM
        // adjustment that reopened this department's tier 3 as mismatched (D13) — both count as "already
        // published for this KPI" for the purposes of this endpoint; only a never-published KPI (no row at all,
        // or only SUPERSEDED history) is rejected below.
        var (existingEmployeeYearRows, teams) = await LoadEmployeeYearsAsync(deptYear.Id, cancellationToken);

        // a KPI nobody had when the year was sent is given for the first time here; before that, it goes with the draft
        var firstTime = existingEmployeeYearRows.Count == 0;
        if (firstTime && !await uow.TargetAssignments.Query(false).AnyAsync(
            t => t.EmployeeId != null && t.EvaluationPeriodId == yearPeriodId && t.SplitDimension == TargetSplitDimension.Org
                && t.Status == TargetAssignmentStatus.Active
                && (t.ParentAssignment!.DepartmentId == departmentId || t.ParentAssignment.Department!.ParentDepartmentId == departmentId),
            cancellationToken))
        {
            throw new ConflictException(
                "Chỉ tiêu nhân viên cho KPI này chưa được phát hành; chưa cần điều chỉnh giữa kỳ, hãy dùng lưu thông thường.",
                ErrorCodes.TargetInvalidState);
        }

        var employeeYearByEmployeeId = existingEmployeeYearRows.ToDictionary(r => r.EmployeeId!.Value, r => r);

        var requestEmployeeIds = request.Employees.Select(e => e.EmployeeId).ToList();
        if (requestEmployeeIds.Count != requestEmployeeIds.Distinct().Count())
        {
            throw new ValidationException("Duplicate EmployeeId in request.");
        }

        if (!firstTime && !requestEmployeeIds.ToHashSet().SetEquals(employeeYearByEmployeeId.Keys))
        {
            throw new ValidationException(
                "Yêu cầu điều chỉnh phải gồm đầy đủ các nhân viên đang được giao chỉ tiêu cho KPI này (không thêm/bớt).");
        }

        foreach (var empReq in request.Employees)
        {
            if (empReq.Year < 0 || empReq.Q1 < 0 || empReq.Q2 < 0 || empReq.Q3 < 0 || empReq.Q4 < 0)
            {
                throw new ValidationException("All allocation values must be >= 0.");
            }

            TargetValueRules.EnsureValid(deptYear.KpiDefinition, empReq.Year);
        }

        decimal requestedYearTotal = 0m;
        var quarterMismatches = new List<string>();
        foreach (var empReq in request.Employees)
        {
            requestedYearTotal += empReq.Year;
            if (!QuartersMatch(aggregation, empReq.Year, [empReq.Q1, empReq.Q2, empReq.Q3, empReq.Q4]))
            {
                var empName = employeeNameById.GetValueOrDefault(empReq.EmployeeId, empReq.EmployeeId.ToString());
                quarterMismatches.Add(IsPeriodAdditive(aggregation)
                    ? $"Nhân viên {empName}: tổng 4 quý = {empReq.Q1 + empReq.Q2 + empReq.Q3 + empReq.Q4}, chỉ tiêu năm = {empReq.Year}."
                    : aggregation.IsSplit()
                    ? $"Nhân viên {empName}: quý 4 = {empReq.Q4}, chỉ tiêu năm = {empReq.Year}."
                    : $"Nhân viên {empName}: mỗi quý phải bằng chỉ tiêu năm = {empReq.Year}.");
            }
        }

        if (aggregation.IsSplit() && requestedYearTotal != deptYear.TargetValue)
        {
            throw new BusinessRuleException(
                ErrorCodes.TargetEmployeeAllocationSumMismatch, null, 422,
                [$"Tổng chỉ tiêu các nhân viên = {requestedYearTotal}, chỉ tiêu phòng = {deptYear.TargetValue}."]);
        }

        if (quarterMismatches.Count > 0)
        {
            throw new BusinessRuleException(ErrorCodes.TargetEmployeeQuarterSumMismatch, null, 422, quarterMismatches);
        }

        // each person against the department: an easier level than now needs the branch manager
        if (!aggregation.IsSplit() && request.Employees.Any(e =>
            TargetValueRules.IsEasier(deptYear.KpiDefinition.Direction, e.Year, deptYear.TargetValue)
            && (firstTime || TargetValueRules.IsEasier(deptYear.KpiDefinition.Direction, e.Year, employeeYearByEmployeeId[e.EmployeeId].TargetValue))))
        {
            throw new ConflictException(
                $"{deptYear.KpiDefinition.Name}: dễ hơn chỉ tiêu phòng phải được Giám đốc chi nhánh duyệt, hãy gửi ở Điều chỉnh chỉ tiêu.", ErrorCodes.TargetInvalidState);
        }

        var today = clock.GetBusinessToday();
        var employeeYearIds = existingEmployeeYearRows.Select(r => r.Id).ToList();
        var existingEmployeeQuarterRows = await uow.TargetAssignments.Query(false)
            .Where(t => t.SplitDimension == TargetSplitDimension.Period && t.KpiDefinitionId == kpiId
                && t.ParentAssignmentId != null && employeeYearIds.Contains(t.ParentAssignmentId.Value)
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(cancellationToken);
        var employeeQuarterByEmployeeAndPeriod = existingEmployeeQuarterRows
            .GroupBy(r => (r.ParentAssignmentId!.Value, r.EvaluationPeriodId))
            .ToDictionary(g => g.Key, g => g.First());
        var levelMonths = new List<TargetAssignment>();
        if (!IsPeriodAdditive(aggregation))
        {
            // a level may hang from the row of the same period above it (PlanTree.LevelRowsAsync), down to the employee
            var units = teams.Select(t => t.DepartmentId!.Value).Append(departmentId).Distinct().ToList();
            var levels = await uow.TargetAssignments.Query(false)
                .Include(t => t.EvaluationPeriod)
                .Where(t => t.KpiDefinitionId == kpiId && t.EmployeeId != null && requestEmployeeIds.Contains(t.EmployeeId.Value)
                    && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active
                    && (t.EvaluationPeriod.PeriodType == PeriodType.Quarter || t.EvaluationPeriod.PeriodType == PeriodType.Month)
                    && t.EvaluationPeriod.StartDate >= yearPeriod.StartDate && t.EvaluationPeriod.EndDate <= yearPeriod.EndDate
                    && t.ParentAssignment!.DepartmentId != null && units.Contains(t.ParentAssignment.DepartmentId.Value))
                .ToListAsync(cancellationToken);
            foreach (var level in levels.Where(t => t.EvaluationPeriod.PeriodType == PeriodType.Quarter))
            {
                employeeQuarterByEmployeeAndPeriod.TryAdd((employeeYearByEmployeeId[level.EmployeeId!.Value].Id, level.EvaluationPeriodId), level);
            }

            levelMonths = levels.Where(t => t.EvaluationPeriod.PeriodType == PeriodType.Month).OrderBy(t => t.EvaluationPeriod.StartDate).ToList();
        }

        TargetAssignment? StoredQuarter(Guid employeeId, int i) =>
            firstTime ? null : employeeQuarterByEmployeeAndPeriod.GetValueOrDefault((employeeYearByEmployeeId[employeeId].Id, quarterPeriods[i].Id));

        var changedRequests = request.Employees
            .Where(e => firstTime || employeeYearByEmployeeId[e.EmployeeId].TargetValue != e.Year
                || QuarterValues(e).Where((v, i) => (StoredQuarter(e.EmployeeId, i)?.TargetValue ?? 0m) != v).Any())
            .ToList();

        // someone who left or changed departments keeps their numbers; only the others can get new ones
        if (changedRequests.Find(e => !eligibleEmployeeIds.Contains(e.EmployeeId)) is { } gone)
        {
            var code = await uow.Employees.Query(false).AsNoTracking()
                .Where(e => e.Id == gone.EmployeeId).Select(e => e.EmployeeCode).FirstOrDefaultAsync(cancellationToken);
            throw new BusinessRuleException(
                ErrorCodes.TargetEmployeeNotEligible,
                $"Nhân viên {code} không còn phụ trách KPI này: giữ nguyên số của họ, phần còn lại chuyển ở Chuyển chỉ tiêu.",
                422);
        }

        foreach (var empReq in changedRequests)
        {
            var quarterValues = QuarterValues(empReq);
            for (var i = 0; i < 4; i++)
            {
                var quarter = quarterPeriods[i];
                var isLocked = quarter.Status != PeriodStatus.Open || (quarter.EndDate < today && !firstTime);
                if (isLocked && (StoredQuarter(empReq.EmployeeId, i)?.TargetValue ?? 0m) != quarterValues[i])
                {
                    throw new ConflictException($"Quý {i + 1} đã khóa, không thể điều chỉnh.", ErrorCodes.PeriodLocked);
                }
            }
        }

        // numbers only moving between employees in the running quarter need the branch manager
        var running = quarterPeriods.ToList().FindIndex(q => q.StartDate <= today && q.EndDate >= today);
        if (running >= 0 && aggregation.IsSplit())
        {
            var moved = request.Employees.Select(e => QuarterValues(e)[running] - (StoredQuarter(e.EmployeeId, running)?.TargetValue ?? 0m)).ToList();
            if (moved.Any(v => v != 0) && moved.Sum() == 0)
            {
                throw new ConflictException(
                    $"{deptYear.KpiDefinition.Name}: đổi giữa nhân viên trong quý {running + 1} đang chạy làm ở Điều chỉnh chỉ tiêu.",
                    ErrorCodes.TargetInvalidState);
            }
        }

        var monthsByQuarter = await LoadMonthsAsync(existingEmployeeQuarterRows.Select(r => r.Id).ToList(), cancellationToken);
        List<TargetAssignment> MonthsOf(TargetAssignment quarter) => monthsByQuarter[quarter.Id].ToList() is { Count: > 0 } own
            ? own
            : levelMonths.Where(m => m.EmployeeId == quarter.EmployeeId && m.EvaluationPeriod.ParentPeriodId == quarter.EvaluationPeriodId).ToList();
        var teamPeriods = await LoadTeamPeriodsAsync(aggregation.IsSplit() ? teams : [], cancellationToken);
        var newMonths = new Dictionary<Guid, decimal[]>();
        foreach (var empReq in changedRequests)
        {
            for (var i = 0; i < 4; i++)
            {
                if (StoredQuarter(empReq.EmployeeId, i) is { } stored && MonthsOf(stored) is { Count: > 0 } months)
                {
                    newMonths[stored.Id] = MonthsAfter(deptYear.KpiDefinition, i + 1, months, QuarterValues(empReq)[i] - stored.TargetValue, today);
                }
            }
        }

        var changedByEmployee = await ResolveChangedByEmployeeAsync(userId, cancellationToken);
        var reconfirmEmployeeIds = changedRequests.Select(e => e.EmployeeId).ToList();

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;

            // the next version of a row (or its first one) under a new parent; the old one is superseded
            async Task<TargetAssignment> ReplaceAsync(TargetAssignment? old, Guid employeeId, Guid parentId, Guid periodId, TargetSplitDimension split, decimal value)
            {
                if (old is not null)
                {
                    old.Status = TargetAssignmentStatus.Superseded;
                    old.EffectiveTo = today < old.EffectiveFrom ? old.EffectiveFrom : today;
                    old.UpdatedAt = now;
                }

                var row = new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    ParentAssignmentId = parentId,
                    EmployeeId = employeeId,
                    KpiDefinitionId = kpiId,
                    EvaluationPeriodId = periodId,
                    TargetValue = value,
                    SplitDimension = split,
                    Status = TargetAssignmentStatus.Active,
                    Version = (old?.Version ?? 0) + 1,
                    AssignedAt = now,
                    ApprovedAt = now,
                    ChangeReason = request.ChangeReason,
                    CreatedAt = now,
                    UpdatedAt = now,
                    EffectiveFrom = old is not null && today < old.EffectiveFrom ? old.EffectiveFrom : today,
                    PreviousVersionId = old?.Id,
                    ChangedByEmployeeId = changedByEmployee?.Id
                };
                await uow.TargetAssignments.AddAsync(row, ct);
                return row;
            }

            // the teams between an employee and the department take the same difference, so their children still add up to them
            void AddToTeams(TargetAssignment? empYear, Guid periodId, decimal delta)
            {
                for (var team = teams.Find(t => t.Id == empYear?.ParentAssignmentId); team is not null; team = teams.Find(t => t.Id == team.ParentAssignmentId))
                {
                    if (delta != 0 && teamPeriods.TryGetValue((team.Id, periodId), out var row))
                    {
                        row.TargetValue += delta;
                        row.ChangeReason = request.ChangeReason;
                        row.UpdatedAt = now;
                    }
                }
            }

            foreach (var empReq in changedRequests)
            {
                var empYearRow = employeeYearByEmployeeId.GetValueOrDefault(empReq.EmployeeId);
                var quarterValues = QuarterValues(empReq);
                var oldYear = empYearRow?.TargetValue;
                var newEmpYearRow = await ReplaceAsync(
                    empYearRow, empReq.EmployeeId, empYearRow?.ParentAssignmentId ?? deptYear.Id, yearPeriodId, TargetSplitDimension.Org, empReq.Year);
                AddToTeams(empYearRow, yearPeriodId, empReq.Year - (oldYear ?? 0m));

                if (oldYear != empReq.Year)
                {
                    await changeLog.LogAsync(
                        userId, TargetChangeLogAction.Adjust, tier: 3, kpiId: kpiId,
                        unit: deptYear.KpiDefinition.Unit, period: "YEAR",
                        oldValue: oldYear, newValue: empReq.Year, basis: "MANUAL",
                        employeeId: empReq.EmployeeId, departmentId: departmentId, year: year, cancellationToken: ct);
                }

                for (var i = 0; i < 4; i++)
                {
                    var existingQuarter = StoredQuarter(empReq.EmployeeId, i);
                    var oldQuarterValue = existingQuarter?.TargetValue ?? 0m;
                    var newQuarter = await ReplaceAsync(
                        existingQuarter, empReq.EmployeeId, newEmpYearRow.Id, quarterPeriods[i].Id, TargetSplitDimension.Period, quarterValues[i]);
                    AddToTeams(empYearRow, quarterPeriods[i].Id, quarterValues[i] - oldQuarterValue);
                    if (existingQuarter is not null && newMonths.TryGetValue(existingQuarter.Id, out var monthValues))
                    {
                        foreach (var (month, value) in MonthsOf(existingQuarter).Zip(monthValues))
                        {
                            AddToTeams(empYearRow, month.EvaluationPeriodId, value - month.TargetValue);
                            await ReplaceAsync(month, empReq.EmployeeId, newQuarter.Id, month.EvaluationPeriodId, TargetSplitDimension.Period, value);
                        }
                    }

                    if (oldQuarterValue != quarterValues[i])
                    {
                        await changeLog.LogAsync(
                            userId, TargetChangeLogAction.Adjust, tier: 3, kpiId: kpiId,
                            unit: deptYear.KpiDefinition.Unit, period: $"Q{i + 1}",
                            oldValue: oldQuarterValue, newValue: quarterValues[i], basis: "MANUAL",
                            employeeId: empReq.EmployeeId, departmentId: departmentId, year: year, cancellationToken: ct);
                    }
                }
            }

            if (reconfirmEmployeeIds.Count > 0)
            {
                var acks = await uow.EmployeeTargetAcks.Query(false)
                    .Where(a => a.Year == year && reconfirmEmployeeIds.Contains(a.EmployeeId))
                    .ToListAsync(ct);
                var ackByEmployee = acks.ToDictionary(a => a.EmployeeId);

                foreach (var employeeId in reconfirmEmployeeIds)
                {
                    if (ackByEmployee.TryGetValue(employeeId, out var ack))
                    {
                        if (ack.Status is EmployeeTargetAckStatus.Confirmed or EmployeeTargetAckStatus.Pending)
                        {
                            ack.Status = EmployeeTargetAckStatus.Reconfirm;
                            ack.ConfirmedAt = null;
                            ack.UpdatedAt = now;
                        }
                    }
                    else
                    {
                        await uow.EmployeeTargetAcks.AddAsync(new EmployeeTargetAck
                        {
                            Id = Guid.NewGuid(),
                            EmployeeId = employeeId,
                            Year = year,
                            Status = firstTime ? EmployeeTargetAckStatus.Pending : EmployeeTargetAckStatus.Reconfirm,
                            CreatedAt = now,
                            UpdatedAt = now
                        }, ct);
                    }
                }
            }

            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        // D12/D13: tell each reconfirm-flipped employee their targets changed.
        if (reconfirmEmployeeIds.Count > 0)
        {
            var drafts = reconfirmEmployeeIds
                .Select(employeeId => new NotificationDraft(
                    employeeId,
                    NotificationType.TargetRevised,
                    "Chỉ tiêu của bạn đã được điều chỉnh giữa kỳ",
                    $"Chỉ tiêu KPI {deptYear.KpiDefinition.Name} năm {year} của bạn đã được điều chỉnh. Vui lòng xác nhận lại.",
                    NotificationSeverity.Important,
                    NotificationRelatedType.Target,
                    null))
                .ToList();
            await notifier.TryPublishAsync(drafts, cancellationToken);
            await NotifyBranchAsync(
                departmentId, NotificationSeverity.Normal, "đã điều chỉnh chỉ tiêu nhân viên",
                $"KPI {deptYear.KpiDefinition.Name} năm {year}: {reconfirmEmployeeIds.Count} nhân viên có số mới ({request.ChangeReason.Trim()}). Chỉ tiêu phòng giữ nguyên.",
                cancellationToken);
        }

        return await GetEmployeeAllocationAsync(deptYearId, userId, cancellationToken);
    }

    private static decimal[] QuarterValues(SaveEmployeeAllocationEmployeeRequest e) => [e.Q1, e.Q2, e.Q3, e.Q4];

    /// <summary>The month rows in effect of the quarters, in month order.</summary>
    /// <summary>The year, quarter and month rows of the given team-years, by team-year and period.</summary>
    private async Task<Dictionary<(Guid TeamYear, Guid Period), TargetAssignment>> LoadTeamPeriodsAsync(List<TargetAssignment> teams, CancellationToken ct)
    {
        var rows = teams.ToDictionary(t => (t.Id, t.EvaluationPeriodId));
        var teamIds = teams.Select(t => t.Id).ToList();
        var quarters = await uow.TargetAssignments.Query(false)
            .Where(t => t.ParentAssignmentId != null && teamIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        var months = await LoadMonthsAsync(quarters.Select(q => q.Id).ToList(), ct);
        // a balance may be stored as one tree per quarter and month (PlanTree.LevelRowsAsync)
        var kpiIds = teams.Select(t => t.KpiDefinitionId).Distinct().ToList();
        var units = teams.Select(t => t.DepartmentId).ToList();
        var yearPeriodIds = teams.Select(t => t.EvaluationPeriodId).Distinct().ToList();
        var levels = teams.Count == 0 ? [] : await uow.TargetAssignments.Query(false)
            .Where(t => t.EmployeeId == null && units.Contains(t.DepartmentId) && kpiIds.Contains(t.KpiDefinitionId)
                && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active
                && !yearPeriodIds.Contains(t.EvaluationPeriodId)
                && uow.EvaluationPeriods.Query(false).Any(y => yearPeriodIds.Contains(y.Id)
                    && y.StartDate <= t.EvaluationPeriod.StartDate && y.EndDate >= t.EvaluationPeriod.EndDate))
            .ToListAsync(ct);
        foreach (var level in levels)
        {
            rows[(teams.First(t => t.DepartmentId == level.DepartmentId).Id, level.EvaluationPeriodId)] = level;
        }

        foreach (var quarter in quarters)
        {
            rows[(quarter.ParentAssignmentId!.Value, quarter.EvaluationPeriodId)] = quarter;
            foreach (var month in months[quarter.Id])
            {
                rows[(quarter.ParentAssignmentId.Value, month.EvaluationPeriodId)] = month;
            }
        }

        return rows;
    }

    private async Task<ILookup<Guid, TargetAssignment>> LoadMonthsAsync(List<Guid> quarterIds, CancellationToken cancellationToken) =>
        (await uow.TargetAssignments.Query(false)
            .Include(t => t.EvaluationPeriod)
            .Where(t => t.ParentAssignmentId != null && quarterIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period && t.Status != TargetAssignmentStatus.Superseded)
            .OrderBy(t => t.EvaluationPeriod.StartDate)
            .ToListAsync(cancellationToken))
        .ToLookup(t => t.ParentAssignmentId!.Value);

    /// <summary>
    /// The months of a quarter that changed by <paramref name="delta"/>: ended or locked ones stay, the open ones share the
    /// difference in proportion to their numbers; an average or ratio takes the new level, a balance grows into it.
    /// </summary>
    private static decimal[] MonthsAfter(KpiDefinition kpi, int quarter, List<TargetAssignment> months, decimal delta, DateOnly today)
    {
        var values = months.Select(m => m.TargetValue).ToArray();
        if (delta == 0)
        {
            return values;
        }

        var open = Enumerable.Range(0, months.Count)
            .Where(i => months[i].EvaluationPeriod.Status == PeriodStatus.Open && months[i].EvaluationPeriod.EndDate >= today).ToList();
        if (!IsPeriodAdditive(kpi.AggregationType))
        {
            open.ForEach(i => values[i] += kpi.AggregationType == KpiAggregationType.Balance ? KpiSplit.PartOf(delta, i) : delta);
            return values;
        }

        if (open.Count == 0 || open.Sum(i => values[i]) + delta < 0)
        {
            throw new ConflictException($"{kpi.Name}: các tháng đã qua hoặc đã khoá của quý {quarter} không cho đổi số này.", ErrorCodes.PeriodLocked);
        }

        var parts = EmployeePeriodService.Split(delta, open.Select(i => values[i]).ToList());
        for (var k = 0; k < open.Count; k++)
        {
            values[open[k]] += parts[k];
        }

        return values;
    }

    public async Task<RemindDepartmentManagerResultDto> RemindDepartmentManagerAsync(Guid branchYearId, Guid departmentId, Guid userId, CancellationToken cancellationToken)
    {
        var (_, branchId, year, _, _) = await LoadAndValidateBranchYearAsync(branchYearId, userId, cancellationToken);

        var department = await uow.Departments.Query(false)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == departmentId, cancellationToken)
            ?? throw new NotFoundException($"Department {departmentId} not found.");

        if (department.ParentDepartmentId != branchId || department.LevelType != DepartmentLevelType.Department)
        {
            throw new ValidationException(ErrorCodes.TargetDepartmentNotInBranch);
        }

        DepartmentManagerDto? manager = null;
        try
        {
            var detail = await departmentService.GetDepartmentAsync(userId, departmentId, cancellationToken);
            manager = detail.Manager;
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException)
        {
            // No resolvable department -> no-op below.
        }

        if (manager is null)
        {
            return new RemindDepartmentManagerResultDto(DateTimeOffset.UtcNow, null, false);
        }

        await notifier.TryPublishAsync(
            [
                new NotificationDraft(
                    manager.Id,
                    NotificationType.TargetRevised,
                    "Nhắc nhở: cân đối chỉ tiêu nhân viên",
                    $"Vui lòng cân đối và phát hành chỉ tiêu nhân viên cho năm {year} của phòng {department.Name}.",
                    NotificationSeverity.Important,
                    NotificationRelatedType.Target,
                    departmentId)
            ],
            cancellationToken);

        return new RemindDepartmentManagerResultDto(DateTimeOffset.UtcNow, manager.Id, true);
    }

    // =========================================================================
    // Phase 2.1 allocation (departments, quarters, confirm, tree)
    // =========================================================================

    private Task<HashSet<Guid>?> ResolveVisibleAsync(Guid userId, CancellationToken ct) =>
        DepartmentAccessGuard.ResolveVisibleAsync(uow, permissions, userId, ct);

    private Task EnsureDepartmentAccessAsync(Guid userId, Guid? departmentId, CancellationToken ct) =>
        DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, ct);

    private static bool IsVisibleRow(TargetAssignment row, HashSet<Guid>? visible) =>
        visible is null
        || row.ParentAssignmentId == null
        || (row.DepartmentId.HasValue && visible.Contains(row.DepartmentId.Value));

    public async Task<List<TargetNodeDto>> GetTreeAsync(Guid branchId, int year, int? compareYear, Guid userId, CancellationToken ct = default)
    {
        // Callers whose subtree holds the branch see the whole tree; a department inside the branch
        // sees the branch root plus its own subtree; anyone else is refused.
        var visible = await ResolveVisibleAsync(userId, ct);
        if (visible is not null && visible.Contains(branchId))
            visible = null;
        if (visible is not null
            && !visible.Overlaps(await uow.TargetAssignments.GetDescendantDepartmentIdsAsync(branchId, ct)))
            throw new ForbiddenException(DepartmentAccessGuard.AccessDenied);

        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, ct);
        if (yearPeriod == null)
            return [];

        var rows = (await uow.TargetAssignments.GetTreeAsync(branchId, yearPeriod.Id, ct))
            .Where(r => IsVisibleRow(r, visible))
            .ToList();

        var compareTree = new Dictionary<(Guid, Guid?, int), (decimal Target, decimal? Actual)>();
        var cifs = await LoadNodeCifsAsync(rows, ct);
        if (compareYear.HasValue)
        {
            var compareYearPeriod = await uow.EvaluationPeriods.GetYearAsync(compareYear.Value, ct);
            if (compareYearPeriod != null)
            {
                var compareRows = await uow.TargetAssignments.GetTreeAsync(branchId, compareYearPeriod.Id, ct);
                var compareCifs = await LoadNodeCifsAsync(compareRows, ct);
                foreach (var row in compareRows.Where(r => r.Status != TargetAssignmentStatus.Superseded && IsVisibleRow(r, visible)))
                {
                    var key = (row.KpiDefinitionId, row.DepartmentId, GetPeriodPosition(row.EvaluationPeriod?.Code ?? ""));
                    compareTree[key] = (row.TargetValue, NodeActual(row, compareCifs));
                }
            }
        }

        var rootIds = rows.Where(r => r.ParentAssignmentId == null && r.Status != TargetAssignmentStatus.Superseded)
            .Select(r => r.Id)
            .ToList();

        var nodes = new List<TargetNodeDto>();
        foreach (var rootId in rootIds)
        {
            var node = BuildNode(rootId, rows, compareTree, cifs);
            if (node != null)
                nodes.Add(node);
        }

        return nodes;
    }

    // EX06B: CIFs behind the eBank / Auto Saving progress of the tree rows, loaded once for the whole tree.
    private async Task<IReadOnlyDictionary<Guid, ProgressCifs>> LoadNodeCifsAsync(IEnumerable<TargetAssignment> rows, CancellationToken ct) =>
        await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false), rows
            .Where(r => KpiDistinctCustomerReader.Applies(r.KpiDefinition))
            .SelectMany(r => (r.ActualProgresses ?? []).Select(ap => new DistinctProgressRow(ap.Id, r.EmployeeId ?? Guid.Empty, ap.Value)))
            .ToList(), ct);

    /// <summary>The node's own recorded actual: distinct customers for EX06B KPIs (null when one cannot be traced), the shared rule for the others.</summary>
    private static decimal? NodeActual(TargetAssignment row, IReadOnlyDictionary<Guid, ProgressCifs> cifs) =>
        KpiDistinctCustomerReader.Applies(row.KpiDefinition)
            ? (row.ActualProgresses ?? []).Count == 0 ? 0m : KpiDistinctCustomerReader.Count(
                row.ActualProgresses!.Select(ap => new DistinctProgressRow(ap.Id, row.EmployeeId ?? Guid.Empty, ap.Value)).ToList(),
                cifs, row.EvaluationPeriod?.Status == PeriodStatus.Closed).Actual.Actual
            : SetupActual(row.KpiDefinition, (row.ActualProgresses ?? []).Select(ap => (ap.Value, ap.Denominator)));

    private static TargetNodeDto? BuildNode(Guid id, IReadOnlyList<TargetAssignment> allRows,
        Dictionary<(Guid, Guid?, int), (decimal Target, decimal? Actual)> compareTree, IReadOnlyDictionary<Guid, ProgressCifs> cifs)
    {
        var row = allRows.FirstOrDefault(r => r.Id == id);
        if (row == null || row.Status == TargetAssignmentStatus.Superseded)
            return null;

        var children = allRows
            .Where(r => r.ParentAssignmentId == id && r.Status != TargetAssignmentStatus.Superseded)
            .Select(c => BuildNode(c.Id, allRows, compareTree, cifs))
            .Where(c => c != null)
            .Cast<TargetNodeDto>()
            .ToList();

        // A node can hold both its own period split and same-period allocations to sub-units; count only the
        // allocations when present so the two are not summed together.
        var periodType = row.EvaluationPeriod?.PeriodType.ToEnumString() ?? "";
        var allocations = children.Where(c => c.PeriodType == periodType).ToList();
        var allocatedValue = (allocations.Count > 0 ? allocations : children.Where(c => c.PeriodType != PeriodType.Week.ToEnumString()))
            .Sum(c => c.TargetValue);
        var actualValue = NodeActual(row, cifs);

        var compareKey = (row.KpiDefinitionId, row.DepartmentId, GetPeriodPosition(row.EvaluationPeriod?.Code ?? ""));
        decimal? compareTarget = null, compareActual = null;
        if (compareTree.TryGetValue(compareKey, out var compareValues))
        {
            compareTarget = compareValues.Target;
            compareActual = compareValues.Actual;
        }

        return new TargetNodeDto(
            row.Id,
            row.ParentAssignmentId,
            row.KpiDefinitionId,
            row.KpiDefinition?.Name ?? "",
            row.DepartmentId ?? Guid.Empty,
            row.Department?.Name ?? "",
            row.EvaluationPeriodId,
            row.EvaluationPeriod?.Code ?? "",
            row.EvaluationPeriod?.PeriodType.ToEnumString() ?? "",
            row.TargetValue,
            allocatedValue,
            actualValue > 0 ? actualValue : null,
            row.Version,
            row.Status.ToEnumString(),
            compareTarget,
            compareActual,
            children);
    }

    private static TargetNodeDto? FindNode(IEnumerable<TargetNodeDto> nodes, Guid id)
    {
        foreach (var node in nodes)
        {
            if (node.Id == id)
                return node;
            var found = FindNode(node.Children, id);
            if (found != null)
                return found;
        }

        return null;
    }

    private static int GetPeriodPosition(string code)
    {
        if (int.TryParse(code, System.Globalization.CultureInfo.InvariantCulture, out var year))
            return 0;
        if (code.Contains("-Q"))
            return int.Parse(code.Split("-Q")[1], System.Globalization.CultureInfo.InvariantCulture) * 100;
        if (code.Contains('-'))
            return int.Parse(code.Split("-")[1], System.Globalization.CultureInfo.InvariantCulture) * 10;
        return 0;
    }

}
