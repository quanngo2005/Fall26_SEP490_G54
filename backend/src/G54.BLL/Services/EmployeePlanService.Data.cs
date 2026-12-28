using G54.BLL.Common;
using G54.BLL.Common.Extensions;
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
        // a department may give its targets through teams: their employees belong to the department's plan too
        var teams = new List<TargetAssignment>();
        for (var above = children.Where(IsTeam).ToList(); above.Count > 0;)
        {
            teams.AddRange(above);
            var ids = above.Select(r => r.Id).ToList();
            var below = await query
                .Where(t => t.ParentAssignmentId != null && ids.Contains(t.ParentAssignmentId.Value)
                    && t.SplitDimension == TargetSplitDimension.Org && t.Status != TargetAssignmentStatus.Superseded)
                .ToListAsync(ct);
            children.AddRange(below);
            above = below.Where(IsTeam).ToList();
        }

        var employeeYearIds = children
            .Where(r => r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId != null)
            .Select(r => r.Id).ToList();
        var employeeQuarters = await query
            .Where(t => t.ParentAssignmentId != null && employeeYearIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period
                && t.Status != TargetAssignmentStatus.Superseded)
            .ToListAsync(ct);

        // a number that is not split over time may hang from the department's row of the same quarter (PlanTree.LevelRowsAsync)
        var quarterIds = quarterPeriods.Select(p => p.Id).ToList();
        var units = teams.Select(r => r.DepartmentId!.Value).Append(departmentId).Distinct().ToList();
        var kpiIds = deptYears.Where(r => r.Status == TargetAssignmentStatus.Active).Select(r => r.KpiDefinitionId).Distinct().ToList();
        var levels = kpiIds.Count == 0
            ? []
            : await query
                .Where(t => t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active
                    && kpiIds.Contains(t.KpiDefinitionId) && quarterIds.Contains(t.EvaluationPeriodId)
                    && (t.EmployeeId == null
                        ? t.DepartmentId == departmentId
                        : t.ParentAssignment!.DepartmentId != null && units.Contains(t.ParentAssignment.DepartmentId.Value)))
                .ToListAsync(ct);

        var eligible = new Dictionary<Guid, List<Employee>>();
        foreach (var kpiId in deptYears.Select(r => r.KpiDefinitionId).Distinct())
        {
            eligible[kpiId] = (await TargetEmployeeEligibility.LoadAsync(uow, departmentId, kpiId, yearPeriod, clock.GetBusinessToday(), ct)).Eligible;
        }

        // someone who left (or is about to) keeps the numbers of the months they worked: they still count
        var known = eligible.Values.SelectMany(e => e).Select(e => e.Id).ToHashSet();
        var leftIds = children
            .Where(r => r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId is { } id && !known.Contains(id) && r.Status == TargetAssignmentStatus.Active)
            .Select(r => r.EmployeeId!.Value).Distinct().ToList();
        var left = leftIds.Count == 0
            ? []
            : await uow.Employees.Query(false).AsNoTracking().Include(e => e.JobPosition).Where(e => leftIds.Contains(e.Id)).ToListAsync(ct);
        return new PlanData(deptYears, quarterPeriods, eligible, left, children.Concat(employeeQuarters), levels, teams);
    }

    private static bool IsTeam(TargetAssignment row) => row.SplitDimension == TargetSplitDimension.Org && row.EmployeeId == null;

    /// <summary>The plan's rows: department-years by KPI, and the rows under them indexed by parent.</summary>
    private sealed class PlanData
    {
        private readonly List<TargetAssignment> rows;
        private readonly List<TargetAssignment> levels;
        private readonly Dictionary<Guid, Guid> deptYearOfTeam = [];

        public PlanData(
            List<TargetAssignment> deptYears, List<EvaluationPeriod> quarterPeriods,
            Dictionary<Guid, List<Employee>> eligible, List<Employee> left, IEnumerable<TargetAssignment> rows,
            List<TargetAssignment> levels, List<TargetAssignment> teams)
        {
            DeptYears = deptYears;
            QuarterPeriods = quarterPeriods;
            Eligible = eligible;
            this.rows = rows.ToList();
            this.levels = levels;
            // a team comes after the one above it
            teams.ForEach(t => deptYearOfTeam[t.Id] = DeptYearIdOf(t));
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
            rows.Where(r => r.SplitDimension == TargetSplitDimension.Org && r.EmployeeId != null && DeptYearIdOf(r) == deptYearId).ToList();

        private Guid DeptYearIdOf(TargetAssignment row) => deptYearOfTeam.GetValueOrDefault(row.ParentAssignmentId!.Value, row.ParentAssignmentId.Value);

        public TargetAssignment? QuarterOf(Guid parentId, Guid periodId) =>
            rows.FirstOrDefault(r => r.ParentAssignmentId == parentId && r.EvaluationPeriodId == periodId && r.SplitDimension == TargetSplitDimension.Period)
            ?? (levels.Count > 0 && (DeptYears.Find(r => r.Id == parentId) ?? EmployeeYears.FirstOrDefault(r => r.Id == parentId)) is { } year
                ? levels.FirstOrDefault(r => r.EvaluationPeriodId == periodId && r.KpiDefinitionId == year.KpiDefinitionId && r.EmployeeId == year.EmployeeId)
                : null);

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
                history.AddTarget(row.KpiDefinitionId, row.EmployeeId, year, row.TargetValue);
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
                history.AddQuarterTarget(row.KpiDefinitionId, ownerOf[row.ParentId], year, (row.Month - 1) / 3, row.TargetValue);
            }
        }

        // actuals: the department counts everything owned by its subtree (its teams and their employees); the result of
        // someone who changed departments stays where they worked that day
        var stays = uow.Repository<EmployeeDepartmentHistory>().Query(false);
        var subtree = (await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), ct)).Subtree(departmentId);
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
                a.TargetAssignment.EmployeeId,
                Owner = a.TargetAssignment.DepartmentId ?? stays
                    .Where(h => h.EmployeeId == a.TargetAssignment.EmployeeId && h.EffectiveFrom <= a.ProgressDate
                        && (h.EffectiveTo == null || a.ProgressDate < h.EffectiveTo))
                    .Select(h => (Guid?)h.DepartmentId).FirstOrDefault() ?? a.TargetAssignment.Employee!.DepartmentId,
                a.ProgressDate.Year,
                a.ProgressDate.Month,
                a.Value,
                a.Denominator,
            })
            .Where(x => subtree.Contains(x.Owner) || (x.EmployeeId != null && employeeIds.Contains(x.EmployeeId.Value)))
            .GroupBy(x => new { x.KpiDefinitionId, x.EmployeeId, x.Owner, x.Year, Quarter = (x.Month - 1) / 3 })
            .Select(g => new { g.Key.KpiDefinitionId, g.Key.EmployeeId, g.Key.Owner, g.Key.Year, g.Key.Quarter, Total = g.Sum(x => x.Value), Count = g.Count(), AvgDen = g.Sum(x => x.Denominator ?? 1m), RatioDen = g.Sum(x => x.Denominator ?? 0m) })
            .ToListAsync(ct);
        foreach (var a in actuals)
        {
            if (subtree.Contains(a.Owner))
            {
                history.AddActual(a.KpiDefinitionId, null, a.Year, a.Quarter, new(a.Total, a.Count, a.AvgDen, a.RatioDen));
            }

            if (a.EmployeeId is { } employeeId && employeeIds.Contains(employeeId))
            {
                history.AddActual(a.KpiDefinitionId, employeeId, a.Year, a.Quarter, new(a.Total, a.Count, a.AvgDen, a.RatioDen));
            }
        }

        await AddBalancesAsync(history, data, employeeIds, subtree, years, ct);

        var ratedKpis = data.DeptYears.Select(r => r.KpiDefinition).DistinctBy(k => k.Id).Where(ServiceRatingKpi.ReadsRatings).ToList();
        if (ratedKpis.Count > 0)
        {
            var scoped = ratings.Where(r => r.RatingDate >= from && r.RatingDate <= to);
            var unitDays = await ServiceRatingKpi.ReadDaysAsync(scoped.Where(r => subtree.Contains(r.Employee.DepartmentId)), ct);
            var employeeDays = await ServiceRatingKpi.ReadDaysAsync(scoped.Where(r => employeeIds.Contains(r.EmployeeId)), ct);
            foreach (var (day, owner) in unitDays.Select(d => (d, (Guid?)null)).Concat(employeeDays.Select(d => (d, (Guid?)d.EmployeeId))))
            {
                foreach (var kpi in ratedKpis)
                {
                    history.AddActual(kpi.Id, owner, day.Date.Year, (day.Date.Month - 1) / 3, PlanActual.Of(day, kpi));
                }
            }
        }

        // EX06B: eBank / Auto Saving rebuild their CIF set for every quarter and year of the department and each employee.
        var distinctIds = (await uow.Repository<KpiDefinition>().Query(false).Where(k => kpiIds.Contains(k.Id))
                .Select(k => new { k.Id, k.Code }).ToListAsync(ct))
            .Where(k => KpiDistinctCustomerReader.Applies(k.Code)).Select(k => k.Id).ToList();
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
                .Where(x => subtree.Contains(x.Owner) || (x.EmployeeId != null && employeeIds.Contains(x.EmployeeId.Value)))
                .ToListAsync(ct);
            var cifs = await KpiDistinctCustomerReader.LoadAsync(uow.Repository<WorkResultItem>().Query(false),
                rows.Select(r => new DistinctProgressRow(r.Id, r.EmployeeId ?? Guid.Empty, r.Value)).ToList(), ct);
            var periods = await uow.Repository<EvaluationPeriod>().Query(false).AsNoTracking()
                .Where(p => p.StartDate >= from && p.EndDate <= to).ToListAsync(ct);
            var memberships = rows.SelectMany(r =>
            {
                var row = new DistinctProgressRow(r.Id, r.EmployeeId ?? Guid.Empty, r.Value);
                var owners = new List<Guid?>();
                if (subtree.Contains(r.Owner))
                {
                    owners.Add(null);
                }

                if (r.EmployeeId is { } employee && employeeIds.Contains(employee))
                {
                    owners.Add(employee);
                }

                var quarter = (r.ProgressDate.Month - 1) / 3;
                return owners.SelectMany(o => new[]
                {
                    (row, (r.KpiDefinitionId, o, r.ProgressDate.Year, quarter)),
                    (row, (r.KpiDefinitionId, o, r.ProgressDate.Year, -1)),
                });
            });
            history.SetDistinct(KpiDistinctCustomerReader.CountGroups(memberships, cifs, key =>
            {
                var start = key.Item4 < 0 ? new DateOnly(key.Item3, 1, 1) : new DateOnly(key.Item3, key.Item4 * 3 + 1, 1);
                var end = key.Item4 < 0 ? new DateOnly(key.Item3, 12, 31) : start.AddMonths(3).AddDays(-1);
                return KpiDistinctCustomerReader.IsClosed(periods, start, end);
            }));
        }

        return history;
    }

    /// <summary>The confirmed balance on the last day of each quarter: a balance has no other result.</summary>
    private async Task AddBalancesAsync(
        PlanHistory history, PlanData data, IReadOnlyCollection<Guid> employeeIds, IReadOnlyCollection<Guid> subtree, IReadOnlyList<int> years, CancellationToken ct)
    {
        var kpiIds = data.DeptYears.Where(d => d.KpiDefinition.AggregationType == KpiAggregationType.Balance).Select(d => d.KpiDefinitionId).Distinct().ToList();
        if (kpiIds.Count == 0)
        {
            return;
        }

        var dates = years.SelectMany(y => Enumerable.Range(1, 4).Select(q => new DateOnly(y, q * 3, 1).AddMonths(1).AddDays(-1))).ToList();
        foreach (var row in await KpiBalanceSnapshotReader.WithUnitsAsync(uow, kpiIds, dates, ct))
        {
            var (year, quarter, actual) = (row.Date.Year, (row.Date.Month - 1) / 3, new PlanActual(row.Value, 1, 0m, 0m));
            if (subtree.Contains(row.Unit))
            {
                history.AddActual(row.KpiId, null, year, quarter, actual);
            }

            if (employeeIds.Contains(row.EmployeeId))
            {
                history.AddActual(row.KpiId, row.EmployeeId, year, quarter, actual);
            }
        }
    }

    /// <summary>Past targets (year and quarters) and quarterly actuals per (KPI, employee or the department when null, year).</summary>
    private sealed class PlanHistory
    {
        private readonly Dictionary<(Guid Kpi, Guid? Employee, int Year), decimal> targets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Employee, int Year, int Quarter), decimal> quarterTargets = [];
        private readonly Dictionary<(Guid Kpi, Guid? Employee, int Year, int Quarter), PlanActual> actuals = [];

        private Dictionary<(Guid Kpi, Guid? Employee, int Year, int Quarter), decimal?> distinct = [];

        /// <summary>Who changed departments has a target under each: they add up.</summary>
        public void AddTarget(Guid kpi, Guid? employee, int year, decimal value) =>
            targets[(kpi, employee, year)] = targets.GetValueOrDefault((kpi, employee, year)) + value;

        /// <summary>EX06B distinct-customer actuals; quarter -1 is the whole year.</summary>
        public void SetDistinct(Dictionary<(Guid Kpi, Guid? Employee, int Year, int Quarter), decimal?> values) => distinct = values;

        public void AddQuarterTarget(Guid kpi, Guid? employee, int year, int quarter, decimal value) =>
            quarterTargets[(kpi, employee, year, quarter)] = quarterTargets.GetValueOrDefault((kpi, employee, year, quarter)) + value;

        public void AddActual(Guid kpi, Guid? employee, int year, int quarter, PlanActual actual)
        {
            var key = (kpi, employee, year, quarter);
            actuals[key] = actuals.TryGetValue(key, out var current) ? current + actual : actual;
        }

        /// <summary>SUM KPIs add the values up; AVG and RATIO divide by their observations (per quarter and over the year);
        /// a balance is the last one read, other KPIs take the average of their readings (per quarter, then over the quarters).</summary>
        public List<YearPlanHistoryDto> For(KpiDefinition kpi, Guid? employee, IReadOnlyList<int> years)
        {
            var additive = IsAdditive(kpi);
            return years.Select(year =>
            {
                var byQuarter = Enumerable.Range(0, 4).Select(q => actuals.GetValueOrDefault((kpi.Id, employee, year, q))).ToList();
                var quarters = byQuarter.Select(a => a?.Actual(kpi)).ToList();
                var present = quarters.Where(v => v is not null).Select(v => v!.Value).ToList();
                decimal? actual = present.Count == 0 ? null
                    : additive ? present.Sum()
                    : kpi.AggregationType == KpiAggregationType.Balance ? present[^1]
                    : PlanActual.ByObservations(kpi) ? byQuarter.OfType<PlanActual>().Aggregate((x, y) => x + y).Actual(kpi)
                    : Math.Round(present.Average(), 4);
                if (KpiDistinctCustomerReader.Applies(kpi))
                {
                    quarters = Enumerable.Range(0, 4).Select(q => distinct.GetValueOrDefault((kpi.Id, employee, year, q))).ToList();
                    actual = distinct.GetValueOrDefault((kpi.Id, employee, year, -1));
                }

                decimal? target = targets.TryGetValue((kpi.Id, employee, year), out var t) ? t : null;
                var targetQuarters = Enumerable.Range(0, 4)
                    .Select(q => quarterTargets.TryGetValue((kpi.Id, employee, year, q), out var v) ? (decimal?)v : null)
                    .ToList();
                return new YearPlanHistoryDto(year, target, actual, quarters, targetQuarters);
            }).ToList();
        }
    }
}

/// <summary>Raw actual totals of a plan cell: sum, row count and the AVG/RATIO observation counts.</summary>
internal sealed record PlanActual(decimal Total, int Count, decimal AvgDenominator, decimal RatioDenominator)
{
    public static PlanActual Of(ServiceRatingDay day, KpiDefinition kpi) => new(day.ValueOf(kpi), 1, day.Count, day.Count);

    public static PlanActual operator +(PlanActual a, PlanActual b) =>
        new(a.Total + b.Total, a.Count + b.Count, a.AvgDenominator + b.AvgDenominator, a.RatioDenominator + b.RatioDenominator);

    public static bool ByObservations(KpiDefinition kpi) => kpi.AggregationType is KpiAggregationType.Avg or KpiAggregationType.Ratio;

    /// <summary>KPI-CALC Phase 4D: SUM adds, AVG/RATIO use the shared calculator (by observations, never by rows),
    /// closing-date KPIs average their readings; rounded to 4 decimals except SUM.</summary>
    public decimal? Actual(KpiDefinition kpi)
    {
        if (Count == 0)
        {
            return null;
        }

        if (kpi.AggregationType.IsSplit())
        {
            return Total;
        }

        if (!ByObservations(kpi))
        {
            return Math.Round(Total / Count, 4);
        }

        var denominator = kpi.AggregationType == KpiAggregationType.Avg ? AvgDenominator : RatioDenominator;
        var actual = KpiActualCalculator.Aggregate(kpi.AggregationType, kpi.Unit, [new KpiActualRow(Total, denominator)]).Actual;
        return actual is null ? null : Math.Round(actual.Value, 4);
    }
}
