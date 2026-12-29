using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Secondary (DM stretch) targets of the employee plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan:
/// primary and secondary targets"): rows of kind SECONDARY under the department-year, never counted toward the BM's
/// number. A secondary target does not need a primary one. Primary employee totals of a SUM KPI must equal the department
/// number at publish; giving more is a secondary target.
/// </summary>
public sealed partial class EmployeePlanService
{
    /// <summary>The secondary year rows under the department-years and their quarter rows.</summary>
    private sealed record SecondaryRows(List<TargetAssignment> Years, List<TargetAssignment> Quarters)
    {
        public TargetAssignment? YearOf(Guid deptYearId, Guid employeeId) =>
            Years.FirstOrDefault(r => r.ParentAssignmentId == deptYearId && r.EmployeeId == employeeId);

        public List<TargetAssignment> QuartersOf(Guid yearRowId) =>
            Quarters.Where(r => r.ParentAssignmentId == yearRowId).ToList();
    }

    private async Task<SecondaryRows> LoadSecondaryAsync(IReadOnlyCollection<Guid> deptYearIds, bool tracked, CancellationToken ct)
    {
        var query = uow.TargetAssignments.Query(false).IgnoreQueryFilters().Where(t => t.TargetKind == TargetKinds.Secondary);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var years = await query
            .Where(t => t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value) && t.EmployeeId != null)
            .ToListAsync(ct);
        var yearIds = years.Select(r => r.Id).ToList();
        var quarters = await query
            .Where(t => t.ParentAssignmentId != null && yearIds.Contains(t.ParentAssignmentId.Value))
            .ToListAsync(ct);
        return new SecondaryRows(years, quarters);
    }

    private static EmployeePlanSecondaryDto? SecondaryOf(SecondaryRows rows, Guid deptYearId, Guid employeeId, List<EvaluationPeriod> quarterPeriods)
    {
        var year = rows.YearOf(deptYearId, employeeId);
        if (year is null)
        {
            return null;
        }

        var quarters = rows.QuartersOf(year.Id);
        return new EmployeePlanSecondaryDto(
            year.TargetValue,
            quarterPeriods.Select(q => quarters.FirstOrDefault(r => r.EvaluationPeriodId == q.Id)?.TargetValue).ToList());
    }

    public async Task<EmployeePlanDto> SaveSecondaryAsync(SaveEmployeePlanSecondaryRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await LoadDepartmentAsync(request.DepartmentId, userId, cancellationToken);
        var yearPeriod = await LoadOpenYearAsync(request.Year, cancellationToken);
        var data = await LoadPlanDataAsync(request.DepartmentId, yearPeriod, false, cancellationToken);
        if (data.QuarterPeriods.Count != 4)
        {
            throw new ConflictException($"Năm {request.Year} chưa có đủ 4 kỳ quý.", ErrorCodes.TargetPeriodNotOpen);
        }

        if (request.Rows.GroupBy(r => (r.KpiId, r.EmployeeId)).Any(g => g.Count() > 1))
        {
            throw new ValidationException("Mỗi nhân viên chỉ có một dòng chỉ tiêu phụ cho mỗi KPI.");
        }

        foreach (var row in request.Rows)
        {
            var deptYear = EditableDeptYear(data, row.KpiId, request.Year);
            var aggregation = deptYear.KpiDefinition.AggregationType;
            if (!aggregation.IsSplit())
            {
                throw new ValidationException($"KPI {deptYear.KpiDefinition.Code} là KPI tỷ lệ: không có chỉ tiêu phụ.");
            }

            EnsureEligible(data, deptYear, row.EmployeeId);
            if (row.Year is < 0 || row.Quarters is { } q && (q.Count != 4 || q.Any(v => v < 0) || aggregation.Total(q) != row.Year))
            {
                throw new ValidationException("Chỉ tiêu phụ phải >= 0, và nếu có 4 quý thì tổng 4 quý (quý 4 với số dư) phải bằng số năm.");
            }

            var locked = data.QuarterPeriods.Where((p, i) => p.Status != PeriodStatus.Open && row.Quarters?[i] is > 0).ToList();
            if (locked.Count > 0)
            {
                throw new ConflictException($"Kỳ {locked[0].Code} đã khóa.", ErrorCodes.PeriodLocked);
            }

            if (row.Year is > 0 && data.QuarterPeriods.All(p => p.Status != PeriodStatus.Open))
            {
                throw new ConflictException($"Năm {request.Year} không còn quý nào mở.", ErrorCodes.PeriodLocked);
            }
        }

        var deptYearIds = data.DeptYears.Select(d => d.Id).ToList();
        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTimeOffset.UtcNow;
            var secondary = await LoadSecondaryAsync(deptYearIds, true, ct);
            foreach (var row in request.Rows)
            {
                var deptYear = data.DeptYearOf(row.KpiId)!;
                var year = secondary.YearOf(deptYear.Id, row.EmployeeId);
                if (year is not null)
                {
                    // quarters are written again from the new year (or removed with it)
                    uow.TargetAssignments.RemoveRange(secondary.QuartersOf(year.Id));
                    await uow.SaveChangesAsync(ct);
                }

                if (row.Year is not { } value || value == 0)
                {
                    if (year is not null)
                    {
                        uow.TargetAssignments.Remove(year);
                    }

                    continue;
                }

                if (year is null)
                {
                    year = NewRow(deptYear.Id, row.EmployeeId, deptYear.KpiDefinitionId, yearPeriod, TargetSplitDimension.Org, now);
                    year.TargetKind = TargetKinds.Secondary;
                    await uow.TargetAssignments.AddAsync(year, ct);
                }

                year.TargetValue = value;
                year.ValueSource = TargetValueSources.User;
                year.UpdatedAt = now;
                var quarters = row.Quarters ?? SplitLikePrimary(data, deptYear, row.EmployeeId, value);
                for (var i = 0; i < data.QuarterPeriods.Count; i++)
                {
                    var quarter = NewRow(year.Id, row.EmployeeId, deptYear.KpiDefinitionId, data.QuarterPeriods[i], TargetSplitDimension.Period, now);
                    quarter.TargetKind = TargetKinds.Secondary;
                    quarter.TargetValue = quarters[i];
                    await uow.TargetAssignments.AddAsync(quarter, ct);
                }
            }

            await uow.SaveChangesAsync(ct);
        }, cancellationToken);

        return await GetAsync(request.DepartmentId, request.Year, userId, cancellationToken);
    }

    /// <summary>
    /// A secondary year split over the open quarters like the employee's primary quarters (evenly when there are none),
    /// in whole money / count steps of the KPI unit (largest remainder); closed quarters get 0. A balance ends on the year and
    /// has the same share of the primary number in every quarter before.
    /// </summary>
    private static IReadOnlyList<decimal> SplitLikePrimary(PlanData data, TargetAssignment deptYear, Guid employeeId, decimal value)
    {
        var open = data.QuarterPeriods.Select(q => q.Status == PeriodStatus.Open).ToList();
        var primary = data.EmployeeYearsOf(deptYear.Id).FirstOrDefault(r => r.EmployeeId == employeeId);
        var weights = data.QuarterPeriods
            .Select((q, i) => !open[i] || primary is null ? 0m : Math.Max(data.QuarterOf(primary.Id, q.Id)?.TargetValue ?? 0m, 0m))
            .ToList();
        if (weights.Sum() <= 0)
        {
            weights = open.Select(o => o ? 1m : 0m).ToList();
        }

        var unitStep = SuggestionMath.StepFor(deptYear.KpiDefinition.Unit);
        if (deptYear.KpiDefinition.AggregationType == KpiAggregationType.Balance)
        {
            var last = weights[^1];
            return weights.Select((w, i) => i == weights.Count - 1 ? value
                : last <= 0 ? w > 0 ? value : 0m
                : SuggestionMath.RoundToStep(value * w / last, value >= unitStep ? unitStep : 1m, SuggestionRoundingMode.Nearest)).ToList();
        }

        var openCount = open.Count(o => o);
        var step = value >= unitStep * openCount ? unitStep : value == Math.Floor(value) ? 1m : 0m;
        return SuggestionMath.DistributeByShare(value, weights, step, SuggestionRoundingMode.Nearest, SuggestionRemainderMethod.LargestRemainder);
    }
}
