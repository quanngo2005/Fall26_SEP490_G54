using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Common;

internal sealed class EmployeeDepartmentTimeline(ILookup<Guid, EmployeeDepartmentHistory> intervals)
{
    public static bool UsesHistory(KpiAggregationType type) =>
        type is KpiAggregationType.Sum or KpiAggregationType.Avg or KpiAggregationType.Ratio;

    public static bool BeforeHireDate(DateOnly? hireDate, DateOnly date) => date < hireDate;

    public Guid? DepartmentOn(Guid employeeId, DateOnly date) => intervals[employeeId]
        .FirstOrDefault(h => h.EffectiveFrom <= date && (h.EffectiveTo == null || date < h.EffectiveTo))?.DepartmentId;

    private static IQueryable<EmployeeDepartmentHistory> Overlapping(
        IQueryable<EmployeeDepartmentHistory> history, DateOnly start, DateOnly end) =>
        history.AsNoTracking().Where(h => h.EffectiveFrom <= end && (h.EffectiveTo == null || h.EffectiveTo > start));

    public static async Task<EmployeeDepartmentTimeline> LoadAsync(IQueryable<EmployeeDepartmentHistory> history,
        List<Guid> employeeIds, DateOnly start, DateOnly end, CancellationToken ct)
    {
        List<EmployeeDepartmentHistory> rows = employeeIds.Count == 0 ? [] : await Overlapping(history, start, end)
            .Where(h => employeeIds.Contains(h.EmployeeId)).ToListAsync(ct);
        return new EmployeeDepartmentTimeline(rows.ToLookup(h => h.EmployeeId));
    }

    public static async Task<List<ScopedActual>> ReadActualsAsync(IQueryable<ActualProgress> actuals,
        IQueryable<EmployeeDepartmentHistory> history, List<Guid> kpiIds, List<Guid> historicalKpiIds,
        List<Guid> subtree, DateOnly start, DateOnly end, CancellationToken ct, List<Guid>? legacyEmployeeIds = null)
    {
        var historicalEmployees = Overlapping(history, start, end)
            .Where(h => subtree.Contains(h.DepartmentId)).Select(h => h.EmployeeId);
        var rows = await actuals.AsNoTracking().Where(a => a.Status == ActualProgressStatus.Valid
                && kpiIds.Contains(a.TargetAssignment.KpiDefinitionId)
                && a.ProgressDate >= start && a.ProgressDate <= end && a.TargetAssignment.Employee != null
                && (subtree.Contains(a.TargetAssignment.Employee.DepartmentId)
                    || (historicalKpiIds.Contains(a.TargetAssignment.KpiDefinitionId)
                        && historicalEmployees.Contains(a.TargetAssignment.EmployeeId!.Value))))
            .Select(a => new
            {
                a.Id,
                a.TargetAssignment.KpiDefinitionId,
                EmployeeId = a.TargetAssignment.EmployeeId!.Value,
                a.ProgressDate,
                a.Value,
                a.Denominator,
                a.TargetAssignment.Employee!.DepartmentId,
                a.TargetAssignment.Employee.HireDate,
                a.TargetAssignment.Employee.Status,
            }).ToListAsync(ct);

        var timeline = await LoadAsync(history, rows.Where(r => historicalKpiIds.Contains(r.KpiDefinitionId))
            .Select(r => r.EmployeeId).Distinct().ToList(), start, end, ct);
        var result = new List<ScopedActual>();
        foreach (var row in rows)
        {
            var actual = new ScopedActual(row.Id, row.KpiDefinitionId, row.EmployeeId, row.ProgressDate, row.Value, row.Denominator);
            if (!historicalKpiIds.Contains(row.KpiDefinitionId))
            {
                if (legacyEmployeeIds?.Contains(row.EmployeeId) ?? row.Status != EmployeeStatus.Terminated)
                {
                    result.Add(actual);
                }
            }
            else if (!BeforeHireDate(row.HireDate, row.ProgressDate))
            {
                var department = timeline.DepartmentOn(row.EmployeeId, row.ProgressDate);
                if (department is { } id && subtree.Contains(id))
                {
                    result.Add(actual);
                }
                else if (department == null && subtree.Contains(row.DepartmentId))
                {
                    // Current membership scopes the diagnostic only. This row never contributes to Actual.
                    result.Add(actual with { Unattributed = true });
                }
            }
        }

        return result;
    }

    internal sealed record ScopedActual(Guid Id, Guid KpiDefinitionId, Guid EmployeeId, DateOnly Date,
        decimal Value, decimal? Denominator, bool Unattributed = false);
}
