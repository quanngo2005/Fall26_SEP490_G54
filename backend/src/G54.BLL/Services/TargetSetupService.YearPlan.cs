using System.Text.Json;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan"): the BM picks the KPIs of a year, sets the year
/// number of the branch and of each department, then the quarters of every department. Works on the same DRAFT rows
/// as the old wizard (branch-year, branch-quarter, dept-year, dept-quarter) so publishing is unchanged.
/// </summary>
public sealed partial class TargetSetupService
{
    private const int YearPlanHistoryDepth = 2;

    /// <summary>D4: SUM, AVG and RATIO KPIs get a number per department; NO_AGGREGATION stays one branch-wide value.</summary>
    private static bool HasDepartmentNumbers(KpiAggregationType aggregation) => aggregation != KpiAggregationType.NoAggregation;

    private static bool IsEmptyValue(TargetAssignment row) => row.ValueSource == TargetValueSources.Empty;

    private static YearPlanValueDto PlanValue(TargetAssignment? row) =>
        row is null || IsEmptyValue(row) ? new YearPlanValueDto(null, null) : new YearPlanValueDto(row.TargetValue, row.ValueSource);

    private static string NormalizeSource(string? source)
    {
        if (source is null)
        {
            return TargetValueSources.User;
        }

        var value = source.Trim().ToUpperInvariant();
        return TargetValueSources.IsValid(value)
            ? value
            : throw new ValidationException($"Nguồn số không hợp lệ: {source}.");
    }

    // ---------------------------------------------------------------- read

    /// <summary>
    /// Every year of the branch that has a plan (KPI rows or a saved version), newest first, with its progress.
    /// </summary>
    public async Task<IReadOnlyList<YearPlanSummaryDto>> ListYearPlansAsync(Guid branchId, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(branchId, userId, cancellationToken);
        var roots = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.DepartmentId == branchId
                && t.ParentAssignmentId == null
                && t.SplitDimension == null
                && t.Status != TargetAssignmentStatus.Superseded
                && t.EvaluationPeriod.PeriodType == PeriodType.Year)
            .Select(t => new
            {
                t.Id,
                t.EvaluationPeriod.StartDate.Year,
                t.Status,
                t.ValueSource,
                t.UpdatedAt,
                t.KpiDefinition.AggregationType,
            })
            .ToListAsync(cancellationToken);
        var rootIds = roots.Select(r => r.Id).ToList();
        var quarterCounts = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.ParentAssignmentId != null && rootIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status != TargetAssignmentStatus.Superseded)
            .GroupBy(t => t.ParentAssignmentId!.Value)
            .Select(g => new { ParentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ParentId, g => g.Count, cancellationToken);
        var versions = (await drafts.SummarizeByYearAsync(branchId, cancellationToken)).ToDictionary(v => v.Year);
        var published = await drafts.ListPublishedAsync(branchId, cancellationToken);

        var rowsByYear = roots.GroupBy(r => r.Year).ToDictionary(g => g.Key, g => g.ToList());
        return rowsByYear.Keys.Union(versions.Keys).Union(published.Keys)
            .OrderByDescending(year => year)
            .Select(year =>
            {
                var rows = rowsByYear.GetValueOrDefault(year) ?? [];
                var version = versions.GetValueOrDefault(year);
                var status = rows.Count == 0 || rows.Any(r => r.Status == TargetAssignmentStatus.Draft) ? "DRAFT"
                    : rows.All(r => r.Status == TargetAssignmentStatus.Closed) ? "CLOSED"
                    : "ACTIVE";
                var yearDone = rows.Where(r => r.ValueSource != TargetValueSources.Empty).ToList();
                // a KPI with one level keeps its year value in every quarter, so it is split once its year is set
                var quarterDone = yearDone.Count(r => r.Status == TargetAssignmentStatus.Active
                    || !r.AggregationType.IsSplit() || quarterCounts.GetValueOrDefault(r.Id) >= 4);
                DateTimeOffset? updated = rows.Count == 0 ? null : rows.Max(r => r.UpdatedAt);
                if (version is not null && (updated is null || version.UpdatedAt > updated))
                {
                    updated = version.UpdatedAt;
                }

                return new YearPlanSummaryDto(year, status, rows.Count, yearDone.Count, quarterDone, version?.Count ?? 0, updated)
                {
                    Versions = published.GetValueOrDefault(year) ?? [],
                };
            })
            .ToList();
    }

    public Task<YearPlanDto> GetYearPlanAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken) =>
        GetYearPlanAsync(branchId, year, [], userId, cancellationToken);

    public async Task<YearPlanDto> GetYearPlanAsync(
        Guid branchId, int year, IReadOnlyList<Guid> withKpis, Guid userId, CancellationToken cancellationToken)
    {
        var branch = await LoadPlanBranchAsync(branchId, userId, cancellationToken);
        var departments = await LoadPlanDepartmentsAsync(branchId, cancellationToken);
        var departmentDtos = departments.Select(d => new YearPlanDepartmentDto(d.Id, d.Code, d.Name)).ToList();
        var historyYears = Enumerable.Range(year - YearPlanHistoryDepth, YearPlanHistoryDepth).ToList();
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken);

        List<TargetAssignment> branchYearRows = yearPeriod is null
            ? []
            : await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Include(t => t.KpiDefinition).ThenInclude(k => k.KpiGroup)
                .Where(t => t.DepartmentId == branchId
                    && t.EvaluationPeriodId == yearPeriod.Id
                    && t.ParentAssignmentId == null
                    && t.SplitDimension == null
                    && (t.Status == TargetAssignmentStatus.Draft || t.Status == TargetAssignmentStatus.Active))
                .ToListAsync(cancellationToken);

        var status = branchYearRows.All(r => r.Status == TargetAssignmentStatus.Active) ? "ACTIVE" : "DRAFT";
        if (yearPeriod is not null && branchYearRows.Count > 0)
        {
            // KPIs a version adds, read like one that has just been put into a plan
            var added = withKpis.Except(branchYearRows.Select(r => r.KpiDefinitionId)).ToList();
            foreach (var kpi in await uow.KpiDefinitions.Query(false).AsNoTracking().Include(k => k.KpiGroup)
                .Where(k => added.Contains(k.Id)).ToListAsync(cancellationToken))
            {
                var row = NewEmptyBranchYear(branchId, kpi.Id, yearPeriod);
                row.KpiDefinition = kpi;
                branchYearRows.Add(row);
            }
        }

        var catalog = await LoadPlanCatalogAsync(branchId, year, branchYearRows.Select(r => r.KpiDefinitionId).ToHashSet(), cancellationToken);
        if (yearPeriod is null || branchYearRows.Count == 0)
        {
            // A year started with no KPI (empty start) is a DRAFT plan: it opens on the department view.
            var started = yearPeriod is not null && await drafts.HasStartedAsync(branchId, year, cancellationToken);
            return new YearPlanDto(branchId, branch.Code, year, yearPeriod is not null, started ? "DRAFT" : "NONE", historyYears, departmentDtos, [], catalog);
        }

        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken)).OrderBy(p => p.StartDate).ToList();
        var monthPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Month, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken)).OrderBy(p => p.StartDate).ToList();
        var tree = await PlanTree.LoadAsync(uow, branchYearRows, false, cancellationToken);
        var kpiIds = branchYearRows.Select(r => r.KpiDefinitionId).Distinct().ToList();
        var departmentIds = departments.Select(d => d.Id).ToList();
        var headcount = await CountEligibleHeadcountBatchAsync(kpiIds, departmentIds, yearPeriod.StartDate, cancellationToken);
        var history = await LoadPlanHistoryAsync(
            branchId, departments, branchYearRows.Select(r => r.KpiDefinition).ToList(), [.. historyYears, year], cancellationToken);
        var published = await drafts.ListPublishedAsync(branchId, cancellationToken);

        var kpis = new List<YearPlanKpiDto>();
        foreach (var row in branchYearRows.OrderBy(r => r.KpiDefinition.KpiGroup.Code).ThenBy(r => r.KpiDefinition.Code))
        {
            var kpi = row.KpiDefinition;
            var additive = kpi.AggregationType.IsSplit();
            var branchQuarters = quarterPeriods.Select(q =>
                additive
                    ? PlanValue(tree.QuarterOf(row.Id, q.Id))
                    : new YearPlanValueDto(IsEmptyValue(row) ? null : LevelOf(tree, row, q.Id), null)).ToList();

            var deptCells = new List<YearPlanDepartmentCellDto>();
            if (HasDepartmentNumbers(kpi.AggregationType))
            {
                foreach (var dept in departments)
                {
                    var hc = headcount.GetValueOrDefault((kpi.Id, dept.Id));
                    var deptYear = tree.DeptYearOf(row.Id, dept.Id);
                    if (hc == 0 && deptYear is null)
                    {
                        continue;
                    }

                    var deptQuarters = quarterPeriods.Select(q =>
                        deptYear is null || IsEmptyValue(deptYear)
                            ? new YearPlanValueDto(null, null)
                            : additive ? PlanValue(tree.QuarterOf(deptYear.Id, q.Id)) : new YearPlanValueDto(LevelOf(tree, deptYear, q.Id), null)).ToList();
                    deptCells.Add(new YearPlanDepartmentCellDto(
                        dept.Id, hc > 0, hc, deptYear?.Id, PlanValue(deptYear), deptQuarters,
                        history.For(kpi, dept.Id, historyYears))
                    {
                        Months = PlanMonths(tree, deptYear, additive, quarterPeriods, monthPeriods),
                        Progress = history.For(kpi, dept.Id, [year])[0],
                    });
                }
            }

            kpis.Add(new YearPlanKpiDto(
                kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(), kpi.Direction.ToEnumString(),
                kpi.KpiGroup.Code, kpi.KpiGroup.Name, row.Id, row.Status.ToEnumString(),
                PlanValue(row), branchQuarters, history.For(kpi, null, historyYears), deptCells)
            {
                Months = PlanMonths(tree, row, additive, quarterPeriods, monthPeriods),
                Progress = history.For(kpi, null, [year])[0],
            });
        }

        return new YearPlanDto(branchId, branch.Code, year, true, status, historyYears, departmentDtos, kpis, catalog)
        {
            Periods = PlanPeriods(yearPeriod, quarterPeriods, monthPeriods),
            Versions = published.GetValueOrDefault(year) ?? [],
        };
    }

    /// <summary>
    /// The level of a year row in one quarter: a published one may have its own (changed from a later quarter, a balance on
    /// its way to the year end); in a draft every quarter has the level of the year.
    /// </summary>
    private static decimal LevelOf(PlanTree tree, TargetAssignment yearRow, Guid quarterPeriodId) =>
        (yearRow.Status == TargetAssignmentStatus.Active ? tree.QuarterOf(yearRow.Id, quarterPeriodId)?.TargetValue : null) ?? yearRow.TargetValue;

    /// <summary>
    /// The 12 month targets of a year row (branch or department): the month rows under each of its quarters. A month of an
    /// average / ratio KPI without a row has the quarter's level.
    /// </summary>
    private static List<YearPlanValueDto> PlanMonths(
        PlanTree tree, TargetAssignment? yearRow, bool additive, List<EvaluationPeriod> quarterPeriods, List<EvaluationPeriod> monthPeriods) =>
        Enumerable.Range(1, 12).Select(month =>
        {
            var quarterPeriod = quarterPeriods.FirstOrDefault(q => q.StartDate.Month <= month && q.EndDate.Month >= month);
            var quarter = yearRow is null || quarterPeriod is null ? null : tree.QuarterOf(yearRow.Id, quarterPeriod.Id);
            if (quarter is null)
            {
                return new YearPlanValueDto(null, null);
            }

            var monthPeriod = monthPeriods.FirstOrDefault(m => m.StartDate.Month == month);
            var row = monthPeriod is null ? null : tree.MonthOf(quarter.Id, monthPeriod.Id);
            return additive ? PlanValue(row) : new YearPlanValueDto(IsEmptyValue(quarter) ? null : (row ?? quarter).TargetValue, null);
        }).ToList();

    /// <summary>The year, its quarters and its months with their state against today (business time).</summary>
    private List<YearPlanPeriodDto> PlanPeriods(EvaluationPeriod yearPeriod, List<EvaluationPeriod> quarters, List<EvaluationPeriod> months)
    {
        var today = clock.GetBusinessToday();
        YearPlanPeriodDto Item(EvaluationPeriod p, string type, int index) => new(
            p.Id, p.Code, type, index, p.StartDate, p.EndDate, p.Status.ToEnumString(),
            p.EndDate < today ? "ENDED" : p.StartDate > today ? "UPCOMING" : "CURRENT",
            p.Status is PeriodStatus.Locked or PeriodStatus.Closed);
        return [
            Item(yearPeriod, "YEAR", 1),
            .. quarters.Select(q => Item(q, "QUARTER", ((q.StartDate.Month - 1) / 3) + 1)),
            .. months.Select(m => Item(m, "MONTH", m.StartDate.Month)),
        ];
    }

    // ---------------------------------------------------------------- KPI set

    public async Task<YearPlanDto> CreateYearPlanAsync(CreateYearPlanRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(request.BranchId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var exists = await uow.TargetAssignments.Query(false)
            .AnyAsync(t => t.DepartmentId == request.BranchId
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.ParentAssignmentId == null
                && t.SplitDimension == null
                && t.Status != TargetAssignmentStatus.Superseded,
                cancellationToken);
        // a year started empty has no KPI row but keeps a version: it is started too
        if (exists || await drafts.HasStartedAsync(request.BranchId, request.Year, cancellationToken))
        {
            throw new ConflictException($"Năm {request.Year} đã có bộ chỉ tiêu của chi nhánh.", ErrorCodes.TargetInvalidState);
        }

        var kpiIds = request.KpiIds.Distinct().ToList();
        await EnsureActiveKpisAsync(kpiIds, cancellationToken);
        if (kpiIds.Count == 0)
        {
            // A year started with no KPI keeps a saved version, so it is not forgotten and opens on the department view.
            await drafts.CreateAsync(new CreateTargetPlanDraftRequest(request.BranchId, request.Year, "Bắt đầu trống", null), userId, cancellationToken);
            return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            foreach (var kpiId in kpiIds)
            {
                await uow.TargetAssignments.AddAsync(NewEmptyBranchYear(request.BranchId, kpiId, yearPeriod), ct);
            }

            await uow.AuditLogs.AddAsync(new AuditLog
            {
                Id = Guid.NewGuid(),
                EntityName = "BranchYearPlan",
                EntityId = $"{request.BranchId}:{request.Year}",
                Action = "Create",
                NewValues = JsonSerializer.Serialize(new { kpiCount = kpiIds.Count }),
                ActorId = userId,
                OccurredAt = DateTimeOffset.UtcNow,
            }, ct);
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
    }

    /// <summary>
    /// Empties a year that is still a draft: every row under its branch-year rows (departments, quarters and anything
    /// split further) is removed and its saved versions are deleted, in one transaction, so the year opens on the KPI-set
    /// picker again. A year with any published or closed row, or with actual progress, is refused.
    /// </summary>
    public async Task DeleteYearPlanAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(branchId, userId, cancellationToken);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken);
        var levels = yearPeriod is null ? [] : await LoadYearSubtreeAsync(branchId, yearPeriod.Id, cancellationToken);
        var rows = levels.SelectMany(level => level).ToList();
        if (rows.Any(r => r.Status != TargetAssignmentStatus.Draft))
        {
            throw new ConflictException($"Năm {year} đã phát hành hoặc đã có lịch sử, không thể xoá bản nháp.", ErrorCodes.TargetInvalidState);
        }

        var rowIds = rows.Select(r => r.Id).ToList();
        if (rowIds.Count > 0 && await uow.ActualProgresses.AnyAsync(a => rowIds.Contains(a.TargetAssignmentId), cancellationToken))
        {
            throw new ConflictException($"Năm {year} đã có tiến độ thực tế, không thể xoá bản nháp.", ErrorCodes.TargetInvalidState);
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            // Draft rows have no approval, so they are removed, not superseded (ck_target_assignment_approval).
            // Deepest level first: the parent FK is RESTRICT.
            foreach (var level in Enumerable.Reverse(levels))
            {
                uow.TargetAssignments.RemoveRange(level);
                await uow.SaveChangesAsync(ct);
            }

            if (yearPeriod is not null)
            {
                await uow.AuditLogs.AddAsync(new AuditLog
                {
                    Id = Guid.NewGuid(),
                    EntityName = "BranchYearPlan",
                    EntityId = $"{branchId}:{year}",
                    Action = "Delete",
                    NewValues = JsonSerializer.Serialize(new { rowCount = rows.Count }),
                    ActorId = userId,
                    OccurredAt = DateTimeOffset.UtcNow,
                }, ct);
                await uow.SaveChangesAsync(ct);
            }

            await drafts.DeleteAllForYearAsync(branchId, year, userId, ct);
        }, cancellationToken);
    }

    /// <summary>The branch-year rows of the year and every row below them, level by level from the top.</summary>
    private async Task<List<List<TargetAssignment>>> LoadYearSubtreeAsync(Guid branchId, Guid yearPeriodId, CancellationToken ct)
    {
        var levels = new List<List<TargetAssignment>>();
        var level = await uow.TargetAssignments.Query(false)
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriodId
                && t.ParentAssignmentId == null
                && t.SplitDimension == null)
            .ToListAsync(ct);
        while (level.Count > 0)
        {
            levels.Add(level);
            var parentIds = level.Select(r => r.Id).ToList();
            level = await uow.TargetAssignments.Query(false)
                .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value))
                .ToListAsync(ct);
        }

        return levels;
    }

    public async Task<YearPlanDto> UpdateYearPlanKpisAsync(UpdateYearPlanKpisRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(request.BranchId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var rows = await LoadBranchYearRowsAsync(request.BranchId, yearPeriod.Id, true, cancellationToken);
        var add = (request.Add ?? []).Distinct().Where(id => rows.All(r => r.KpiDefinitionId != id)).ToList();
        var remove = rows.Where(r => (request.Remove ?? []).Contains(r.KpiDefinitionId)).ToList();
        await EnsureActiveKpisAsync(add, cancellationToken);

        var tree = await PlanTree.LoadAsync(uow, remove, true, cancellationToken);
        var toDelete = new List<TargetAssignment>();
        foreach (var row in remove)
        {
            toDelete.AddRange(tree.DraftSubtreeOf(row, row.KpiDefinition.Code));
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            await PlanTree.DeleteAsync(uow, toDelete, ct);
            foreach (var kpiId in add)
            {
                await uow.TargetAssignments.AddAsync(NewEmptyBranchYear(request.BranchId, kpiId, yearPeriod), ct);
            }

            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
    }

    // ---------------------------------------------------------------- year numbers

    public async Task<YearPlanDto> SaveYearPlanCellsAsync(SaveYearPlanCellsRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(request.BranchId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var rows = await LoadBranchYearRowsAsync(request.BranchId, yearPeriod.Id, true, cancellationToken);
        var rowByKpi = rows.ToDictionary(r => r.KpiDefinitionId);
        var departments = await LoadPlanDepartmentsAsync(request.BranchId, cancellationToken);
        var departmentIds = departments.Select(d => d.Id).ToHashSet();
        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken)).OrderBy(p => p.StartDate).ToList();
        var touchedKpiIds = request.Cells.Select(c => c.KpiId).Distinct().ToList();
        var headcount = await CountEligibleHeadcountBatchAsync(touchedKpiIds, departmentIds.ToList(), yearPeriod.StartDate, cancellationToken);
        var tree = await PlanTree.LoadAsync(uow, rows.Where(r => touchedKpiIds.Contains(r.KpiDefinitionId)).ToList(), true, cancellationToken);

        // validate everything before writing anything
        foreach (var cell in request.Cells)
        {
            if (!rowByKpi.TryGetValue(cell.KpiId, out var row))
            {
                throw new NotFoundException($"KPI {cell.KpiId} chưa có trong bộ chỉ tiêu năm {request.Year}.");
            }

            if (row.Status != TargetAssignmentStatus.Draft)
            {
                throw new ConflictException($"KPI {row.KpiDefinition.Code} đã phát hành.", ErrorCodes.TargetInvalidState);
            }

            TargetValueRules.EnsureValid(row.KpiDefinition, cell.Value);

            NormalizeSource(cell.Source);
            if (cell.DepartmentId is not { } deptId)
            {
                continue;
            }

            if (!HasDepartmentNumbers(row.KpiDefinition.AggregationType))
            {
                throw new ValidationException($"KPI {row.KpiDefinition.Code} áp dụng chung cho chi nhánh, không giao theo phòng.");
            }

            if (!departmentIds.Contains(deptId))
            {
                throw new BusinessRuleException(ErrorCodes.TargetDepartmentNotInBranch, "Phòng không thuộc chi nhánh.", 422);
            }

            if (cell.Value is not null && headcount.GetValueOrDefault((cell.KpiId, deptId)) == 0)
            {
                throw new BusinessRuleException(ErrorCodes.TargetDepartmentNotEligible, $"Phòng không có nhân sự phụ trách KPI {row.KpiDefinition.Code}.", 422);
            }
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var removed = new List<TargetAssignment>();
            foreach (var cell in request.Cells)
            {
                var row = rowByKpi[cell.KpiId];
                var aggregation = row.KpiDefinition.AggregationType;
                var source = NormalizeSource(cell.Source);
                if (cell.DepartmentId is null)
                {
                    var before = row.TargetValue;
                    tree.SetBranchYear(row, aggregation, cell.Value, source);
                    if (aggregation == KpiAggregationType.Balance && cell.Value is not null && tree.DeptYearsOf(row.Id).Count == 0)
                    {
                        removed.AddRange(await FollowYearAsync(tree, row, before, quarterPeriods, ct));
                    }

                    continue;
                }

                var deptId = cell.DepartmentId.Value;
                var deptYear = tree.DeptYearOf(row.Id, deptId);
                if (cell.Value is null)
                {
                    if (deptYear is not null)
                    {
                        removed.AddRange(tree.ClearDepartmentYear(deptYear));
                    }

                    continue;
                }

                var oldValue = deptYear is null || IsEmptyValue(deptYear) ? null : (decimal?)deptYear.TargetValue;
                if (deptYear is null)
                {
                    deptYear = NewEmptyDepartmentYear(row, deptId, yearPeriod);
                    await uow.TargetAssignments.AddAsync(deptYear, ct);
                    tree.Remember(deptYear);
                }

                deptYear.TargetValue = cell.Value.Value;
                deptYear.ValueSource = source;
                if (aggregation == KpiAggregationType.Balance)
                {
                    removed.AddRange(await FollowYearAsync(tree, deptYear, oldValue, quarterPeriods, ct));
                }
                else if (!aggregation.IsSplit())
                {
                    // an average / ratio KPI keeps its year value in every quarter (BR-24)
                    await UpsertQuartersAsync(tree, deptYear, quarterPeriods, quarterPeriods.Select(_ => (decimal?)deptYear.TargetValue).ToList(), [], ct);
                }

                if (oldValue != deptYear.TargetValue)
                {
                    await changeLog.LogAsync(
                        userId, TargetChangeLogAction.Manual, tier: 2, kpiId: row.KpiDefinitionId,
                        unit: row.KpiDefinition.Unit, period: "YEAR", oldValue: oldValue, newValue: deptYear.TargetValue,
                        basis: source, departmentId: deptId, year: request.Year, cancellationToken: ct);
                }
            }

            foreach (var row in touchedKpiIds.Select(id => rowByKpi[id]).Where(r => r.KpiDefinition.AggregationType == KpiAggregationType.Balance))
            {
                removed.AddRange(await SumBranchQuartersAsync(tree, row, quarterPeriods, ct));
            }

            await PlanTree.DeleteAsync(uow, removed, ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
    }

    /// <summary>
    /// The last quarter of a balance is the year: it takes a new year number, unless another one was typed there (that
    /// one stays and shows as over or short).
    /// </summary>
    private async Task<List<TargetAssignment>> FollowYearAsync(
        PlanTree tree, TargetAssignment yearRow, decimal? before, List<EvaluationPeriod> quarterPeriods, CancellationToken ct)
    {
        if (quarterPeriods.Count != 4 || quarterPeriods[^1].Status != PeriodStatus.Open)
        {
            return [];
        }

        var last = tree.QuarterOf(yearRow.Id, quarterPeriods[^1].Id);
        return last is null || last.TargetValue == before
            ? await UpsertQuartersAsync(tree, yearRow, [quarterPeriods[^1]], [yearRow.TargetValue], [], ct)
            : [];
    }

    /// <summary>The branch quarters of a KPI split by department are the department totals.</summary>
    private async Task<List<TargetAssignment>> SumBranchQuartersAsync(
        PlanTree tree, TargetAssignment row, List<EvaluationPeriod> quarterPeriods, CancellationToken ct)
    {
        var deptYears = tree.DeptYearsOf(row.Id);
        if (deptYears.Count == 0)
        {
            return [];
        }

        var totals = quarterPeriods.Select(q =>
        {
            var values = deptYears.Select(d => tree.QuarterOf(d.Id, q.Id)?.TargetValue).Where(v => v is not null).ToList();
            return values.Count == 0 ? (decimal?)null : values.Sum();
        }).ToList();
        return await UpsertQuartersAsync(tree, row, quarterPeriods, totals, [], ct);
    }

    // ---------------------------------------------------------------- quarters

    public async Task<YearPlanDto> SaveYearPlanQuartersAsync(SaveYearPlanQuartersRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(request.BranchId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var rows = await LoadBranchYearRowsAsync(request.BranchId, yearPeriod.Id, true, cancellationToken);
        var rowByKpi = rows.ToDictionary(r => r.KpiDefinitionId);
        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken)).OrderBy(p => p.StartDate).ToList();
        if (quarterPeriods.Count != 4)
        {
            throw new ConflictException($"Năm {request.Year} chưa có đủ 4 kỳ quý.", ErrorCodes.TargetPeriodNotOpen);
        }

        var touchedKpiIds = request.Rows.Select(r => r.KpiId).Distinct().ToList();
        var tree = await PlanTree.LoadAsync(uow, rows.Where(r => touchedKpiIds.Contains(r.KpiDefinitionId)).ToList(), true, cancellationToken);

        foreach (var input in request.Rows)
        {
            if (!rowByKpi.TryGetValue(input.KpiId, out var row))
            {
                throw new NotFoundException($"KPI {input.KpiId} chưa có trong bộ chỉ tiêu năm {request.Year}.");
            }

            if (row.Status != TargetAssignmentStatus.Draft)
            {
                throw new ConflictException($"KPI {row.KpiDefinition.Code} đã phát hành.", ErrorCodes.TargetInvalidState);
            }

            if (!row.KpiDefinition.AggregationType.IsSplit())
            {
                throw new ValidationException($"KPI {row.KpiDefinition.Code} không cộng dồn: mỗi quý bằng số năm, không chia.");
            }

            if (input.Quarters.Count != 4 || input.Quarters.Any(v => v is < 0))
            {
                throw new ValidationException("Cần đúng 4 quý, mỗi quý >= 0.");
            }

            (input.Sources ?? []).ToList().ForEach(s => { if (s is not null) { NormalizeSource(s); } });
            if (input.DepartmentId is { } deptId)
            {
                if (tree.DeptYearOf(row.Id, deptId) is not { } deptYear || IsEmptyValue(deptYear))
                {
                    throw new ConflictException("Phòng chưa có số năm cho KPI này.", ErrorCodes.TargetQuartersNotReady);
                }
            }
            else if (tree.DeptYearsOf(row.Id).Count > 0)
            {
                throw new ValidationException("KPI đã chia phòng: quý chi nhánh là tổng các phòng, không nhập trực tiếp.");
            }

            var locked = quarterPeriods.Where((q, i) => q.Status != PeriodStatus.Open && input.Quarters[i] is not null).ToList();
            if (locked.Count > 0)
            {
                throw new ConflictException($"Kỳ {locked[0].Code} đã khóa.", ErrorCodes.PeriodLocked);
            }
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var removed = new List<TargetAssignment>();
            foreach (var input in request.Rows)
            {
                var row = rowByKpi[input.KpiId];
                var parent = input.DepartmentId is { } deptId ? tree.DeptYearOf(row.Id, deptId)! : row;
                removed.AddRange(await UpsertQuartersAsync(tree, parent, quarterPeriods, input.Quarters, input.Sources ?? [], ct));
            }

            foreach (var kpiId in touchedKpiIds)
            {
                removed.AddRange(await SumBranchQuartersAsync(tree, rowByKpi[kpiId], quarterPeriods, ct));
            }

            uow.TargetAssignments.RemoveRange(removed);
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
    }

    // ---------------------------------------------------------------- months

    /// <summary>
    /// Sets the 3 DRAFT month rows of a quarter (a department's, or the branch's for a KPI with no department). The
    /// branch months of a KPI split by department are the department totals. Publishing checks that they add up.
    /// </summary>
    public async Task<YearPlanDto> SaveYearPlanMonthsAsync(SaveYearPlanMonthsRequest request, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(request.BranchId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var rows = await LoadBranchYearRowsAsync(request.BranchId, yearPeriod.Id, true, cancellationToken);
        var rowByKpi = rows.ToDictionary(r => r.KpiDefinitionId);
        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken)).OrderBy(p => p.StartDate).ToList();
        if (quarterPeriods.Count != 4)
        {
            throw new ConflictException($"Năm {request.Year} chưa có đủ 4 kỳ quý.", ErrorCodes.TargetPeriodNotOpen);
        }

        // a year created before months were kept gets its 12 month periods here
        var monthPeriods = await EnsureMonthPeriodsAsync(yearPeriod, DateTimeOffset.UtcNow, cancellationToken);

        var touchedKpiIds = request.Rows.Select(r => r.KpiId).Distinct().ToList();
        var tree = await PlanTree.LoadAsync(uow, rows.Where(r => touchedKpiIds.Contains(r.KpiDefinitionId)).ToList(), true, cancellationToken);
        List<EvaluationPeriod> MonthsOfQuarter(int quarter) => monthPeriods.Skip((quarter - 1) * 3).Take(3).ToList();

        foreach (var input in request.Rows)
        {
            if (!rowByKpi.TryGetValue(input.KpiId, out var row))
            {
                throw new NotFoundException($"KPI {input.KpiId} chưa có trong bộ chỉ tiêu năm {request.Year}.");
            }

            if (row.Status != TargetAssignmentStatus.Draft)
            {
                throw new ConflictException($"KPI {row.KpiDefinition.Code} đã phát hành.", ErrorCodes.TargetInvalidState);
            }

            if (!row.KpiDefinition.AggregationType.IsSplit())
            {
                throw new ValidationException($"KPI {row.KpiDefinition.Code} không cộng dồn: mỗi tháng bằng số quý, không chia.");
            }

            if (input.Quarter is < 1 or > 4 || input.Months.Count != 3 || input.Months.Any(v => v is < 0))
            {
                throw new ValidationException("Cần quý 1-4 và đúng 3 tháng, mỗi tháng >= 0.");
            }

            var parent = input.DepartmentId is { } deptId ? tree.DeptYearOf(row.Id, deptId) : row;
            if (input.DepartmentId is null && tree.DeptYearsOf(row.Id).Count > 0)
            {
                throw new ValidationException("KPI đã chia phòng: tháng chi nhánh là tổng các phòng, không nhập trực tiếp.");
            }

            if (parent is null || tree.QuarterOf(parent.Id, quarterPeriods[input.Quarter - 1].Id) is not { } quarterRow)
            {
                throw new ConflictException("Quý này chưa có số, cần nhập quý trước.", ErrorCodes.TargetQuartersNotReady);
            }

            // the 3 months split the quarter: all or none (clearing), and they give the quarter: added up, or the last one of a
            // balance (a locked month counts with the number it keeps)
            var months = MonthsOfQuarter(input.Quarter)
                .Select((m, i) => input.Months[i] ?? (m.Status != PeriodStatus.Open ? tree.MonthOf(quarterRow.Id, m.Id)?.TargetValue : null))
                .ToList();
            if (input.Months.Any(v => v is not null)
                && (months.Any(v => v is null) || row.KpiDefinition.AggregationType.Total(months.Select(v => v!.Value)) != quarterRow.TargetValue))
            {
                throw new ValidationException(!IsPeriodAdditive(row.KpiDefinition.AggregationType)
                    ? $"KPI {row.KpiDefinition.Code} Q{input.Quarter}: cần đủ 3 tháng và tháng cuối ({months[2] ?? 0m:0.####}) phải bằng số quý ({quarterRow.TargetValue:0.####})."
                    :
                    $"KPI {row.KpiDefinition.Code} Q{input.Quarter}: cần đủ 3 tháng và tổng 3 tháng ({months.Sum(v => v ?? 0m):0.####}) phải bằng số quý ({quarterRow.TargetValue:0.####}).");
            }

            var locked = MonthsOfQuarter(input.Quarter).Where((m, i) => m.Status != PeriodStatus.Open && input.Months[i] is not null).ToList();
            if (locked.Count > 0)
            {
                throw new ConflictException($"Kỳ {locked[0].Code} đã khóa.", ErrorCodes.PeriodLocked);
            }
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var removed = new List<TargetAssignment>();
            foreach (var input in request.Rows)
            {
                var row = rowByKpi[input.KpiId];
                var parent = input.DepartmentId is { } deptId ? tree.DeptYearOf(row.Id, deptId)! : row;
                var quarter = tree.QuarterOf(parent.Id, quarterPeriods[input.Quarter - 1].Id)!;
                removed.AddRange(await UpsertQuartersAsync(tree, quarter, MonthsOfQuarter(input.Quarter), input.Months, [], ct));
            }

            // the branch months of a KPI split by department are the department totals
            foreach (var kpiId in touchedKpiIds)
            {
                var row = rowByKpi[kpiId];
                var deptYears = tree.DeptYearsOf(row.Id);
                if (deptYears.Count == 0)
                {
                    continue;
                }

                foreach (var quarterNo in request.Rows.Where(r => r.KpiId == kpiId).Select(r => r.Quarter).Distinct())
                {
                    var quarterPeriod = quarterPeriods[quarterNo - 1];
                    var branchQuarter = tree.QuarterOf(row.Id, quarterPeriod.Id);
                    if (branchQuarter is null)
                    {
                        continue;
                    }

                    var months = MonthsOfQuarter(quarterNo);
                    var totals = months.Select(m =>
                    {
                        var values = deptYears
                            .Select(d => tree.QuarterOf(d.Id, quarterPeriod.Id) is { } q ? tree.MonthOf(q.Id, m.Id)?.TargetValue : null)
                            .Where(v => v is not null)
                            .ToList();
                        return values.Count == 0 ? (decimal?)null : values.Sum();
                    }).ToList();
                    removed.AddRange(await UpsertQuartersAsync(tree, branchQuarter, months, totals, [], ct));
                }
            }

            uow.TargetAssignments.RemoveRange(removed);
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
    }

    /// <summary>
    /// Sets the period rows (the 4 quarters of a year row, or the 3 months of a quarter row) under <paramref name="parent"/>;
    /// a null value removes the row with what hangs under it (returned for deletion).
    /// </summary>
    private async Task<List<TargetAssignment>> UpsertQuartersAsync(
        PlanTree tree, TargetAssignment parent, List<EvaluationPeriod> quarterPeriods,
        IReadOnlyList<decimal?> values, IReadOnlyList<string?> sources, CancellationToken ct)
    {
        var removed = new List<TargetAssignment>();
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < quarterPeriods.Count; i++)
        {
            var period = quarterPeriods[i];
            var existing = tree.QuarterOf(parent.Id, period.Id);
            var value = values[i];
            var source = i < sources.Count && sources[i] is { } s ? NormalizeSource(s) : null;
            if (value is null)
            {
                if (existing is not null)
                {
                    removed.AddRange(tree.WithDescendants([existing]));
                    tree.Forget(existing);
                }

                continue;
            }

            if (existing is not null && existing.TargetValue != value.Value)
            {
                // the months no longer add up to the new quarter: they are entered again
                foreach (var month in tree.MonthsOf(existing.Id))
                {
                    removed.Add(month);
                    tree.Forget(month);
                }
            }

            if (existing is null)
            {
                existing = new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    ParentAssignmentId = parent.Id,
                    DepartmentId = parent.DepartmentId,
                    KpiDefinitionId = parent.KpiDefinitionId,
                    EvaluationPeriodId = period.Id,
                    SplitDimension = TargetSplitDimension.Period,
                    Status = TargetAssignmentStatus.Draft,
                    Version = 1,
                    CreatedAt = now,
                    AssignedAt = now,
                    EffectiveFrom = period.StartDate,
                };
                await uow.TargetAssignments.AddAsync(existing, ct);
                tree.Remember(existing);
            }

            existing.TargetValue = value.Value;
            existing.ValueSource = source ?? existing.ValueSource;
        }

        return removed;
    }

    // ---------------------------------------------------------------- loading helpers

    private async Task<Department> LoadPlanBranchAsync(Guid branchId, Guid userId, CancellationToken ct)
    {
        var branch = await uow.Departments.Query(false)
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == branchId && d.LevelType == DepartmentLevelType.Branch, ct)
            ?? throw new NotFoundException("Không tìm thấy chi nhánh.");
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, branchId, ct);
        return branch;
    }

    private async Task<List<Department>> LoadPlanDepartmentsAsync(Guid branchId, CancellationToken ct) =>
        await uow.Departments.Query(false)
            .AsNoTracking()
            .Where(d => d.ParentDepartmentId == branchId && d.LevelType == DepartmentLevelType.Department)
            .OrderBy(d => d.Code)
            .ToListAsync(ct);

    private async Task<EvaluationPeriod> LoadOpenYearAsync(int year, CancellationToken ct)
    {
        var period = await uow.EvaluationPeriods.GetYearAsync(year, ct)
            ?? throw new ConflictException($"Chưa có kỳ năm {year}.", ErrorCodes.TargetPeriodNotOpen);
        return period.Status == PeriodStatus.Open
            ? period
            : throw new ConflictException($"Kỳ năm {year} không còn mở.", ErrorCodes.TargetPeriodNotOpen);
    }

    private async Task<List<TargetAssignment>> LoadBranchYearRowsAsync(Guid branchId, Guid yearPeriodId, bool tracked, CancellationToken ct)
    {
        var query = uow.TargetAssignments.Query(false);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        return await query
            .Include(t => t.KpiDefinition)
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriodId
                && t.ParentAssignmentId == null
                && t.SplitDimension == null
                && (t.Status == TargetAssignmentStatus.Draft || t.Status == TargetAssignmentStatus.Active))
            .ToListAsync(ct);
    }

    private async Task EnsureActiveKpisAsync(List<Guid> kpiIds, CancellationToken ct)
    {
        if (kpiIds.Count == 0)
        {
            return;
        }

        var active = await uow.KpiDefinitions.Query(false)
            .AsNoTracking()
            .Where(k => kpiIds.Contains(k.Id) && k.Status == KpiStatus.Active)
            .Select(k => k.Id)
            .ToListAsync(ct);
        if (active.Count != kpiIds.Count)
        {
            throw new BusinessRuleException(ErrorCodes.TargetImportKpiInactive, "Có KPI không tồn tại hoặc không ở trạng thái hoạt động.", 422);
        }
    }

    private static TargetAssignment NewEmptyBranchYear(Guid branchId, Guid kpiId, EvaluationPeriod yearPeriod)
    {
        var now = DateTimeOffset.UtcNow;
        return new TargetAssignment
        {
            Id = Guid.NewGuid(),
            DepartmentId = branchId,
            KpiDefinitionId = kpiId,
            EvaluationPeriodId = yearPeriod.Id,
            TargetValue = 0m,
            ValueSource = TargetValueSources.Empty,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
            EffectiveFrom = yearPeriod.StartDate,
        };
    }

    private async Task<List<YearPlanCatalogKpiDto>> LoadPlanCatalogAsync(Guid branchId, int year, HashSet<Guid> inPlan, CancellationToken ct)
    {
        var previousYear = await uow.EvaluationPeriods.GetYearAsync(year - 1, ct);
        List<Guid> previousKpiIds = previousYear is null
            ? []
            : await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.DepartmentId == branchId
                    && t.EvaluationPeriodId == previousYear.Id
                    && t.ParentAssignmentId == null
                    && t.SplitDimension == null
                    && t.Status != TargetAssignmentStatus.Superseded)
                .Select(t => t.KpiDefinitionId)
                .ToListAsync(ct);
        var previous = previousKpiIds.ToHashSet();

        var kpis = await uow.KpiDefinitions.Query(false)
            .AsNoTracking()
            .Include(k => k.KpiGroup)
            .Where(k => k.Status == KpiStatus.Active)
            .OrderBy(k => k.KpiGroup.Code).ThenBy(k => k.Code)
            .ToListAsync(ct);
        return kpis.Where(k => !inPlan.Contains(k.Id))
            .Select(k => new YearPlanCatalogKpiDto(k.Id, k.Code, k.Name, k.Unit, k.AggregationType.ToEnumString(), k.KpiGroup.Name, previous.Contains(k.Id)))
            .ToList();
    }

    // ---------------------------------------------------------------- history (targets and actuals of past years)

    /// <summary>The department that each department and each of its teams counts for.</summary>
    private async Task<Dictionary<Guid, Guid>> LoadUnitOwnersAsync(IReadOnlyCollection<Guid> departmentIds, CancellationToken ct)
    {
        var teams = await uow.Departments.Query(false)
            .AsNoTracking()
            .Where(d => d.ParentDepartmentId != null && departmentIds.Contains(d.ParentDepartmentId.Value))
            .Select(d => new { d.Id, Parent = d.ParentDepartmentId!.Value })
            .ToListAsync(ct);
        var owners = departmentIds.ToDictionary(id => id);
        foreach (var team in teams)
        {
            owners[team.Id] = team.Parent;
        }

        return owners;
    }

    private async Task<PlanHistory> LoadPlanHistoryAsync(
        Guid branchId, IReadOnlyList<Department> departments, IReadOnlyList<KpiDefinition> kpis, IReadOnlyList<int> years, CancellationToken ct)
    {
        var history = new PlanHistory();
        var kpiIds = kpis.Select(k => k.Id).Distinct().ToList();
        var departmentIds = departments.Select(d => d.Id).ToHashSet();

        foreach (var year in years)
        {
            var period = await uow.EvaluationPeriods.GetYearAsync(year, ct);
            if (period is null)
            {
                continue;
            }

            var branchRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.DepartmentId == branchId
                    && t.EvaluationPeriodId == period.Id
                    && t.ParentAssignmentId == null
                    && t.SplitDimension == null
                    && t.Status != TargetAssignmentStatus.Superseded
                    && t.ValueSource != TargetValueSources.Empty
                    && kpiIds.Contains(t.KpiDefinitionId))
                .Select(t => new { t.Id, t.KpiDefinitionId, t.TargetValue })
                .ToListAsync(ct);
            foreach (var row in branchRows)
            {
                history.SetTarget(row.KpiDefinitionId, null, year, row.TargetValue);
            }

            var rootIds = branchRows.Select(r => r.Id).ToList();
            var deptRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.ParentAssignmentId != null && rootIds.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Org
                    && t.ValueSource != TargetValueSources.Empty
                    && t.Status != TargetAssignmentStatus.Superseded)
                .Select(t => new { t.Id, t.KpiDefinitionId, t.DepartmentId, t.TargetValue })
                .ToListAsync(ct);
            foreach (var row in deptRows.Where(r => r.DepartmentId is { } d && departmentIds.Contains(d)))
            {
                history.SetTarget(row.KpiDefinitionId, row.DepartmentId, year, row.TargetValue);
            }

            // quarter targets under the branch-year (branch) and the department-years (departments)
            var parentIds = rootIds.Concat(deptRows.Select(r => r.Id)).ToList();
            var rootIdSet = rootIds.ToHashSet();
            var quarterRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Period
                    && t.Status != TargetAssignmentStatus.Superseded)
                .Select(t => new { t.Id, t.KpiDefinitionId, t.DepartmentId, ParentId = t.ParentAssignmentId!.Value, t.EvaluationPeriod.StartDate.Month, t.TargetValue })
                .ToListAsync(ct);
            foreach (var row in quarterRows)
            {
                var dept = rootIdSet.Contains(row.ParentId) ? null : row.DepartmentId;
                if (dept is null || departmentIds.Contains(dept.Value))
                {
                    history.SetQuarterTarget(row.KpiDefinitionId, dept, year, (row.Month - 1) / 3, row.TargetValue);
                }
            }

            // month targets under those quarters (the department or the branch owns the quarter)
            var quarterOwner = quarterRows.ToDictionary(r => r.Id, r => rootIdSet.Contains(r.ParentId) ? null : r.DepartmentId);
            var quarterIds = quarterOwner.Keys.ToList();
            var monthRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.ParentAssignmentId != null && quarterIds.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Period
                    && t.Status != TargetAssignmentStatus.Superseded)
                .Select(t => new { t.KpiDefinitionId, ParentId = t.ParentAssignmentId!.Value, t.EvaluationPeriod.StartDate.Month, t.TargetValue })
                .ToListAsync(ct);
            foreach (var row in monthRows)
            {
                var dept = quarterOwner[row.ParentId];
                if (dept is null || departmentIds.Contains(dept.Value))
                {
                    history.SetMonthTarget(row.KpiDefinitionId, dept, year, row.Month - 1, row.TargetValue);
                }
            }
        }

        await AddBalancesAsync(history, kpis, departmentIds, years, ct);

        // actuals: attributed to the owning department (a team counts for its department), grouped by quarter; the result
        // of someone who changed departments stays where they worked that day
        var stays = uow.Repository<EmployeeDepartmentHistory>().Query(false);
        var ownerToDept = (await LoadUnitOwnersAsync(departmentIds, ct)).ToDictionary(o => o.Key, o => (Guid?)o.Value);
        ownerToDept[branchId] = null;
        var owners = ownerToDept.Keys.ToList();
        var from = new DateOnly(years.Min(), 1, 1);
        var to = new DateOnly(years.Max(), 12, 31);
        var ratings = uow.Repository<ServiceRating>().Query(false);
        var actuals = await ServiceRatingKpi.LedgerRows(uow.ActualProgresses.Query(false), ratings)
            .AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid
                && a.ProgressDate >= from && a.ProgressDate <= to
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId))
            .Select(a => new
            {
                a.TargetAssignment.KpiDefinitionId,
                Owner = a.TargetAssignment.DepartmentId ?? stays
                    .Where(h => h.EmployeeId == a.TargetAssignment.EmployeeId && h.EffectiveFrom <= a.ProgressDate
                        && (h.EffectiveTo == null || a.ProgressDate < h.EffectiveTo))
                    .Select(h => (Guid?)h.DepartmentId).FirstOrDefault() ?? a.TargetAssignment.Employee!.DepartmentId,
                a.ProgressDate.Year,
                a.ProgressDate.Month,
                a.Value,
                a.Denominator,
            })
            .Where(x => owners.Contains(x.Owner))
            .GroupBy(x => new { x.KpiDefinitionId, x.Owner, x.Year, x.Month })
            .Select(g => new { g.Key.KpiDefinitionId, g.Key.Owner, g.Key.Year, g.Key.Month, Total = g.Sum(x => x.Value), Count = g.Count(), AvgDen = g.Sum(x => x.Denominator ?? 1m), RatioDen = g.Sum(x => x.Denominator ?? 0m) })
            .ToListAsync(ct);

        foreach (var a in actuals)
        {
            var dept = ownerToDept[a.Owner];
            history.AddActual(a.KpiDefinitionId, null, a.Year, a.Month - 1, new(a.Total, a.Count, a.AvgDen, a.RatioDen));
            if (dept is not null)
            {
                history.AddActual(a.KpiDefinitionId, dept, a.Year, a.Month - 1, new(a.Total, a.Count, a.AvgDen, a.RatioDen));
            }
        }

        var ratedKpis = kpis.DistinctBy(k => k.Id).Where(ServiceRatingKpi.ReadsRatings).ToList();
        if (ratedKpis.Count > 0)
        {
            var scoped = ratings.Where(r => r.RatingDate >= from && r.RatingDate <= to && owners.Contains(r.Employee.DepartmentId));
            var ownerOf = await scoped.AsNoTracking().Select(r => new { r.EmployeeId, r.Employee.DepartmentId }).Distinct()
                .ToDictionaryAsync(r => r.EmployeeId, r => r.DepartmentId, ct);
            foreach (var day in await ServiceRatingKpi.ReadDaysAsync(scoped, ct))
            {
                var dept = ownerToDept[ownerOf[day.EmployeeId]];
                foreach (var kpi in ratedKpis)
                {
                    var actual = PlanActual.Of(day, kpi);
                    history.AddActual(kpi.Id, null, day.Date.Year, day.Date.Month - 1, actual);
                    if (dept is not null)
                    {
                        history.AddActual(kpi.Id, dept, day.Date.Year, day.Date.Month - 1, actual);
                    }
                }
            }
        }

        // EX06B: eBank / Auto Saving rebuild their CIF set for every month, quarter and year of the branch and each unit.
        var distinctIds = kpis.Where(KpiDistinctCustomerReader.Applies).Select(k => k.Id).Distinct().ToList();
        if (distinctIds.Count > 0)
        {
            var rows = await uow.ActualProgresses.Query(false).AsNoTracking()
                .Where(a => a.Status == ActualProgressStatus.Valid && a.ProgressDate >= from && a.ProgressDate <= to
                    && distinctIds.Contains(a.TargetAssignment.KpiDefinitionId))
                .Select(a => new
                {
                    a.Id,
                    a.TargetAssignment.KpiDefinitionId,
                    a.TargetAssignment.EmployeeId,
                    Owner = a.TargetAssignment.DepartmentId ?? stays
                        .Where(h => h.EmployeeId == a.TargetAssignment.EmployeeId && h.EffectiveFrom <= a.ProgressDate
                            && (h.EffectiveTo == null || a.ProgressDate < h.EffectiveTo))
                        .Select(h => (Guid?)h.DepartmentId).FirstOrDefault() ?? a.TargetAssignment.Employee!.DepartmentId,
                    a.ProgressDate,
                    a.Value,
                })
                .Where(x => owners.Contains(x.Owner))
                .ToListAsync(ct);
            var cifs = await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false),
                rows.Select(r => new DistinctProgressRow(r.Id, r.EmployeeId ?? Guid.Empty, r.Value)).ToList(), ct);
            var periods = await uow.Repository<EvaluationPeriod>().Query(false).AsNoTracking()
                .Where(p => p.StartDate >= from && p.EndDate <= to).ToListAsync(ct);
            var memberships = rows.SelectMany(r =>
            {
                var row = new DistinctProgressRow(r.Id, r.EmployeeId ?? Guid.Empty, r.Value);
                var month = r.ProgressDate.Month - 1;
                var levels = ownerToDept[r.Owner] is { } dept ? new Guid?[] { null, dept } : [null];
                return levels.SelectMany(d => new[]
                {
                    (row, (r.KpiDefinitionId, d, r.ProgressDate.Year, month)),
                    (row, (r.KpiDefinitionId, d, r.ProgressDate.Year, PlanHistory.QuarterSlot + month / 3)),
                    (row, (r.KpiDefinitionId, d, r.ProgressDate.Year, PlanHistory.YearSlot)),
                });
            });
            history.SetDistinct(KpiDistinctCustomerReader.CountGroups(memberships, cifs, key =>
            {
                var (_, _, year, slot) = key;
                var (start, months) = slot == PlanHistory.YearSlot ? (new DateOnly(year, 1, 1), 12)
                    : slot >= PlanHistory.QuarterSlot ? (new DateOnly(year, (slot - PlanHistory.QuarterSlot) * 3 + 1, 1), 3)
                    : (new DateOnly(year, slot + 1, 1), 1);
                return KpiDistinctCustomerReader.IsClosed(periods, start, start.AddMonths(months).AddDays(-1));
            }));
        }

        return history;
    }

    /// <summary>The balances recorded on each month's last day, added up over the people of a department and of the branch.</summary>
    private async Task AddBalancesAsync(
        PlanHistory history, IReadOnlyCollection<KpiDefinition> kpis, IReadOnlyCollection<Guid> departmentIds, IReadOnlyList<int> years, CancellationToken ct)
    {
        var balances = kpis.Where(k => k.AggregationType == KpiAggregationType.Balance).Select(k => k.Id).Distinct().ToList();
        if (balances.Count == 0)
        {
            return;
        }

        // the running month has yesterday's
        var today = clock.GetBusinessToday();
        var dates = years.SelectMany(y => Enumerable.Range(1, 12).Select(m => new DateOnly(y, m, 1))).Where(d => d <= today)
            .Select(d => KpiBalanceSnapshotReader.ClosingDate(d.AddMonths(1).AddDays(-1), today)).Distinct().ToList();
        var owners = await LoadUnitOwnersAsync(departmentIds, ct);
        var readings = (await KpiBalanceSnapshotReader.WithUnitsAsync(uow, balances, dates, ct)).Where(r => owners.ContainsKey(r.Unit));
        foreach (var group in readings.GroupBy(r => (r.KpiId, Dept: owners[r.Unit], r.Date)))
        {
            var actual = new PlanActual(group.Sum(r => r.Value), 1, 0m, 0m);
            history.AddActual(group.Key.KpiId, group.Key.Dept, group.Key.Date.Year, group.Key.Date.Month - 1, actual);
            history.AddActual(group.Key.KpiId, null, group.Key.Date.Year, group.Key.Date.Month - 1, actual);
        }
    }

    /// <summary>Year, quarter and month targets and monthly actuals per (KPI, department or branch, year).</summary>
    private sealed class PlanHistory
    {
        private readonly Dictionary<(Guid Kpi, Guid? Dept, int Year), decimal> targets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Dept, int Year, int Quarter), decimal> quarterTargets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Dept, int Year, int Month), decimal> monthTargets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Dept, int Year, int Month), PlanActual> actuals = [];

        public const int QuarterSlot = 100;
        public const int YearSlot = -1;
        private Dictionary<(Guid Kpi, Guid? Dept, int Year, int Slot), decimal?> distinct = [];

        public void SetTarget(Guid kpi, Guid? dept, int year, decimal value) => targets[(kpi, dept, year)] = value;

        /// <summary>EX06B distinct-customer actuals by month (0-11), quarter (QuarterSlot + 0-3) and year (YearSlot).</summary>
        public void SetDistinct(Dictionary<(Guid Kpi, Guid? Dept, int Year, int Slot), decimal?> values) => distinct = values;

        public void SetQuarterTarget(Guid kpi, Guid? dept, int year, int quarter, decimal value) =>
            quarterTargets[(kpi, dept, year, quarter)] = value;

        public void SetMonthTarget(Guid kpi, Guid? dept, int year, int month, decimal value) =>
            monthTargets[(kpi, dept, year, month)] = value;

        /// <param name="month">0-11.</param>
        public void AddActual(Guid kpi, Guid? dept, int year, int month, PlanActual actual)
        {
            var key = (kpi, dept, year, month);
            actuals[key] = actuals.TryGetValue(key, out var current) ? current + actual : actual;
        }

        /// <summary>
        /// SUM KPIs add the values up; AVG and RATIO divide by their observations for the month, quarter and year; other KPIs
        /// average the values of the month, of the quarter and of the year (the quarter averages). A NO_AGGREGATION KPI is a
        /// balance at the end of the period, like a BALANCE: its latest month counts.
        /// </summary>
        public List<YearPlanHistoryDto> For(KpiDefinition kpi, Guid? dept, IReadOnlyList<int> years)
        {
            var additive = kpi.AggregationType == KpiAggregationType.Sum;
            var empty = new PlanActual(0m, 0, 0m, 0m);
            return years.Select(year =>
            {
                var byMonth = Enumerable.Range(0, 12).Select(m => actuals.GetValueOrDefault((kpi.Id, dept, year, m)) ?? empty).ToList();
                var months = byMonth.Select(a => a.Actual(kpi)).ToList();
                var closing = kpi.AggregationType is KpiAggregationType.NoAggregation or KpiAggregationType.Balance;
                var quarters = Enumerable.Range(0, 4).Select(q => closing
                    ? months.Skip(q * 3).Take(3).LastOrDefault(v => v is not null)
                    : byMonth.Skip(q * 3).Take(3).Aggregate((x, y) => x + y).Actual(kpi)).ToList();
                var present = quarters.Where(v => v is not null).Select(v => v!.Value).ToList();
                decimal? actual = present.Count == 0 ? null
                    : additive ? present.Sum()
                    : closing ? present[^1]
                    : PlanActual.ByObservations(kpi) ? byMonth.Aggregate((x, y) => x + y).Actual(kpi)
                    : Math.Round(present.Average(), 4);
                if (KpiDistinctCustomerReader.Applies(kpi))
                {
                    months = Enumerable.Range(0, 12).Select(m => distinct.GetValueOrDefault((kpi.Id, dept, year, m))).ToList();
                    quarters = Enumerable.Range(0, 4).Select(q => distinct.GetValueOrDefault((kpi.Id, dept, year, QuarterSlot + q))).ToList();
                    actual = distinct.GetValueOrDefault((kpi.Id, dept, year, YearSlot));
                }

                decimal? target = targets.TryGetValue((kpi.Id, dept, year), out var t) ? t : null;
                var targetQuarters = Enumerable.Range(0, 4)
                    .Select(q => quarterTargets.TryGetValue((kpi.Id, dept, year, q), out var v) ? (decimal?)v : null)
                    .ToList();
                var targetMonths = Enumerable.Range(0, 12)
                    .Select(m => monthTargets.TryGetValue((kpi.Id, dept, year, m), out var v) ? (decimal?)v : null)
                    .ToList();
                return new YearPlanHistoryDto(year, target, actual, quarters, targetQuarters)
                {
                    ActualMonths = months,
                    TargetMonths = targetMonths,
                };
            }).ToList();
        }
    }
}
