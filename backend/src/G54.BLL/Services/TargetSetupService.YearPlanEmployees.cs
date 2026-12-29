using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// The employees behind a published year plan, for the BM's progress view: who carries which target, what each of them
/// has achieved and what the DM gave on top (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan: employees").
/// </summary>
public sealed partial class TargetSetupService
{
    public async Task<YearPlanEmployeesDto> GetYearPlanEmployeesAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken)
    {
        await LoadPlanBranchAsync(branchId, userId, cancellationToken);
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken);
        if (yearPeriod is null)
        {
            return new YearPlanEmployeesDto(year, []);
        }

        // only numbers that are shared out have a part for each employee
        var kpis = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => t.DepartmentId == branchId
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.ParentAssignmentId == null
                && t.SplitDimension == null
                && t.Status == TargetAssignmentStatus.Active
                && (t.KpiDefinition.AggregationType == KpiAggregationType.Sum || t.KpiDefinition.AggregationType == KpiAggregationType.Balance))
            .Select(t => new { t.KpiDefinitionId, t.KpiDefinition.AggregationType })
            .Distinct()
            .ToListAsync(cancellationToken);
        var kpiIds = kpis.Select(k => k.KpiDefinitionId).ToList();
        var balances = kpis.Where(k => k.AggregationType == KpiAggregationType.Balance).Select(k => k.KpiDefinitionId).ToList();
        var departments = await LoadPlanDepartmentsAsync(branchId, cancellationToken);
        if (kpiIds.Count == 0 || departments.Count == 0)
        {
            return new YearPlanEmployeesDto(year, []);
        }

        var owners = await LoadUnitOwnersAsync(departments.Select(d => d.Id).ToList(), cancellationToken);
        var rows = new Dictionary<(Guid Kpi, Guid Department, Guid Employee), EmployeeNumbers>();
        await AddEmployeeTargetsAsync(rows, owners, kpiIds, yearPeriod, cancellationToken);
        await AddEmployeeActualsAsync(rows, owners, kpiIds, yearPeriod, cancellationToken);
        await AddEmployeeBalancesAsync(rows, owners, balances, yearPeriod, cancellationToken);

        var employeeIds = rows.Keys.Select(k => k.Employee).Distinct().ToList();
        var employees = await uow.Employees.Query(false)
            .AsNoTracking()
            .Where(e => employeeIds.Contains(e.Id))
            .Select(e => new { e.Id, e.EmployeeCode, e.FullName })
            .ToDictionaryAsync(e => e.Id, cancellationToken);
        return new YearPlanEmployeesDto(year, rows
            .Where(r => employees.ContainsKey(r.Key.Employee))
            .OrderBy(r => r.Key.Kpi)
            .ThenBy(r => r.Key.Department)
            .ThenBy(r => employees[r.Key.Employee].EmployeeCode, StringComparer.Ordinal)
            .Select(r => new YearPlanEmployeeDto(
                r.Key.Kpi, r.Key.Department, r.Key.Employee, employees[r.Key.Employee].FullName,
                r.Value.Target, r.Value.TargetQuarters, r.Value.TargetMonths, r.Value.ActualMonths,
                r.Value.Secondary is { } given ? new YearPlanSecondaryDto(given, r.Value.SecondaryQuarters) : null))
            .ToList());
    }

    /// <summary>
    /// Sent (ACTIVE) employee targets under the year of a department or of one of its teams, primary and secondary; a
    /// draft stays with the DM. The secondary rows are outside the model's PRIMARY query filter.
    /// </summary>
    private async Task AddEmployeeTargetsAsync(
        Dictionary<(Guid Kpi, Guid Department, Guid Employee), EmployeeNumbers> rows,
        Dictionary<Guid, Guid> owners, List<Guid> kpiIds, EvaluationPeriod yearPeriod, CancellationToken ct)
    {
        var ownerIds = owners.Keys.ToList();
        var active = uow.TargetAssignments.Query(false)
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Status == TargetAssignmentStatus.Active && t.ParentAssignmentId != null);
        var years = await active
            .Where(t => t.EmployeeId != null
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.SplitDimension == TargetSplitDimension.Org
                && kpiIds.Contains(t.KpiDefinitionId)
                && t.ParentAssignment!.EmployeeId == null
                && t.ParentAssignment.DepartmentId != null
                && ownerIds.Contains(t.ParentAssignment.DepartmentId.Value))
            .Select(t => new { t.Id, t.KpiDefinitionId, Owner = t.ParentAssignment!.DepartmentId!.Value, Employee = t.EmployeeId!.Value, t.TargetKind, t.TargetValue })
            .ToListAsync(ct);
        var byYear = new Dictionary<Guid, (EmployeeNumbers Numbers, bool Secondary)>();
        foreach (var row in years)
        {
            var secondary = row.TargetKind == TargetKinds.Secondary;
            if (secondary && row.TargetValue <= 0)
            {
                continue;
            }

            var numbers = NumbersOf(rows, (row.KpiDefinitionId, owners[row.Owner], row.Employee));
            byYear[row.Id] = (numbers, secondary);
            if (secondary)
            {
                numbers.Secondary = (numbers.Secondary ?? 0m) + row.TargetValue;
            }
            else
            {
                numbers.Target = (numbers.Target ?? 0m) + row.TargetValue;
            }
        }

        var yearIds = byYear.Keys.ToList();
        var quarters = await active
            .Where(t => yearIds.Contains(t.ParentAssignmentId!.Value) && t.SplitDimension == TargetSplitDimension.Period)
            .Select(t => new { t.Id, Parent = t.ParentAssignmentId!.Value, t.EvaluationPeriod.StartDate.Month, t.TargetValue })
            .ToListAsync(ct);
        foreach (var quarter in quarters)
        {
            var (numbers, secondary) = byYear[quarter.Parent];
            var index = (quarter.Month - 1) / 3;
            if (secondary)
            {
                numbers.SecondaryQuarters[index] += quarter.TargetValue;
            }
            else
            {
                numbers.TargetQuarters[index] = (numbers.TargetQuarters[index] ?? 0m) + quarter.TargetValue;
            }
        }

        var quarterOwners = quarters.Where(q => !byYear[q.Parent].Secondary).ToDictionary(q => q.Id, q => byYear[q.Parent].Numbers);
        var quarterIds = quarterOwners.Keys.ToList();
        var months = await active
            .Where(t => quarterIds.Contains(t.ParentAssignmentId!.Value) && t.SplitDimension == TargetSplitDimension.Period)
            .Select(t => new { Parent = t.ParentAssignmentId!.Value, t.EvaluationPeriod.StartDate.Month, t.TargetValue })
            .ToListAsync(ct);
        foreach (var month in months)
        {
            var numbers = quarterOwners[month.Parent];
            numbers.TargetMonths[month.Month - 1] = (numbers.TargetMonths[month.Month - 1] ?? 0m) + month.TargetValue;
        }
    }

    /// <summary>
    /// The balances an employee has at the end of each month (yesterday's in the running one), and the quarters and months of
    /// their target that hang from the row of the same period above them.
    /// </summary>
    private async Task AddEmployeeBalancesAsync(
        Dictionary<(Guid Kpi, Guid Department, Guid Employee), EmployeeNumbers> rows,
        Dictionary<Guid, Guid> owners, List<Guid> kpiIds, EvaluationPeriod yearPeriod, CancellationToken ct)
    {
        if (kpiIds.Count == 0)
        {
            return;
        }

        var ownerIds = owners.Keys.ToList();
        var levels = await uow.TargetAssignments.Query(false)
            .AsNoTracking()
            .Where(t => kpiIds.Contains(t.KpiDefinitionId) && t.EmployeeId != null && t.Status == TargetAssignmentStatus.Active
                && t.SplitDimension == TargetSplitDimension.Org
                && t.EvaluationPeriod.StartDate >= yearPeriod.StartDate && t.EvaluationPeriod.EndDate <= yearPeriod.EndDate
                && (t.EvaluationPeriod.PeriodType == PeriodType.Quarter || t.EvaluationPeriod.PeriodType == PeriodType.Month)
                && t.ParentAssignment!.DepartmentId != null && ownerIds.Contains(t.ParentAssignment.DepartmentId.Value))
            .Select(t => new
            {
                t.KpiDefinitionId,
                Owner = t.ParentAssignment!.DepartmentId!.Value,
                Employee = t.EmployeeId!.Value,
                t.EvaluationPeriod.PeriodType,
                t.EvaluationPeriod.StartDate.Month,
                t.TargetValue,
            })
            .ToListAsync(ct);
        foreach (var level in levels)
        {
            var numbers = NumbersOf(rows, (level.KpiDefinitionId, owners[level.Owner], level.Employee));
            if (level.PeriodType == PeriodType.Quarter)
            {
                numbers.TargetQuarters[(level.Month - 1) / 3] = level.TargetValue;
            }
            else
            {
                numbers.TargetMonths[level.Month - 1] = level.TargetValue;
            }
        }

        var today = clock.GetBusinessToday();
        var dates = Enumerable.Range(0, 12).Select(yearPeriod.StartDate.AddMonths).Where(d => d <= today)
            .Select(d => KpiBalanceSnapshotReader.ClosingDate(d.AddMonths(1).AddDays(-1), today)).Distinct().ToList();
        foreach (var row in (await KpiBalanceSnapshotReader.WithUnitsAsync(uow, kpiIds, dates, ct))
            .Where(r => owners.ContainsKey(r.Unit) && r.Date >= yearPeriod.StartDate))
        {
            NumbersOf(rows, (row.KpiId, owners[row.Unit], row.EmployeeId)).ActualMonths[row.Date.Month - 1] = row.Value;
        }
    }

    /// <summary>VALID actuals recorded for an employee, by month, under the same department as in the plan's own totals.</summary>
    private async Task AddEmployeeActualsAsync(
        Dictionary<(Guid Kpi, Guid Department, Guid Employee), EmployeeNumbers> rows,
        Dictionary<Guid, Guid> owners, List<Guid> kpiIds, EvaluationPeriod yearPeriod, CancellationToken ct)
    {
        var ownerIds = owners.Keys.ToList();
        var stays = uow.Repository<EmployeeDepartmentHistory>().Query(false);
        var actuals = await uow.ActualProgresses.Query(false)
            .AsNoTracking()
            .Where(a => a.Status == ActualProgressStatus.Valid
                && a.ProgressDate >= yearPeriod.StartDate && a.ProgressDate <= yearPeriod.EndDate
                && a.TargetAssignment.EmployeeId != null
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId))
            .Select(a => new
            {
                a.TargetAssignment.KpiDefinitionId,
                Owner = a.TargetAssignment.DepartmentId ?? stays
                    .Where(h => h.EmployeeId == a.TargetAssignment.EmployeeId && h.EffectiveFrom <= a.ProgressDate
                        && (h.EffectiveTo == null || a.ProgressDate < h.EffectiveTo))
                    .Select(h => (Guid?)h.DepartmentId).FirstOrDefault() ?? a.TargetAssignment.Employee!.DepartmentId,
                Employee = a.TargetAssignment.EmployeeId!.Value,
                a.ProgressDate.Month,
                a.Value,
            })
            .Where(x => ownerIds.Contains(x.Owner))
            .GroupBy(x => new { x.KpiDefinitionId, x.Owner, x.Employee, x.Month })
            .Select(g => new { g.Key.KpiDefinitionId, g.Key.Owner, g.Key.Employee, g.Key.Month, Total = g.Sum(x => x.Value) })
            .ToListAsync(ct);
        foreach (var a in actuals)
        {
            var numbers = NumbersOf(rows, (a.KpiDefinitionId, owners[a.Owner], a.Employee));
            numbers.ActualMonths[a.Month - 1] = (numbers.ActualMonths[a.Month - 1] ?? 0m) + a.Total;
        }
    }

    private static EmployeeNumbers NumbersOf(
        Dictionary<(Guid Kpi, Guid Department, Guid Employee), EmployeeNumbers> rows, (Guid Kpi, Guid Department, Guid Employee) key)
    {
        if (!rows.TryGetValue(key, out var numbers))
        {
            rows[key] = numbers = new EmployeeNumbers();
        }

        return numbers;
    }

    /// <summary>One employee's year of a KPI while it is being added up.</summary>
    private sealed class EmployeeNumbers
    {
        public decimal? Target { get; set; }

        public decimal?[] TargetQuarters { get; } = new decimal?[4];

        public decimal?[] TargetMonths { get; } = new decimal?[12];

        public decimal?[] ActualMonths { get; } = new decimal?[12];

        public decimal? Secondary { get; set; }

        public decimal[] SecondaryQuarters { get; } = new decimal[4];
    }
}
