using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>The rows of a department's year indexed for the period views: employee year → quarter → month, team rows.</summary>
public sealed partial class EmployeePeriodService
{
    private sealed class PeriodModel
    {
        private readonly Dictionary<(Guid Kpi, Guid Employee), TargetAssignment> empYears = [];
        private readonly Dictionary<(Guid Parent, Guid Period), TargetAssignment> byParentPeriod = [];
        private readonly Dictionary<Guid, TargetAssignment> byId = [];
        private readonly Dictionary<(Guid Kpi, Guid Employee), List<ActualPoint>> actuals;
        private readonly Dictionary<Guid, HashSet<Guid>> eligible;

        public PeriodModel(
            Department department, int year, EvaluationPeriod yearPeriod, List<EvaluationPeriod> quarters, List<EvaluationPeriod> months,
            List<TargetAssignment> deptYears, List<Employee> employees, List<TargetAssignment> rows,
            Dictionary<Guid, HashSet<Guid>> eligible, List<ActualPoint> actuals, DateOnly today)
        {
            Department = department;
            Year = year;
            YearPeriod = yearPeriod;
            Quarters = quarters;
            Months = months;
            DeptYears = deptYears;
            Employees = employees;
            Today = today;
            this.eligible = eligible;
            this.actuals = actuals.GroupBy(a => (a.KpiId, a.EmployeeId)).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var row in rows.Concat(deptYears))
            {
                Remember(row);
            }

            Sent = rows.Any(r => r.EmployeeId != null && r.EvaluationPeriodId == yearPeriod.Id && r.Status == TargetAssignmentStatus.Active);
        }

        public Department Department { get; }

        public int Year { get; }

        public EvaluationPeriod YearPeriod { get; }

        public List<EvaluationPeriod> Quarters { get; }

        public List<EvaluationPeriod> Months { get; }

        public List<TargetAssignment> DeptYears { get; }

        public List<Employee> Employees { get; }

        public DateOnly Today { get; }

        /// <summary>The year has been sent: some employee year row is ACTIVE.</summary>
        public bool Sent { get; }

        public void Remember(TargetAssignment row)
        {
            byId[row.Id] = row;
            if (row.EmployeeId is { } employee && row.EvaluationPeriodId == YearPeriod.Id)
            {
                empYears[(row.KpiDefinitionId, employee)] = row;
            }

            if (row.ParentAssignmentId is { } parent)
            {
                byParentPeriod[(parent, row.EvaluationPeriodId)] = row;
            }
        }

        public TargetAssignment? Parent(TargetAssignment row) =>
            row.ParentAssignmentId is { } id && byId.TryGetValue(id, out var parent) ? parent : null;

        public TargetAssignment? Child(TargetAssignment parent, EvaluationPeriod period) =>
            byParentPeriod.GetValueOrDefault((parent.Id, period.Id));

        /// <summary>Eligible employees of the KPI plus anyone who already has a number for it, in employee code order.</summary>
        public List<Guid> EmployeesOf(Guid kpiId)
        {
            var set = eligible.GetValueOrDefault(kpiId) ?? [];
            return Employees.Where(e => set.Contains(e.Id) || empYears.ContainsKey((kpiId, e.Id))).Select(e => e.Id).ToList();
        }

        public TargetAssignment? EmpYear(Guid kpiId, Guid employee) => empYears.GetValueOrDefault((kpiId, employee));

        /// <summary>The employee's year of this department's KPI; null when they have none, or one of another department.</summary>
        public TargetAssignment? HeldUnder(TargetAssignment deptYear, Guid employee)
        {
            var year = EmpYear(deptYear.KpiDefinitionId, employee);
            for (var row = year; row is not null; row = Parent(row))
            {
                if (row.Id == deptYear.Id)
                {
                    return year;
                }
            }

            return null;
        }

        /// <summary>The year row of a team under the department's KPI, when the department split it by team.</summary>
        public TargetAssignment? TeamYear(TargetAssignment deptYear, Guid departmentId) =>
            byId.Values.FirstOrDefault(r => r.EmployeeId is null && r.DepartmentId == departmentId
                && r.EvaluationPeriodId == YearPeriod.Id && r.ParentAssignmentId == deptYear.Id);

        public TargetAssignment? EmpQuarter(Guid kpiId, Guid employee, int quarter) =>
            EmpYear(kpiId, employee) is { } year ? Child(year, Quarters[quarter]) : null;

        public TargetAssignment? EmpMonth(Guid kpiId, Guid employee, int month) =>
            EmpQuarter(kpiId, employee, month / 3) is { } quarter ? Child(quarter, Months[month]) : null;

        /// <summary>The employee's number for a period; a month without a row is its quarter split evenly (derived).</summary>
        public decimal? Target(KpiDefinition kpi, Guid employee, PeriodScope scope, out bool derived)
        {
            derived = false;
            switch (scope.Kind)
            {
                case PeriodKind.Year:
                    return EmpYear(kpi.Id, employee)?.TargetValue;
                case PeriodKind.Quarter:
                    return EmpQuarter(kpi.Id, employee, scope.Index)?.TargetValue;
                default:
                    if (EmpMonth(kpi.Id, employee, scope.Index) is { } month)
                    {
                        return month.TargetValue;
                    }

                    if (EmpQuarter(kpi.Id, employee, scope.Index / 3) is not { } quarter)
                    {
                        return null;
                    }

                    derived = true;
                    return kpi.AggregationType == KpiAggregationType.Sum
                        ? Split(quarter.TargetValue, [1m, 1m, 1m])[scope.Index % 3]
                        : quarter.TargetValue;
            }
        }

        /// <summary>VALID actuals dated in the range up to today: summed for SUM KPIs, averaged otherwise; null when none.</summary>
        public decimal? Actual(KpiDefinition kpi, Guid employee, DateOnly start, DateOnly end)
        {
            if (start > Today)
            {
                return null;
            }

            var points = actuals.GetValueOrDefault((kpi.Id, employee)) ?? [];
            var inRange = points.Where(p => p.Date >= start && p.Date <= end).Select(p => p.Value).ToList();
            if (kpi.AggregationType == KpiAggregationType.Sum)
            {
                return inRange.Sum();
            }

            return inRange.Count == 0 ? null : Math.Round(inRange.Average(), 4);
        }

        public (DateOnly Start, DateOnly End, string Name) Range(PeriodScope scope) => scope.Kind switch
        {
            PeriodKind.Year => (YearPeriod.StartDate, YearPeriod.EndDate, $"Năm {Year}"),
            PeriodKind.Quarter => (Quarters[scope.Index].StartDate, Quarters[scope.Index].EndDate, $"Quý {scope.Index + 1}/{Year}"),
            _ => (Months[scope.Index].StartDate, Months[scope.Index].EndDate, $"Tháng {scope.Index + 1}/{Year}"),
        };

        public EvaluationPeriod PeriodOf(PeriodScope scope) => scope.Kind switch
        {
            PeriodKind.Year => YearPeriod,
            PeriodKind.Quarter => Quarters[scope.Index],
            _ => Months[scope.Index],
        };

        /// <summary>The department's own row for the period (year or quarter); null for a month.</summary>
        public decimal? DepartmentTarget(TargetAssignment deptYear, PeriodScope scope) => scope.Kind switch
        {
            PeriodKind.Year => deptYear.TargetValue,
            PeriodKind.Quarter => Child(deptYear, Quarters[scope.Index])?.TargetValue,
            _ => null,
        };

        public bool IsOpen(EvaluationPeriod period) => period.EndDate >= Today && period.Status == PeriodStatus.Open;
    }

    /// <summary>
    /// Splits <paramref name="total"/> by <paramref name="weights"/> with the largest remainder on a step of 1 (whole
    /// numbers) or 0.0001; the parts add up to the total exactly. A negative total gives negative parts.
    /// </summary>
    internal static decimal[] Split(decimal total, IReadOnlyList<decimal> weights)
    {
        var sign = total < 0 ? -1m : 1m;
        var amount = Math.Abs(total);
        var usable = weights.Any(w => w > 0) ? weights.Select(w => Math.Max(0m, w)).ToList() : weights.Select(_ => 1m).ToList();
        var step = amount == decimal.Truncate(amount) && usable.All(w => w == decimal.Truncate(w)) ? 1m : 0.0001m;
        var units = decimal.Round(amount / step);
        var sum = usable.Sum();
        var ideal = usable.Select(w => units * w / sum).ToList();
        var parts = ideal.Select(decimal.Floor).ToArray();
        var left = units - parts.Sum();
        foreach (var i in ideal.Select((v, i) => (Remainder: v - decimal.Floor(v), Index: i)).OrderByDescending(x => x.Remainder).Select(x => x.Index))
        {
            if (left <= 0)
            {
                break;
            }

            parts[i]++;
            left--;
        }

        return parts.Select(p => sign * p * step).ToArray();
    }
}
