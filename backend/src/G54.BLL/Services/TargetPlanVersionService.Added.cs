using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// KPIs and departments a DRAFT version gives on top of the plan in effect (contract "Add a KPI or a department"). Who gets
/// a KPI has a line of the year; a quarter it does not start in has no line. The rows they become are only written with the
/// version, until then they are read as rows of 0 (<see cref="PlanRows.IsNew"/>).
/// </summary>
public sealed partial class TargetPlanVersionService
{
    public async Task<TargetPlanVersionDetailDto> SaveKpisAsync(
        Guid versionId, SaveTargetPlanVersionKpisRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var version = await LoadVersionAsync(versionId, userId, true, cancellationToken);
        EnsureDraft(version);
        var plan = await LoadPlanAsync(version.BranchId, version.Year, false, cancellationToken);
        var removed = (request.Remove ?? []).Select(r => r.KpiId).ToHashSet();
        var sharedOut = await uow.KpiDefinitions.Query(false).AsNoTracking()
            .Where(k => removed.Contains(k.Id) && (k.AggregationType == KpiAggregationType.Sum || k.AggregationType == KpiAggregationType.Balance))
            .Select(k => k.Id)
            .ToListAsync(cancellationToken);
        foreach (var item in request.Remove ?? [])
        {
            Remove(version, plan, item, sharedOut.Contains(item.KpiId));
        }

        foreach (var item in request.Add ?? [])
        {
            await AddAsync(version, plan, item, cancellationToken);
        }

        version.UpdatedAt = DateTimeOffset.UtcNow;
        version.UpdatedBy = userId;
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(versionId, userId, cancellationToken);
    }

    private static void EnsureDraft(TargetPlanVersion version)
    {
        if (version.Status != TargetPlanVersionStatuses.Draft)
        {
            throw new ConflictException("Chỉ sửa được phiên bản nháp.", ErrorCodes.TargetInvalidState);
        }
    }

    private void Remove(TargetPlanVersion version, PlanRows plan, TargetPlanVersionKpiInput item, bool sharedOut)
    {
        if (plan.Find(item.KpiId, item.DepartmentId, plan.YearPeriod.Id) is not null)
        {
            throw new ConflictException("KPI đang áp dụng, không bỏ được giữa năm.", ErrorCodes.TargetInvalidState);
        }

        Drop(version, version.Lines.Where(l => l.KpiDefinitionId == item.KpiId && (item.DepartmentId is null || l.DepartmentId == item.DepartmentId)));
        if (!sharedOut)
        {
            // the branch has a level of its own
            return;
        }

        var left = version.Lines.Where(l => l.KpiDefinitionId == item.KpiId).ToList();
        if (left.Any(l => l.DepartmentId is not null))
        {
            SumBranch(version, plan, item.KpiId);
            return;
        }

        // no department has it any more: the branch is back at the number in effect, or has none yet
        foreach (var line in left)
        {
            if (plan.Find(item.KpiId, null, line.EvaluationPeriodId) is { } row)
            {
                line.TargetValue = row.TargetValue;
            }
            else if (line.EvaluationPeriodId == plan.YearPeriod.Id)
            {
                line.TargetValue = 0m;
            }
            else
            {
                Drop(version, [line]);
            }
        }
    }

    private void Give(TargetPlanVersion version, TargetPlanVersionLine line)
    {
        version.Lines.Add(line);
        db.Add(line);
    }

    private void Drop(TargetPlanVersion version, IEnumerable<TargetPlanVersionLine> lines)
    {
        foreach (var line in lines.ToList())
        {
            version.Lines.Remove(line);
            db.Remove(line);
        }
    }

    private async Task AddAsync(TargetPlanVersion version, PlanRows plan, TargetPlanVersionKpiInput item, CancellationToken ct)
    {
        var kpi = await uow.KpiDefinitions.Query(false).AsNoTracking().FirstOrDefaultAsync(k => k.Id == item.KpiId, ct);
        if (kpi is null || (kpi.Status != KpiStatus.Active && plan.Find(item.KpiId, null, plan.YearPeriod.Id) is null))
        {
            throw new BusinessRuleException(ErrorCodes.TargetImportKpiInactive, "Có KPI không tồn tại hoặc không ở trạng thái hoạt động.", 422);
        }

        bool Has(Guid? owner) => version.Lines.Any(l => l.KpiDefinitionId == kpi.Id && l.DepartmentId == owner);
        if (!Has(null))
        {
            Give(version, NewLine(kpi.Id, null, plan.YearPeriod.Id));
        }

        if (item.DepartmentId is not { } departmentId || Has(departmentId))
        {
            return;
        }

        if (plan.Departments.All(d => d.Id != departmentId))
        {
            throw new BusinessRuleException(ErrorCodes.TargetDepartmentNotInBranch, "Phòng không thuộc chi nhánh.", 422);
        }

        if (kpi.AggregationType == KpiAggregationType.NoAggregation)
        {
            throw new ValidationException($"KPI {kpi.Code} áp dụng chung cho chi nhánh, không giao theo phòng.");
        }

        if (IsFixed(kpi, plan))
        {
            throw new ValidationException($"KPI {kpi.Code} có chỉ tiêu 0 cả năm: không điều chỉnh trong năm.");
        }

        if (!await IsStaffedAsync(kpi.Id, departmentId, plan, ct))
        {
            throw new BusinessRuleException(ErrorCodes.TargetDepartmentNotEligible, $"Phòng không có nhân sự phụ trách KPI {kpi.Code}.", 422);
        }

        Give(version, NewLine(kpi.Id, departmentId, plan.YearPeriod.Id));
    }

    private async Task<bool> IsStaffedAsync(Guid kpiId, Guid departmentId, PlanRows plan, CancellationToken ct) =>
        (await TargetEmployeeEligibility.LoadAsync(uow, departmentId, kpiId, plan.YearPeriod, clock.GetBusinessToday(), ct)).Eligible.Count > 0;

    private static TargetPlanVersionLine NewLine(Guid kpiId, Guid? owner, Guid periodId) =>
        new() { KpiDefinitionId = kpiId, DepartmentId = owner, EvaluationPeriodId = periodId };

    // ---------------------------------------------------------------- the rows they become

    /// <summary>The plan in effect with the rows an open version would add to it, at 0 and not saved.</summary>
    private async Task<PlanRows> LoadPlanAsync(TargetPlanVersion version, bool tracked, CancellationToken ct)
    {
        var plan = await LoadPlanAsync(version.BranchId, version.Year, tracked, ct);
        if (version.Status is not (TargetPlanVersionStatuses.Draft or TargetPlanVersionStatuses.PendingDm))
        {
            return plan;
        }

        var periods = (await LoadPeriodsAsync(plan.YearPeriod, ct)).ToDictionary(p => p.Period.Id);
        // the branch before its departments, a year before its quarters, a quarter before its months
        var missing = version.Lines
            .Where(l => periods.ContainsKey(l.EvaluationPeriodId) && plan.Find(l.KpiDefinitionId, l.DepartmentId, l.EvaluationPeriodId) is null)
            .OrderBy(l => l.DepartmentId is not null)
            .ThenBy(l => periods[l.EvaluationPeriodId].Type switch { "YEAR" => 0, "QUARTER" => 1, _ => 2 })
            .ToList();
        foreach (var line in missing)
        {
            var period = periods[line.EvaluationPeriodId];
            var isYear = period.Type == "YEAR";
            var above = period.Type == "MONTH" ? periods.Values.First(p => p.Type == "QUARTER" && p.Index == period.Quarter).Period.Id : plan.YearPeriod.Id;
            var parent = !isYear ? plan.Find(line.KpiDefinitionId, line.DepartmentId, above)
                : line.DepartmentId is null ? null : plan.Find(line.KpiDefinitionId, null, plan.YearPeriod.Id);
            if (parent is null && !(isYear && line.DepartmentId is null))
            {
                continue;
            }

            plan.AddNew(new TargetAssignment
            {
                Id = Guid.NewGuid(),
                ParentAssignmentId = parent?.Id,
                DepartmentId = line.DepartmentId ?? plan.BranchId,
                KpiDefinitionId = line.KpiDefinitionId,
                EvaluationPeriodId = line.EvaluationPeriodId,
                SplitDimension = !isYear ? TargetSplitDimension.Period : line.DepartmentId is null ? null : TargetSplitDimension.Org,
                Status = TargetAssignmentStatus.Active,
                EffectiveFrom = period.Period.StartDate,
            });
        }

        return plan;
    }

    /// <summary>Saves the new rows among the changed ones, each on the next free version of its owner and period.</summary>
    private async Task SaveNewRowsAsync(PlanRows plan, IEnumerable<TargetAssignment> changed, DateTimeOffset now, CancellationToken ct)
    {
        var rows = changed.Where(plan.IsNew).ToList();
        var kpiIds = rows.Select(r => r.KpiDefinitionId).Distinct().ToList();
        var departmentIds = rows.Select(r => r.DepartmentId).Distinct().ToList();
        var used = rows.Count == 0 ? [] : (await uow.TargetAssignments.Query(false).AsNoTracking()
                .Where(t => t.EmployeeId == null && kpiIds.Contains(t.KpiDefinitionId) && departmentIds.Contains(t.DepartmentId))
                .GroupBy(t => new { t.KpiDefinitionId, t.DepartmentId, t.EvaluationPeriodId })
                .Select(g => new { g.Key, Version = g.Max(t => t.Version) })
                .ToListAsync(ct))
            .ToDictionary(x => (x.Key.KpiDefinitionId, x.Key.DepartmentId, x.Key.EvaluationPeriodId), x => x.Version);
        foreach (var row in rows)
        {
            row.Version = used.GetValueOrDefault((row.KpiDefinitionId, row.DepartmentId, row.EvaluationPeriodId)) + 1;
            Approve(row, now);
            await uow.TargetAssignments.AddAsync(row, ct);
        }
    }

    private static void Approve(TargetAssignment row, DateTimeOffset now)
    {
        row.CreatedAt = now;
        row.UpdatedAt = now;
        row.AssignedAt = now;
        row.ApprovedAt = now;
    }

    /// <summary>
    /// Whoever gets a KPI has a number for every quarter from the first one on, and a KPI a department works on is given to one
    /// (400 otherwise).
    /// </summary>
    private async Task EnsureNewCompleteAsync(TargetPlanVersion version, PlanRows plan, CancellationToken ct)
    {
        var quarters = (await LoadPeriodsAsync(plan.YearPeriod, ct)).Where(p => p.Type == "QUARTER").OrderBy(p => p.Index).ToList();
        var owners = version.Lines.Where(l => l.EvaluationPeriodId == plan.YearPeriod.Id
            && plan.Find(l.KpiDefinitionId, l.DepartmentId, plan.YearPeriod.Id) is { } row && plan.IsNew(row)).ToList();
        var kpiIds = owners.Select(o => o.KpiDefinitionId).ToHashSet();
        var kpis = await uow.KpiDefinitions.Query(false).AsNoTracking().Where(k => kpiIds.Contains(k.Id)).ToDictionaryAsync(k => k.Id, ct);
        var problems = new List<string>();
        foreach (var owner in owners)
        {
            var kpi = kpis[owner.KpiDefinitionId];
            var name = plan.Departments.FirstOrDefault(d => d.Id == owner.DepartmentId)?.Name ?? "chi nhánh";
            var split = version.Lines.Any(l => l.KpiDefinitionId == kpi.Id && l.DepartmentId is not null);
            if (owner.DepartmentId is null && !split && kpi.AggregationType != KpiAggregationType.NoAggregation)
            {
                foreach (var department in plan.Departments)
                {
                    if (await IsStaffedAsync(kpi.Id, department.Id, plan, ct))
                    {
                        problems.Add($"{kpi.Code}: chưa giao cho phòng nào.");
                        break;
                    }
                }
            }

            var given = quarters.Where(q => version.Lines.Any(l =>
                l.KpiDefinitionId == kpi.Id && l.DepartmentId == owner.DepartmentId && l.EvaluationPeriodId == q.Period.Id)).ToList();
            var missing = given.Count == 0 ? [] : quarters.SkipWhile(q => q != given[0]).Except(given).ToList();
            if (given.Count == 0 && !(owner.DepartmentId is null && split && kpi.AggregationType.IsSplit()))
            {
                problems.Add($"{kpi.Code} – {name}: chưa có chỉ tiêu.");
            }
            else if (missing.Count > 0)
            {
                problems.Add($"{kpi.Code} – {name}: thiếu {string.Join(", ", missing.Select(q => $"quý {q.Index}"))}.");
            }
        }

        if (problems.Count > 0)
        {
            throw new ValidationException(string.Join(" ", problems));
        }
    }

    /// <summary>
    /// Everyone in the department who can work on a KPI it has just been given and stays to the end of the year, with nothing
    /// of it yet; nobody while the department has not given its year to its people.
    /// </summary>
    private async Task<List<TargetAssignment>> NewHoldersAsync(KpiDefinition kpi, TargetAssignment deptYear, PlanRows plan, CancellationToken ct)
    {
        var departmentId = deptYear.DepartmentId!.Value;
        if (!plan.IsNew(deptYear) || !(await DepartmentsWithEmployeeTargetsAsync(plan, ct)).Contains(departmentId))
        {
            return [];
        }

        var (eligible, _, _) = await TargetEmployeeEligibility.LoadAsync(uow, departmentId, kpi.Id, plan.YearPeriod, clock.GetBusinessToday(), ct);
        var hierarchy = await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), ct);
        var stays = await DepartmentMembership.StaysAsync(
            uow.Repository<EmployeeDepartmentHistory>().Query(false), eligible.Select(e => e.Id).ToList(), [.. hierarchy.Subtree(departmentId)], ct);
        return eligible
            .Where(e => !(stays.GetValueOrDefault(e.Id)?.LeavesOn <= plan.YearPeriod.EndDate))
            .Select(e => new TargetAssignment
            {
                Id = Guid.NewGuid(),
                ParentAssignmentId = deptYear.Id,
                EmployeeId = e.Id,
                Employee = e,
                KpiDefinitionId = kpi.Id,
                EvaluationPeriodId = plan.YearPeriod.Id,
                SplitDimension = TargetSplitDimension.Org,
                Status = TargetAssignmentStatus.Active,
                EffectiveFrom = plan.YearPeriod.StartDate,
            })
            .ToList();
    }

    /// <summary>Saves the year row of someone who gets a KPI for the first time.</summary>
    private async Task SaveNewHolderAsync(TargetAssignment year, DateTimeOffset now, CancellationToken ct)
    {
        year.Version = 1 + (await uow.TargetAssignments.Query(false)
            .Where(t => t.EmployeeId == year.EmployeeId && t.KpiDefinitionId == year.KpiDefinitionId && t.EvaluationPeriodId == year.EvaluationPeriodId)
            .MaxAsync(t => (int?)t.Version, ct) ?? 0);
        // only read to name the person
        year.Employee = null;
        Approve(year, now);
        await uow.TargetAssignments.AddAsync(year, ct);
    }
}
