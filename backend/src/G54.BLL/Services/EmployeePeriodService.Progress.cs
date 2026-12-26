using G54.BLL.Common;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Progress of the period detail: the same calculation as Home and My Targets, for each employee and the department.</summary>
public sealed partial class EmployeePeriodService
{
    private async Task<PeriodProgress> LoadProgressAsync(PeriodModel m, PeriodScope scope, CancellationToken ct)
    {
        var (start, end, _) = m.Range(scope);
        var owners = m.Employees.Select(e => e.Id).ToList();
        var kpiIds = m.DeptYears.Select(t => t.KpiDefinitionId).Distinct().ToList();
        var plans = KpiMonthPlan.Build(await KpiMonthPlan.Query(uow.TargetAssignments.Query(false), start, end)
            .Where(t => kpiIds.Contains(t.KpiDefinitionId)
                && ((t.EmployeeId != null && owners.Contains(t.EmployeeId.Value))
                    || (t.EmployeeId == null && t.DepartmentId == m.Department.Id)))
            .ToListAsync(ct));
        var balanceKpis = m.DeptYears.Where(t => t.KpiDefinition.AggregationType == KpiAggregationType.Balance)
            .Select(t => t.KpiDefinitionId).Distinct().ToList();
        var balances = balanceKpis.Count == 0 ? [] : await KpiBalanceSnapshotReader.BalancesOnAsync(
            uow.Repository<KpiBalanceSnapshot>().Query(false), balanceKpis, KpiBalanceSnapshotReader.ClosingDate(end, m.Today), ct);
        var workingDays = await workingCalendar.GetWorkingDaysAsync(null, start, end, ct);
        var isFinal = m.Quarters.Concat(m.Months).Append(m.YearPeriod)
            .Any(p => p.Status is PeriodStatus.Locked or PeriodStatus.Closed && p.StartDate <= start && p.EndDate >= end);
        return new PeriodProgress(
            new KpiProgressEvaluator(start, end, m.Today, workingDays, isFinal, systemParameters.Value), start, end, plans, balances,
            await KpiSourceMarks.ConfirmedAsync(uow.ImportBatches.Query(false), ct),
            await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), ct));
    }

    private sealed class PeriodProgress(
        KpiProgressEvaluator evaluator, DateOnly start, DateOnly end, ILookup<(Guid Owner, Guid KpiId), KpiMonthPlan> plans,
        Dictionary<(Guid EmployeeId, Guid KpiId), decimal> balances, IReadOnlyList<KpiUnitMark> marks, DepartmentHierarchy hierarchy)
    {
        public KpiPeriodClock Clock => evaluator.Clock;

        public DateOnly? ClosedThrough => evaluator.ClosedThrough;

        public KpiProgress OfEmployee(PeriodModel m, KpiDefinition kpi, Guid employeeId, decimal? target) =>
            Evaluate(m, kpi, employeeId, employeeId, [employeeId], target);

        /// <param name="holders">The people who hold the KPI; a balance missing for one of them makes the total partial.</param>
        /// <param name="planned">Total of the employees, used when the department has no number of its own for the period.</param>
        public KpiProgress OfDepartment(PeriodModel m, KpiDefinition kpi, IReadOnlyCollection<Guid> holders, decimal? target, decimal? planned) =>
            Evaluate(m, kpi, m.Department.Id, null, holders,
                target ?? planned);

        private KpiProgress Evaluate(
            PeriodModel m, KpiDefinition kpi, Guid owner, Guid? employeeId, IReadOnlyCollection<Guid> holders, decimal? target)
        {
            var units = m.Employees.Where(e => holders.Contains(e.Id)).Select(e => e.DepartmentId).Distinct().ToList();
            Func<DateOnly, KpiReading> read;
            if (kpi.AggregationType == KpiAggregationType.Balance)
            {
                var found = holders.Where(e => balances.ContainsKey((e, kpi.Id))).Select(e => balances[(e, kpi.Id)]).ToList();
                var reading = new KpiReading(found.Count == 0 ? null : found.Sum(), found.Count > 0, IsPartial: found.Count < holders.Count);
                read = _ => reading;
            }
            else
            {
                var isClosed = m.IsClosed(start, end);
                read = lastDay => KpiProgressRow.Read(kpi, m.ProgressRows(kpi.Id, employeeId, start, lastDay), m.Cifs, isClosed);
            }

            return evaluator.Evaluate(kpi, target, plans[(owner, kpi.Id)].ToList(), KpiSourceMarks.Of(marks, hierarchy, units), read);
        }
    }
}
