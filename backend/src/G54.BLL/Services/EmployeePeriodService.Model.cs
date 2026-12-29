using G54.BLL.Common;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>The rows of a department's year indexed for the period views: employee year → quarter → month, team rows.</summary>
public sealed partial class EmployeePeriodService
{
    private sealed class PeriodModel
    {
        private readonly Dictionary<(Guid Kpi, Guid Employee), TargetAssignment> empYears = [];
        private readonly Dictionary<(Guid Parent, Guid Period), TargetAssignment> byParentPeriod = [];
        private readonly Dictionary<(Guid Kpi, Guid Owner, Guid Period), TargetAssignment> ownRows = [];
        private readonly Dictionary<Guid, TargetAssignment> byId = [];
        private readonly ILookup<(Guid Kpi, Guid Employee), EmployeeDepartmentTimeline.ScopedActual> actuals;
        private readonly ILookup<Guid, EmployeeDepartmentTimeline.ScopedActual> departmentActuals;
        private readonly Dictionary<Guid, DepartmentStay> stays;
        private readonly Dictionary<Guid, HashSet<Guid>> eligible;
        private readonly IReadOnlyDictionary<Guid, ProgressCifs> cifs;

        public PeriodModel(
            Department department, int year, EvaluationPeriod yearPeriod, List<EvaluationPeriod> quarters, List<EvaluationPeriod> months,
            List<TargetAssignment> deptYears, List<Employee> employees, Dictionary<Guid, DepartmentStay> stays, List<TargetAssignment> rows,
            Dictionary<Guid, HashSet<Guid>> eligible, List<EmployeeDepartmentTimeline.ScopedActual> actuals,
            DateOnly today, bool withUnattributed, IReadOnlyDictionary<Guid, ProgressCifs> cifs)
        {
            this.cifs = cifs;
            Department = department;
            Year = year;
            YearPeriod = yearPeriod;
            Quarters = quarters;
            Months = months;
            DeptYears = deptYears;
            Employees = employees;
            Today = today;
            this.eligible = eligible;
            this.stays = stays;
            var included = actuals.Where(a => withUnattributed || !a.Unattributed).ToList();
            this.actuals = included.ToLookup(a => (a.KpiDefinitionId, a.EmployeeId));
            departmentActuals = included.ToLookup(a => a.KpiDefinitionId);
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

        /// <summary>When the employee came to the department and leaves it.</summary>
        public DepartmentStay StayOf(Guid employee) => stays.GetValueOrDefault(employee) ?? DepartmentStay.Whole;

        /// <summary>Working in the department on the day: ACTIVE and not moved to another one by then.</summary>
        public bool WorksOn(Employee employee, DateOnly day) => employee.Status == EmployeeStatus.Active && !(day >= StayOf(employee.Id).LeavesOn);

        /// <summary>The first day of the plan year, or today once it has begun.</summary>
        public DateOnly Now => Today > YearPeriod.StartDate ? Today : YearPeriod.StartDate;

        /// <summary>The year has been sent: some employee year row is ACTIVE.</summary>
        public bool Sent { get; }

        public void Remember(TargetAssignment row)
        {
            byId[row.Id] = row;
            if (row.Status == TargetAssignmentStatus.Active && (row.EmployeeId ?? row.DepartmentId) is { } owner)
            {
                ownRows[(row.KpiDefinitionId, owner, row.EvaluationPeriodId)] = row;
            }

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

        /// <summary>The sent row of an employee or team for a period, whichever row it hangs from.</summary>
        public TargetAssignment? OwnRow(Guid kpiId, Guid owner, EvaluationPeriod period) => ownRows.GetValueOrDefault((kpiId, owner, period.Id));

        /// <summary>The teams between the employee and the department.</summary>
        public List<Guid> TeamsAbove(TargetAssignment deptYear, Guid employee)
        {
            var teams = new List<Guid>();
            for (var row = EmpYear(deptYear.KpiDefinitionId, employee) is { } year ? Parent(year) : null;
                row is not null && row.Id != deptYear.Id;
                row = Parent(row))
            {
                teams.Add(row.DepartmentId!.Value);
            }

            return teams;
        }

        /// <summary>The year row of a team under the department's KPI, when the department split it by team.</summary>
        public TargetAssignment? TeamYear(TargetAssignment deptYear, Guid departmentId) =>
            byId.Values.FirstOrDefault(r => r.EmployeeId is null && r.DepartmentId == departmentId
                && r.EvaluationPeriodId == YearPeriod.Id && r.ParentAssignmentId == deptYear.Id);

        public TargetAssignment? EmpQuarter(Guid kpiId, Guid employee, int quarter) =>
            EmpYear(kpiId, employee) is { } year ? Child(year, Quarters[quarter]) : null;

        public TargetAssignment? EmpMonth(Guid kpiId, Guid employee, int month) =>
            EmpQuarter(kpiId, employee, month / 3) is { } quarter ? Child(quarter, Months[month]) : null;

        /// <summary>The employee's sent quarters and months that are still open, whichever row they hang from.</summary>
        public IEnumerable<TargetAssignment> OpenRows(Guid kpiId, Guid employee) =>
            Quarters.Concat(Months).Where(IsOpen).Select(p => ownRows.GetValueOrDefault((kpiId, employee, p.Id))).OfType<TargetAssignment>();

        /// <summary>
        /// The employee's number for a period; a month without a row is derived from its quarter: split evenly, or for a balance on
        /// the straight line from the quarter before.
        /// </summary>
        public decimal? Target(KpiDefinition kpi, Guid employee, PeriodScope scope, out bool derived)
        {
            derived = false;
            switch (scope.Kind)
            {
                case PeriodKind.Year:
                    return EmpYear(kpi.Id, employee)?.TargetValue;
                case PeriodKind.Quarter:
                    return EmpQuarter(kpi.Id, employee, scope.Index)?.TargetValue ?? OwnTarget(kpi, employee, scope);
                default:
                    if (EmpMonth(kpi.Id, employee, scope.Index) is { } month)
                    {
                        return month.TargetValue;
                    }

                    if (EmpQuarter(kpi.Id, employee, scope.Index / 3) is not { } quarter)
                    {
                        return OwnTarget(kpi, employee, scope);
                    }

                    derived = true;
                    return kpi.AggregationType switch
                    {
                        KpiAggregationType.Sum => Split(quarter.TargetValue, [1m, 1m, 1m])[scope.Index % 3],
                        KpiAggregationType.Balance => KpiSplit.MonthPath(
                            (scope.Index < 3 ? null : EmpQuarter(kpi.Id, employee, (scope.Index / 3) - 1)?.TargetValue) ?? quarter.TargetValue,
                            quarter.TargetValue)[scope.Index % 3],
                        _ => quarter.TargetValue,
                    };
            }
        }

        /// <summary>The owner's sent number for the period even when it hangs from no year row; a threshold falls back to the year.</summary>
        public decimal? OwnTarget(KpiDefinition kpi, Guid owner, PeriodScope scope) =>
            ownRows.TryGetValue((kpi.Id, owner, PeriodOf(scope).Id), out var own) ? own.TargetValue
            : kpi.AggregationType != KpiAggregationType.Sum && ownRows.TryGetValue((kpi.Id, owner, YearPeriod.Id), out var year) ? year.TargetValue
            : null;

        /// <summary>VALID actuals dated in the range up to today. A null employee reads the department's raw rows.</summary>
        public decimal? Actual(KpiDefinition kpi, Guid? employee, DateOnly start, DateOnly end)
        {
            if (start > Today)
            {
                return null;
            }

            var points = employee is { } id ? actuals[(kpi.Id, id)] : departmentActuals[kpi.Id];
            var inRange = points.Where(p => p.Date >= start && p.Date <= end).ToList();
            if (KpiDistinctCustomerReader.Applies(kpi))
            {
                // EX06B: the CIF set of this employee or of the whole department, rebuilt for this range.
                return employee is null && inRange.Count == 0 ? null : KpiDistinctCustomerReader.Count(
                    inRange.Select(p => new DistinctProgressRow(p.Id, p.EmployeeId, p.Value)).ToList(), cifs, IsClosed(start, end)).Actual.Actual;
            }

            if (kpi.AggregationType == KpiAggregationType.Sum)
            {
                return employee is null && inRange.Count == 0 ? null : inRange.Sum(p => p.Value);
            }

            if (kpi.AggregationType is KpiAggregationType.Avg or KpiAggregationType.Ratio)
            {
                // KPI-CALC Phase 4D: an average or ratio is total value / total observations, never a mean of rows.
                var actual = KpiActualCalculator.Aggregate(kpi.AggregationType, kpi.Unit,
                    inRange.Select(p => new KpiActualRow(p.Value, p.Denominator)).ToList()).Actual;
                return actual is null ? null : Math.Round(actual.Value, 4);
            }

            return inRange.Count == 0 ? null : Math.Round(inRange.Average(p => p.Value), 4);
        }

        /// <summary>The rows behind <see cref="Actual"/>, for the shared progress calculation.</summary>
        public List<KpiProgressRow> ProgressRows(Guid kpiId, Guid? employee, DateOnly start, DateOnly lastDay) =>
            (employee is { } id ? actuals[(kpiId, id)] : departmentActuals[kpiId])
                .Where(p => p.Date >= start && p.Date <= lastDay)
                .Select(p => new KpiProgressRow(p.Id, p.EmployeeId, p.Date, p.Value, p.Denominator)).ToList();

        public IReadOnlyDictionary<Guid, ProgressCifs> Cifs => cifs;

        /// <summary>A range is closed when a CLOSED month, quarter or year of the model holds it.</summary>
        public bool IsClosed(DateOnly start, DateOnly end) =>
            Months.Concat(Quarters).Append(YearPeriod).Any(p => p.Status == PeriodStatus.Closed && p.StartDate <= start && p.EndDate >= end);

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
            PeriodKind.Quarter => (Child(deptYear, Quarters[scope.Index]) ?? OwnRow(deptYear.KpiDefinitionId, Department.Id, Quarters[scope.Index]))?.TargetValue,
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
