using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Publishing a year plan also writes its months (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan: months, progress
/// and versions"): the missing MONTH periods are created, every quarter gets its 3 ACTIVE month rows and version #1 is
/// stored. A SUM quarter keeps the DRAFT months the BM entered when they add up to it; otherwise it is split by
/// "tỷ trọng cùng kỳ năm ngoái" (last year's VALID actuals of the same months). A quarter with neither blocks publishing.
/// A balance quarter without its own months grows in a straight line from the balance before it.
/// </summary>
public sealed partial class TargetSetupService
{
    /// <summary>The 3 month values of one split quarter row; <c>Draft</c> when the BM's DRAFT month rows are kept.</summary>
    private sealed record PublishMonthPlan(Guid QuarterRowId, int Quarter, IReadOnlyList<decimal> Values, bool Draft);

    /// <summary>Plans the months of every split quarter (branch and departments) and lists the quarters that cannot be split.</summary>
    private async Task<(List<PublishMonthPlan> Plans, List<string> Blockers)> PlanPublishMonthsAsync(
        Guid branchId, int year, EvaluationPeriod yearPeriod, CancellationToken ct)
    {
        var rows = await LoadBranchYearRowsAsync(branchId, yearPeriod.Id, false, ct);
        var sumRows = rows.Where(r => r.KpiDefinition.AggregationType.IsSplit()).ToList();
        var tree = await PlanTree.LoadAsync(uow, sumRows, false, ct);
        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, ct))
            .OrderBy(p => p.StartDate).ToList();
        var departments = await LoadPlanDepartmentsAsync(branchId, ct);
        var deptNames = departments.ToDictionary(d => d.Id, d => d.Name);
        PlanHistory? history = null;

        var plans = new List<PublishMonthPlan>();
        var blockers = new List<string>();
        foreach (var row in sumRows)
        {
            var kpi = row.KpiDefinition;
            var unitStep = SuggestionMath.StepFor(kpi.Unit);
            var deptYears = tree.DeptYearsOf(row.Id).Where(d => !IsUnassigned(d, kpi)).ToList();
            var owners = deptYears.Count > 0
                ? deptYears.Select(d => (YearRow: d, Dept: (Guid?)d.DepartmentId)).ToList()
                : [(YearRow: row, Dept: (Guid?)null)];
            var ownerPlans = new List<PublishMonthPlan>();
            foreach (var (yearRow, dept) in owners)
            {
                IReadOnlyList<decimal?>? lastYear = null;
                decimal? opening = null;
                for (var q = 1; q <= quarterPeriods.Count; q++)
                {
                    if (tree.QuarterOf(yearRow.Id, quarterPeriods[q - 1].Id) is not { } quarter)
                    {
                        continue;
                    }

                    var drafts = tree.MonthsOf(quarter.Id).OrderBy(m => m.EffectiveFrom).ToList();
                    if (drafts.Count == 3 && kpi.AggregationType.Total(drafts.Select(m => m.TargetValue)) == quarter.TargetValue)
                    {
                        ownerPlans.Add(new PublishMonthPlan(quarter.Id, q, drafts.Select(m => m.TargetValue).ToList(), true));
                        opening = quarter.TargetValue;
                        continue;
                    }

                    if (kpi.AggregationType == KpiAggregationType.Balance)
                    {
                        if (q == 1)
                        {
                            history ??= await LoadPlanHistoryAsync(branchId, departments, sumRows.Select(r => r.KpiDefinition).ToList(), [year - 1], ct);
                            opening = history.For(kpi, dept, [year - 1])[0].ActualMonths[^1];
                        }

                        ownerPlans.Add(new PublishMonthPlan(quarter.Id, q, KpiSplit.MonthPath(opening ?? quarter.TargetValue, quarter.TargetValue), false));
                        opening = quarter.TargetValue;
                        continue;
                    }

                    if (quarter.TargetValue == 0m)
                    {
                        ownerPlans.Add(new PublishMonthPlan(quarter.Id, q, [0m, 0m, 0m], false));
                        continue;
                    }

                    history ??= await LoadPlanHistoryAsync(branchId, departments, sumRows.Select(r => r.KpiDefinition).ToList(), [year - 1], ct);
                    lastYear ??= history.For(kpi, dept, [year - 1])[0].ActualMonths;
                    var weights = lastYear.Skip((q - 1) * 3).Take(3).Select(v => Math.Max(v ?? 0m, 0m)).ToList();
                    if (weights.Sum() > 0m)
                    {
                        // a quarter smaller than 3 rounding steps is split to the unit instead of landing in one month
                        var step = quarter.TargetValue < unitStep * 3 ? 1m : unitStep;
                        var values = SuggestionMath.DistributeByShare(
                            quarter.TargetValue, weights, step, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);
                        ownerPlans.Add(new PublishMonthPlan(quarter.Id, q, values, false));
                    }
                    else
                    {
                        var owner = dept is { } id ? deptNames.GetValueOrDefault(id, id.ToString()) : "chi nhánh";
                        blockers.Add($"{kpi.Code} – {owner} – Quý {q}: chưa có thực tế cùng kỳ năm ngoái, cần nhập tay 3 tháng");
                    }
                }
            }

            plans.AddRange(ownerPlans);
            if (deptYears.Count == 0)
            {
                continue;
            }

            // the branch months of a KPI split by department are the department totals
            for (var q = 1; q <= quarterPeriods.Count; q++)
            {
                var parts = ownerPlans.Where(p => p.Quarter == q).ToList();
                if (parts.Count > 0 && tree.QuarterOf(row.Id, quarterPeriods[q - 1].Id) is { } branchQuarter)
                {
                    var totals = Enumerable.Range(0, 3).Select(i => parts.Sum(p => p.Values[i])).ToList();
                    plans.Add(new PublishMonthPlan(branchQuarter.Id, q, totals, false));
                }
            }
        }

        return (plans, blockers);
    }

    /// <summary>The 12 MONTH periods of the year, creating the missing ones (OPEN, under their quarter).</summary>
    private async Task<List<EvaluationPeriod>> EnsureMonthPeriodsAsync(EvaluationPeriod yearPeriod, DateTimeOffset now, CancellationToken ct)
    {
        var year = yearPeriod.StartDate.Year;
        var quarters = await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, ct);
        var months = (await uow.EvaluationPeriods.GetInRangeAsync(PeriodType.Month, yearPeriod.StartDate, yearPeriod.EndDate, ct)).ToList();
        for (var m = 1; m <= 12; m++)
        {
            if (months.Any(p => p.StartDate.Month == m))
            {
                continue;
            }

            var start = new DateOnly(year, m, 1);
            var quarter = quarters.FirstOrDefault(q => q.StartDate <= start && q.EndDate >= start)
                ?? throw new ConflictException($"Năm {year} chưa có kỳ quý chứa tháng {m}.", ErrorCodes.TargetPeriodNotOpen);
            var period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"{year}-{m:00}",
                Name = $"Tháng {m}/{year}",
                PeriodType = PeriodType.Month,
                ParentPeriodId = quarter.Id,
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = PeriodStatus.Open,
                UpdatedAt = now,
            };
            await uow.EvaluationPeriods.AddAsync(period, ct);
            months.Add(period);
        }

        await uow.SaveChangesAsync(ct);
        return months.OrderBy(p => p.StartDate).ToList();
    }

    /// <summary>
    /// Writes the ACTIVE month rows of every published quarter row: the planned SUM months (keeping the BM's DRAFT
    /// rows when planned so) and the quarter value in each month of an average / ratio KPI. Returns the month rows.
    /// </summary>
    private async Task<List<TargetAssignment>> PublishMonthsAsync(
        IReadOnlyCollection<TargetAssignment> quarterRows, Dictionary<Guid, KpiDefinition> kpiOf, List<PublishMonthPlan> plans,
        List<EvaluationPeriod> monthPeriods, DateTimeOffset now, CancellationToken ct)
    {
        var quarterIds = quarterRows.Select(r => r.Id).ToList();
        var existing = await uow.TargetAssignments.Query(false)
            .Where(t => t.ParentAssignmentId != null && quarterIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period)
            .ToListAsync(ct);
        var existingByQuarter = existing.ToLookup(m => m.ParentAssignmentId);
        var monthsByQuarterPeriod = monthPeriods
            .OrderBy(m => m.StartDate)
            .ToLookup(m => m.ParentPeriodId);
        var planOf = plans.ToDictionary(p => p.QuarterRowId);
        var written = new List<TargetAssignment>();
        var toAdd = new List<TargetAssignment>();
        foreach (var quarter in quarterRows)
        {
            var months = monthsByQuarterPeriod[quarter.EvaluationPeriodId].ToList();
            var drafts = existingByQuarter[quarter.Id].ToList();
            var plan = planOf.GetValueOrDefault(quarter.Id);
            if (plan is { Draft: true })
            {
                foreach (var month in drafts)
                {
                    month.Status = TargetAssignmentStatus.Active;
                    month.ApprovedAt = now;
                }

                written.AddRange(drafts);
                continue;
            }

            if (drafts.Count > 0)
            {
                uow.TargetAssignments.RemoveRange(drafts);
            }

            var values = plan?.Values
                ?? (kpiOf[quarter.KpiDefinitionId].AggregationType.IsSplit() ? null : [quarter.TargetValue, quarter.TargetValue, quarter.TargetValue]);
            if (values is null)
            {
                continue;
            }

            for (var i = 0; i < months.Count; i++)
            {
                var row = new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    ParentAssignmentId = quarter.Id,
                    DepartmentId = quarter.DepartmentId,
                    BusinessObjectiveId = quarter.BusinessObjectiveId,
                    KpiDefinitionId = quarter.KpiDefinitionId,
                    EvaluationPeriodId = months[i].Id,
                    SplitDimension = TargetSplitDimension.Period,
                    TargetValue = values[i],
                    ValueSource = TargetValueSources.Suggested,
                    Status = TargetAssignmentStatus.Active,
                    Version = 1,
                    CreatedAt = now,
                    AssignedAt = now,
                    ApprovedAt = now,
                    EffectiveFrom = months[i].StartDate,
                };
                toAdd.Add(row);
                written.Add(row);
            }
        }

        if (toAdd.Count > 0)
        {
            await uow.TargetAssignments.AddRangeAsync(toAdd, ct);
        }

        await uow.SaveChangesAsync(ct);
        return written;
    }

    /// <summary>The lines of a version: every given branch and department target (the branch is stored as null).</summary>
    private static List<TargetPlanVersionLine> VersionLines(IEnumerable<TargetAssignment> rows, Guid branchId) =>
        rows.Where(r => r.DepartmentId is not null)
            .Select(r => new TargetPlanVersionLine
            {
                KpiDefinitionId = r.KpiDefinitionId,
                DepartmentId = r.DepartmentId == branchId ? null : r.DepartmentId,
                EvaluationPeriodId = r.EvaluationPeriodId,
                TargetValue = r.TargetValue,
            })
            .ToList();
}
