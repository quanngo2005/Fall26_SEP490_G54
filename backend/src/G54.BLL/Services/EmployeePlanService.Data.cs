using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Loading of the department's tier-2 and tier-3 rows and of the previous year (targets and actuals).</summary>
public sealed partial class EmployeePlanService
{
    private async Task<PlanData> LoadPlanDataAsync(Guid departmentId, EvaluationPeriod yearPeriod, bool tracked, CancellationToken ct)
    {
        var query = uow.TargetAssignments.Query(false);
        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        var deptYears = await query
            .Include(t => t.KpiDefinition).ThenInclude(k => k.KpiGroup)
            .Where(t => t.DepartmentId == departmentId
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.SplitDimension == TargetSplitDimension.Org
                && t.EmployeeId == null
                && t.ParentAssignmentId != null
                && t.ValueSource != TargetValueSources.Empty
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        deptYears = deptYears.OrderBy(r => r.KpiDefinition.KpiGroup.Code).ThenBy(r => r.KpiDefinition.Code).ToList();
        var quarterPeriods = (await uow.EvaluationPeriods.GetInRangeAsync(
            PeriodType.Quarter, yearPeriod.StartDate, yearPeriod.EndDate, ct)).OrderBy(p => p.StartDate).ToList();

        var deptYearIds = deptYears.Select(r => r.Id).ToList();
        var children = await query
            .Where(t => t.ParentAssignmentId != null && deptYearIds.Contains(t.ParentAssignmentId.Value)
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);
        var employeeYearIds = children
            .Where(r => r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId != null)
            .Select(r => r.Id).ToList();
        var employeeQuarters = await query
            .Where(t => t.ParentAssignmentId != null && employeeYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);

        var eligible = new Dictionary<Guid, List<Employee>>();
        foreach (var kpiId in deptYears.Select(r => r.KpiDefinitionId).Distinct())
        {
            eligible[kpiId] = (await TargetEmployeeEligibility.LoadAsync(uow, departmentId, kpiId, yearPeriod.StartDate, ct)).Eligible;
        }

        // someone who left (or is about to) keeps the numbers of the months they worked: they still count
        var known = eligible.Values.SelectMany(e => e).Select(e => e.Id).ToHashSet();
        var leftIds = children
            .Where(r => r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId is { } id && !known.Contains(id) && r.Status == TargetAssignmentStatus.Active)
            .Select(r => r.EmployeeId!.Value).Distinct().ToList();
        var left = leftIds.Count == 0
            ? []
            : await uow.Employees.Query(false).AsNoTracking().Include(e => e.JobPosition).Where(e => leftIds.Contains(e.Id)).ToListAsync(ct);
        return new PlanData(deptYears, quarterPeriods, eligible, left, children.Concat(employeeQuarters));
    }

    /// <summary>The plan's rows: department-years by KPI, and the rows under them indexed by parent.</summary>
    private sealed class PlanData
    {
        private readonly List<TargetAssignment> rows;

        public PlanData(
            List<TargetAssignment> deptYears, List<EvaluationPeriod> quarterPeriods,
            Dictionary<Guid, List<Employee>> eligible, List<Employee> left, IEnumerable<TargetAssignment> rows)
        {
            DeptYears = deptYears;
            QuarterPeriods = quarterPeriods;
            Eligible = eligible;
            this.rows = rows.ToList();
            Employees = eligible.Values.SelectMany(e => e).Concat(left).DistinctBy(e => e.Id).OrderBy(e => e.EmployeeCode).ToList();
            AllEmployeeIds = Employees.Select(e => e.Id).ToList();
        }

        public List<TargetAssignment> DeptYears { get; }

        public List<EvaluationPeriod> QuarterPeriods { get; }

        public Dictionary<Guid, List<Employee>> Eligible { get; }

        /// <summary>The employees responsible for the KPI, and those who are not any more (left, other work) while they hold a sent number of it.</summary>
        public List<Employee> Holders(TargetAssignment deptYear)
        {
            var years = EmployeeYearsOf(deptYear.Id).Where(r => r.Status == TargetAssignmentStatus.Active).Select(r => r.EmployeeId).ToHashSet();
            return Eligible[deptYear.KpiDefinitionId].Concat(Employees.Where(e => years.Contains(e.Id))).DistinctBy(e => e.Id).OrderBy(e => e.EmployeeCode).ToList();
        }

        public List<Employee> Employees { get; }

        public List<Guid> AllEmployeeIds { get; }

        public List<TargetAssignment> EmployeeYears =>
            rows.Where(r => r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId != null).ToList();

        public List<TargetAssignment> EmployeeQuarters =>
            rows.Where(r => r.SplitDimension == TargetSplitDimension.Period && r.EmployeeId != null).ToList();

        public TargetAssignment? DeptYearOf(Guid kpiId) => DeptYears.FirstOrDefault(r => r.KpiDefinitionId == kpiId);

        public List<TargetAssignment> EmployeeYearsOf(Guid deptYearId) =>
            rows.Where(r => r.ParentAssignmentId == deptYearId && r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId != null).ToList();

        public TargetAssignment? QuarterOf(Guid parentId, Guid periodId) =>
            rows.FirstOrDefault(r => r.ParentAssignmentId == parentId && r.EvaluationPeriodId == periodId && r.SplitDimension == TargetSplitDimension.Period);

        public List<TargetAssignment> QuartersOf(Guid parentId) =>
            rows.Where(r => r.ParentAssignmentId == parentId && r.SplitDimension == TargetSplitDimension.Period).ToList();

        public void Remember(TargetAssignment row) => rows.Add(row);

        public void Forget(TargetAssignment row) => rows.Remove(row);
    }

    // ---------------------------------------------------------------- previous year

    private async Task<PlanHistory> LoadHistoryAsync(Guid departmentId, IReadOnlyList<int> years, PlanData data, CancellationToken ct)
    {
        var history = new PlanHistory();
        if (data.DeptYears.Count == 0)
        {
            return history;
        }

        var kpiIds = data.DeptYears.Select(r => r.KpiDefinitionId).Distinct().ToList();
        var employeeIds = data.AllEmployeeIds;
        foreach (var year in years)
        {
            var period = await uow.EvaluationPeriods.GetYearAsync(year, ct);
            if (period is null)
            {
                continue;
            }

            var yearRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.EvaluationPeriodId == period.Id
                    && t.SplitDimension == TargetSplitDimension.Org
                    && t.ParentAssignmentId != null
                    && t.Status != TargetAssignmentStatus.Superseded
                    && kpiIds.Contains(t.KpiDefinitionId)
                    && ((t.EmployeeId == null && t.DepartmentId == departmentId)
                        || (t.EmployeeId != null && employeeIds.Contains(t.EmployeeId.Value))))
                .Select(t => new { t.Id, t.KpiDefinitionId, t.EmployeeId, t.TargetValue })
                .ToListAsync(ct);
            foreach (var row in yearRows)
            {
                history.SetTarget(row.KpiDefinitionId, row.EmployeeId, year, row.TargetValue);
            }

            var ownerOf = yearRows.ToDictionary(r => r.Id, r => r.EmployeeId);
            var parentIds = ownerOf.Keys.ToList();
            var quarterRows = await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Period
                    && t.Status != TargetAssignmentStatus.Superseded)
                .Select(t => new { t.KpiDefinitionId, ParentId = t.ParentAssignmentId!.Value, t.EvaluationPeriod.StartDate.Month, t.TargetValue })
                .ToListAsync(ct);
            foreach (var row in quarterRows)
            {
                history.SetQuarterTarget(row.KpiDefinitionId, ownerOf[row.ParentId], year, (row.Month - 1) / 3, row.TargetValue);
            }
        }

        // actuals: the department counts everything owned by its subtree (its teams and their employees)
        var subtree = (await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), ct)).Subtree(departmentId);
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
                a.TargetAssignment.EmployeeId,
                Owner = a.TargetAssignment.DepartmentId ?? a.TargetAssignment.Employee!.DepartmentId,
                a.ProgressDate.Year,
                a.ProgressDate.Month,
                a.Value,
                a.Denominator,
            })
            .Where(x => subtree.Contains(x.Owner) || (x.EmployeeId != null && employeeIds.Contains(x.EmployeeId.Value)))
            .GroupBy(x => new { x.KpiDefinitionId, x.EmployeeId, x.Owner, x.Year, Quarter = (x.Month - 1) / 3 })
            .Select(g => new { g.Key.KpiDefinitionId, g.Key.EmployeeId, g.Key.Owner, g.Key.Year, g.Key.Quarter, Total = g.Sum(x => x.Value), Count = g.Count(), Denominator = g.Sum(x => x.Denominator ?? 0m) })
            .ToListAsync(ct);
        foreach (var a in actuals)
        {
            if (subtree.Contains(a.Owner))
            {
                history.AddActual(a.KpiDefinitionId, null, a.Year, a.Quarter, new ActualSum(a.Total, a.Count, a.Denominator));
            }

            if (a.EmployeeId is { } employeeId && employeeIds.Contains(employeeId))
            {
                history.AddActual(a.KpiDefinitionId, employeeId, a.Year, a.Quarter, new ActualSum(a.Total, a.Count, a.Denominator));
            }
        }

        return history;
    }

    /// <summary>Past targets (year and quarters) and quarterly actuals per (KPI, employee or the department when null, year).</summary>
    private sealed class PlanHistory
    {
        private readonly Dictionary<(Guid Kpi, Guid? Employee, int Year), decimal> targets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Employee, int Year, int Quarter), decimal> quarterTargets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Employee, int Year, int Quarter), ActualSum> actuals = [];

        public void SetTarget(Guid kpi, Guid? employee, int year, decimal value) => targets[(kpi, employee, year)] = value;

        public void SetQuarterTarget(Guid kpi, Guid? employee, int year, int quarter, decimal value) =>
            quarterTargets[(kpi, employee, year, quarter)] = value;

        public void AddActual(Guid kpi, Guid? employee, int year, int quarter, ActualSum sum)
        {
            var key = (kpi, employee, year, quarter);
            actuals[key] = actuals.GetValueOrDefault(key) + sum;
        }

        /// <summary>SUM KPIs add the values up; a RATIO KPI divides them by their denominators; other KPIs take their average (per quarter, then over the quarters).</summary>
        public List<YearPlanHistoryDto> For(KpiDefinition kpi, Guid? employee, IReadOnlyList<int> years)
        {
            var additive = IsAdditive(kpi);
            return years.Select(year =>
            {
                var quarters = Enumerable.Range(0, 4).Select(q =>
                    actuals.GetValueOrDefault((kpi.Id, employee, year, q)).ValueFor(kpi)).ToList();
                var present = quarters.Where(v => v is not null).Select(v => v!.Value).ToList();
                decimal? actual = present.Count == 0 ? null : additive ? present.Sum() : Math.Round(present.Average(), 4);
                decimal? target = targets.TryGetValue((kpi.Id, employee, year), out var t) ? t : null;
                var targetQuarters = Enumerable.Range(0, 4)
                    .Select(q => quarterTargets.TryGetValue((kpi.Id, employee, year, q), out var v) ? (decimal?)v : null)
                    .ToList();
                return new YearPlanHistoryDto(year, target, actual, quarters, targetQuarters);
            }).ToList();
        }
    }
}
