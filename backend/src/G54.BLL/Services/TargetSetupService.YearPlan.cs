using System.Text.Json;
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

        var rowsByYear = roots.GroupBy(r => r.Year).ToDictionary(g => g.Key, g => g.ToList());
        return rowsByYear.Keys.Union(versions.Keys)
            .OrderByDescending(year => year)
            .Select(year =>
            {
                var rows = rowsByYear.GetValueOrDefault(year) ?? [];
                var version = versions.GetValueOrDefault(year);
                var status = rows.Count == 0 || rows.Any(r => r.Status == TargetAssignmentStatus.Draft) ? "DRAFT"
                    : rows.All(r => r.Status == TargetAssignmentStatus.Closed) ? "CLOSED"
                    : "ACTIVE";
                var yearDone = rows.Where(r => r.ValueSource != TargetValueSources.Empty).ToList();
                // an average / ratio KPI keeps its year value in every quarter, so it is split once its year is set
                var quarterDone = yearDone.Count(r => !IsPeriodAdditive(r.AggregationType) || quarterCounts.GetValueOrDefault(r.Id) >= 4);
                DateTimeOffset? updated = rows.Count == 0 ? null : rows.Max(r => r.UpdatedAt);
                if (version is not null && (updated is null || version.UpdatedAt > updated))
                {
                    updated = version.UpdatedAt;
                }

                return new YearPlanSummaryDto(year, status, rows.Count, yearDone.Count, quarterDone, version?.Count ?? 0, updated);
            })
            .ToList();
    }

    public async Task<YearPlanDto> GetYearPlanAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken)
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

        var catalog = await LoadPlanCatalogAsync(branchId, year, branchYearRows.Select(r => r.KpiDefinitionId).ToHashSet(), cancellationToken);
        if (yearPeriod is null || branchYearRows.Count == 0)
        {
            // A year started with no KPI (empty start) is a DRAFT plan: it opens on the department view.
            var started = yearPeriod is not null && await drafts.HasStartedAsync(branchId, year, cancellationToken);
            return new YearPlanDto(branchId, branch.Code, year, yearPeriod is not null, started ? "DRAFT" : "NONE", historyYears, departmentDtos, [], catalog);
        }

        var status = branchYearRows.All(r => r.Status == TargetAssignmentStatus.Active) ? "ACTIVE" : "DRAFT";
        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, cancellationToken)).OrderBy(p => p.StartDate).ToList();
        var tree = await LoadPlanTreeAsync(branchYearRows, false, cancellationToken);
        var kpiIds = branchYearRows.Select(r => r.KpiDefinitionId).Distinct().ToList();
        var departmentIds = departments.Select(d => d.Id).ToList();
        var headcount = await CountEligibleHeadcountBatchAsync(kpiIds, departmentIds, yearPeriod.StartDate, cancellationToken);
        var history = await LoadPlanHistoryAsync(branchId, departments, branchYearRows.Select(r => r.KpiDefinition).ToList(), historyYears, cancellationToken);

        var kpis = new List<YearPlanKpiDto>();
        foreach (var row in branchYearRows.OrderBy(r => r.KpiDefinition.KpiGroup.Code).ThenBy(r => r.KpiDefinition.Code))
        {
            var kpi = row.KpiDefinition;
            var additive = IsPeriodAdditive(kpi.AggregationType);
            var branchQuarters = quarterPeriods.Select(q =>
                additive
                    ? PlanValue(tree.QuarterOf(row.Id, q.Id))
                    : new YearPlanValueDto(IsEmptyValue(row) ? null : row.TargetValue, null)).ToList();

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
                        deptYear is null
                            ? new YearPlanValueDto(null, null)
                            : additive ? PlanValue(tree.QuarterOf(deptYear.Id, q.Id)) : new YearPlanValueDto(deptYear.TargetValue, null)).ToList();
                    deptCells.Add(new YearPlanDepartmentCellDto(
                        dept.Id, hc > 0, hc, deptYear?.Id, PlanValue(deptYear), deptQuarters,
                        history.For(kpi, dept.Id, historyYears)));
                }
            }

            kpis.Add(new YearPlanKpiDto(
                kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(), kpi.Direction.ToEnumString(),
                kpi.KpiGroup.Code, kpi.KpiGroup.Name, row.Id, row.Status.ToEnumString(),
                PlanValue(row), branchQuarters, history.For(kpi, null, historyYears), deptCells));
        }

        return new YearPlanDto(branchId, branch.Code, year, true, status, historyYears, departmentDtos, kpis, catalog);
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

        var tree = await LoadPlanTreeAsync(remove, true, cancellationToken);
        var toDelete = new List<TargetAssignment>();
        foreach (var row in remove)
        {
            var subtree = tree.SubtreeOf(row.Id);
            if (row.Status != TargetAssignmentStatus.Draft || subtree.Any(r => r.Status != TargetAssignmentStatus.Draft))
            {
                throw new ConflictException($"KPI {row.KpiDefinition.Code} đã phát hành, không bỏ được.", ErrorCodes.TargetInvalidState);
            }

            toDelete.AddRange(subtree);
            toDelete.Add(row);
        }

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            // children first: the parent FK is RESTRICT
            uow.TargetAssignments.RemoveRange(toDelete.Where(r => r.SplitDimension == TargetSplitDimension.Period).ToList());
            await uow.SaveChangesAsync(ct);
            uow.TargetAssignments.RemoveRange(toDelete.Where(r => r.SplitDimension != TargetSplitDimension.Period).ToList());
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
        var tree = await LoadPlanTreeAsync(rows.Where(r => touchedKpiIds.Contains(r.KpiDefinitionId)).ToList(), true, cancellationToken);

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

            if (cell.Value is < 0)
            {
                throw new ValidationException("Số chỉ tiêu phải >= 0.");
            }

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
                var additive = IsPeriodAdditive(row.KpiDefinition.AggregationType);
                var source = NormalizeSource(cell.Source);
                if (cell.DepartmentId is null)
                {
                    row.TargetValue = cell.Value ?? 0m;
                    row.ValueSource = cell.Value is null ? TargetValueSources.Empty : source;
                    if (!additive)
                    {
                        foreach (var quarter in tree.QuartersOf(row.Id))
                        {
                            quarter.TargetValue = row.TargetValue;
                        }
                    }

                    continue;
                }

                var deptId = cell.DepartmentId.Value;
                var deptYear = tree.DeptYearOf(row.Id, deptId);
                if (cell.Value is null)
                {
                    if (deptYear is not null)
                    {
                        removed.AddRange(tree.QuartersOf(deptYear.Id));
                        removed.Add(deptYear);
                        tree.Forget(deptYear);
                    }

                    continue;
                }

                var oldValue = deptYear?.TargetValue;
                if (deptYear is null)
                {
                    deptYear = new TargetAssignment
                    {
                        Id = Guid.NewGuid(),
                        ParentAssignmentId = row.Id,
                        DepartmentId = deptId,
                        KpiDefinitionId = row.KpiDefinitionId,
                        EvaluationPeriodId = yearPeriod.Id,
                        SplitDimension = TargetSplitDimension.Org,
                        Status = TargetAssignmentStatus.Draft,
                        Version = 1,
                        CreatedAt = now,
                        AssignedAt = now,
                        EffectiveFrom = yearPeriod.StartDate,
                    };
                    await uow.TargetAssignments.AddAsync(deptYear, ct);
                    tree.Remember(deptYear);
                }

                deptYear.TargetValue = cell.Value.Value;
                deptYear.ValueSource = source;
                if (!additive)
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

            uow.TargetAssignments.RemoveRange(removed.Where(r => r.SplitDimension == TargetSplitDimension.Period).ToList());
            await uow.SaveChangesAsync(ct);
            uow.TargetAssignments.RemoveRange(removed.Where(r => r.SplitDimension != TargetSplitDimension.Period).ToList());
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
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
        var tree = await LoadPlanTreeAsync(rows.Where(r => touchedKpiIds.Contains(r.KpiDefinitionId)).ToList(), true, cancellationToken);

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

            if (!IsPeriodAdditive(row.KpiDefinition.AggregationType))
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
                if (tree.DeptYearOf(row.Id, deptId) is null)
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

            // the branch quarters of a KPI split by department are the department totals
            foreach (var kpiId in touchedKpiIds)
            {
                var row = rowByKpi[kpiId];
                var deptYears = tree.DeptYearsOf(row.Id);
                if (deptYears.Count == 0)
                {
                    continue;
                }

                var totals = quarterPeriods.Select(q =>
                {
                    var values = deptYears.Select(d => tree.QuarterOf(d.Id, q.Id)?.TargetValue).Where(v => v is not null).ToList();
                    return values.Count == 0 ? (decimal?)null : values.Sum();
                }).ToList();
                removed.AddRange(await UpsertQuartersAsync(tree, row, quarterPeriods, totals, [], ct));
            }

            uow.TargetAssignments.RemoveRange(removed);
            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetYearPlanAsync(request.BranchId, request.Year, userId, cancellationToken);
    }

    /// <summary>Sets the 4 quarter rows under <paramref name="parent"/>; a null value removes the row (returned for deletion).</summary>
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
                    removed.Add(existing);
                    tree.Forget(existing);
                }

                continue;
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

    /// <summary>Department-year and quarter rows under the given branch-year rows, indexed for the plan.</summary>
    private async Task<PlanTree> LoadPlanTreeAsync(IReadOnlyCollection<TargetAssignment> branchYearRows, bool tracked, CancellationToken ct)
    {
        var rootIds = branchYearRows.Select(r => r.Id).ToList();
        var query = uow.TargetAssignments.Query(false);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var children = await query
            .Where(t => t.ParentAssignmentId != null && rootIds.Contains(t.ParentAssignmentId.Value)
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        var deptYearIds = children.Where(c => c.SplitDimension == TargetSplitDimension.Org).Select(c => c.Id).ToList();
        var grandchildren = await query
            .Where(t => t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        return new PlanTree(children.Concat(grandchildren));
    }

    /// <summary>The plan's child rows by parent: department-years (ORG) and quarters (PERIOD).</summary>
    private sealed class PlanTree
    {
        private readonly List<TargetAssignment> rows;

        public PlanTree(IEnumerable<TargetAssignment> rows) => this.rows = rows.ToList();

        public TargetAssignment? QuarterOf(Guid parentId, Guid periodId) =>
            rows.FirstOrDefault(r => r.ParentAssignmentId == parentId && r.EvaluationPeriodId == periodId && r.SplitDimension == TargetSplitDimension.Period);

        public List<TargetAssignment> QuartersOf(Guid parentId) =>
            rows.Where(r => r.ParentAssignmentId == parentId && r.SplitDimension == TargetSplitDimension.Period).ToList();

        public TargetAssignment? DeptYearOf(Guid branchYearId, Guid departmentId) =>
            rows.FirstOrDefault(r => r.ParentAssignmentId == branchYearId && r.SplitDimension == TargetSplitDimension.Org && r.DepartmentId == departmentId);

        public List<TargetAssignment> DeptYearsOf(Guid branchYearId) =>
            rows.Where(r => r.ParentAssignmentId == branchYearId && r.SplitDimension == TargetSplitDimension.Org).ToList();

        public List<TargetAssignment> SubtreeOf(Guid branchYearId)
        {
            var direct = rows.Where(r => r.ParentAssignmentId == branchYearId).ToList();
            var deptIds = direct.Where(r => r.SplitDimension == TargetSplitDimension.Org).Select(r => r.Id).ToHashSet();
            return direct.Concat(rows.Where(r => r.ParentAssignmentId is { } p && deptIds.Contains(p))).ToList();
        }

        public void Remember(TargetAssignment row) => rows.Add(row);

        public void Forget(TargetAssignment row) => rows.Remove(row);
    }

    // ---------------------------------------------------------------- history (targets and actuals of past years)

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
                .Select(t => new { t.KpiDefinitionId, t.DepartmentId, ParentId = t.ParentAssignmentId!.Value, t.EvaluationPeriod.StartDate.Month, t.TargetValue })
                .ToListAsync(ct);
            foreach (var row in quarterRows)
            {
                var dept = rootIdSet.Contains(row.ParentId) ? null : row.DepartmentId;
                if (dept is null || departmentIds.Contains(dept.Value))
                {
                    history.SetQuarterTarget(row.KpiDefinitionId, dept, year, (row.Month - 1) / 3, row.TargetValue);
                }
            }
        }

        // actuals: attributed to the owning department (a team counts for its department), grouped by quarter
        var teams = await uow.Departments.Query(false)
            .AsNoTracking()
            .Where(d => d.ParentDepartmentId != null && departmentIds.Contains(d.ParentDepartmentId.Value))
            .Select(d => new { d.Id, Parent = d.ParentDepartmentId!.Value })
            .ToListAsync(ct);
        var ownerToDept = departmentIds.ToDictionary(id => id, id => (Guid?)id);
        foreach (var team in teams)
        {
            ownerToDept[team.Id] = team.Parent;
        }

        ownerToDept[branchId] = null;
        var owners = ownerToDept.Keys.ToList();
        var from = new DateOnly(years.Min(), 1, 1);
        var to = new DateOnly(years.Max(), 12, 31);
        var actuals = await uow.ActualProgresses.Query(false)
            .AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid
                && a.ProgressDate >= from && a.ProgressDate <= to
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId))
            .Select(a => new
            {
                a.TargetAssignment.KpiDefinitionId,
                Owner = a.TargetAssignment.DepartmentId ?? a.TargetAssignment.Employee!.DepartmentId,
                a.ProgressDate.Year,
                a.ProgressDate.Month,
                a.Value,
            })
            .Where(x => owners.Contains(x.Owner))
            .GroupBy(x => new { x.KpiDefinitionId, x.Owner, x.Year, Quarter = (x.Month - 1) / 3 })
            .Select(g => new { g.Key.KpiDefinitionId, g.Key.Owner, g.Key.Year, g.Key.Quarter, Total = g.Sum(x => x.Value), Count = g.Count() })
            .ToListAsync(ct);

        foreach (var a in actuals)
        {
            var dept = ownerToDept[a.Owner];
            history.AddActual(a.KpiDefinitionId, null, a.Year, a.Quarter, a.Total, a.Count);
            if (dept is not null)
            {
                history.AddActual(a.KpiDefinitionId, dept, a.Year, a.Quarter, a.Total, a.Count);
            }
        }

        return history;
    }

    /// <summary>Year and quarter targets and quarterly actuals per (KPI, department or branch, year).</summary>
    private sealed class PlanHistory
    {
        private readonly Dictionary<(Guid Kpi, Guid? Dept, int Year), decimal> targets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Dept, int Year, int Quarter), decimal> quarterTargets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Dept, int Year, int Quarter), (decimal Total, int Count)> actuals = [];

        public void SetTarget(Guid kpi, Guid? dept, int year, decimal value) => targets[(kpi, dept, year)] = value;

        public void SetQuarterTarget(Guid kpi, Guid? dept, int year, int quarter, decimal value) =>
            quarterTargets[(kpi, dept, year, quarter)] = value;

        public void AddActual(Guid kpi, Guid? dept, int year, int quarter, decimal total, int count)
        {
            var key = (kpi, dept, year, quarter);
            var current = actuals.GetValueOrDefault(key);
            actuals[key] = (current.Total + total, current.Count + count);
        }

        /// <summary>SUM KPIs add the values up; other KPIs take their average (per quarter, then over the quarters).</summary>
        public List<YearPlanHistoryDto> For(KpiDefinition kpi, Guid? dept, IReadOnlyList<int> years)
        {
            var additive = kpi.AggregationType == KpiAggregationType.Sum;
            return years.Select(year =>
            {
                var quarters = Enumerable.Range(0, 4).Select(q =>
                    actuals.TryGetValue((kpi.Id, dept, year, q), out var a) && a.Count > 0
                        ? (decimal?)(additive ? a.Total : Math.Round(a.Total / a.Count, 4))
                        : null).ToList();
                var present = quarters.Where(v => v is not null).Select(v => v!.Value).ToList();
                decimal? actual = present.Count == 0 ? null : additive ? present.Sum() : Math.Round(present.Average(), 4);
                decimal? target = targets.TryGetValue((kpi.Id, dept, year), out var t) ? t : null;
                var targetQuarters = Enumerable.Range(0, 4)
                    .Select(q => quarterTargets.TryGetValue((kpi.Id, dept, year, q), out var v) ? (decimal?)v : null)
                    .ToList();
                return new YearPlanHistoryDto(year, target, actual, quarters, targetQuarters);
            }).ToList();
        }
    }
}
