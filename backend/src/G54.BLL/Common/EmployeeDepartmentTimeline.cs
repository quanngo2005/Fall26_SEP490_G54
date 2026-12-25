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

    /// <summary>The department the person was in when the loaded range began, or the first one they joined during it.</summary>
    public Guid? FirstDepartment(Guid employeeId) => intervals[employeeId].MinBy(h => h.EffectiveFrom)?.DepartmentId;

    /// <summary>Everyone who belonged to one of the departments on some day of the range.</summary>
    public static IQueryable<Guid> MembersOf(
        IQueryable<EmployeeDepartmentHistory> history, List<Guid> subtree, DateOnly start, DateOnly end) =>
        Overlapping(history, start, end).Where(h => subtree.Contains(h.DepartmentId)).Select(h => h.EmployeeId);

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
        var historicalEmployees = MembersOf(history, subtree, start, end);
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
            var actual = new ScopedActual(row.Id, row.KpiDefinitionId, row.EmployeeId, row.ProgressDate, row.Value, row.Denominator, DepartmentId: row.DepartmentId);
            if (!historicalKpiIds.Contains(row.KpiDefinitionId))
            {
                if (legacyEmployeeIds?.Contains(row.EmployeeId) ?? row.Status != EmployeeStatus.Terminated)
                {
                    result.Add(actual);
                }
            }
            else if (timeline.Attribute(actual, row.HireDate, subtree) is { } attributed)
            {
                result.Add(attributed);
            }
        }

        return result;
    }

    /// <summary>Every KPI from the source that counts on its day: the ledger, and the ratings for the service-rating KPIs.</summary>
    public static async Task<List<ScopedActual>> ReadActualsAndRatingsAsync(IQueryable<ActualProgress> actuals, IQueryable<ServiceRating> ratings,
        IQueryable<EmployeeDepartmentHistory> history, List<KpiDefinition> kpis, List<Guid> historicalKpiIds,
        List<Guid> subtree, DateOnly start, DateOnly end, CancellationToken ct, List<Guid>? legacyEmployeeIds = null)
    {
        var rows = await ReadActualsAsync(ServiceRatingKpi.LedgerRows(actuals, ratings), history, kpis.Select(k => k.Id).ToList(),
            historicalKpiIds, subtree, start, end, ct, legacyEmployeeIds);
        rows.AddRange(await ReadRatingsAsync(ratings, history, kpis.Where(ServiceRatingKpi.ReadsRatings).ToList(), subtree, start, end, ct));
        return rows;
    }

    /// <summary>The readings of the service-rating KPIs, one per person, day and KPI, attributed like the ledger rows.</summary>
    public static async Task<List<ScopedActual>> ReadRatingsAsync(IQueryable<ServiceRating> ratings,
        IQueryable<EmployeeDepartmentHistory> history, List<KpiDefinition> kpis,
        List<Guid> subtree, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (kpis.Count == 0)
        {
            return [];
        }

        var members = MembersOf(history, subtree, start, end);
        var scoped = ratings.Where(r => r.RatingDate >= start && r.RatingDate <= end
            && (subtree.Contains(r.Employee.DepartmentId) || members.Contains(r.EmployeeId)));
        var days = await ServiceRatingKpi.ReadDaysAsync(scoped, ct);
        var people = await scoped.AsNoTracking().Select(r => new { r.EmployeeId, r.Employee.DepartmentId, r.Employee.HireDate })
            .Distinct().ToDictionaryAsync(p => p.EmployeeId, ct);
        var timeline = await LoadAsync(history, [.. people.Keys], start, end, ct);
        return days.SelectMany(day => kpis.Select(kpi => timeline.Attribute(
                new ScopedActual(Guid.Empty, kpi.Id, day.EmployeeId, day.Date, day.ValueOf(kpi), day.Count, DepartmentId: people[day.EmployeeId].DepartmentId),
                people[day.EmployeeId].HireDate, subtree)))
            .OfType<ScopedActual>().ToList();
    }

    /// <summary>Puts a reading in the department of its day; null when it falls outside the subtree or before the hire date.</summary>
    private ScopedActual? Attribute(ScopedActual actual, DateOnly? hireDate, List<Guid> subtree)
    {
        if (BeforeHireDate(hireDate, actual.Date))
        {
            return null;
        }

        if (DepartmentOn(actual.EmployeeId, actual.Date) is { } department)
        {
            return subtree.Contains(department) ? actual with { DepartmentId = department } : null;
        }

        // Current membership scopes the diagnostic only. This row never contributes to Actual.
        return subtree.Contains(actual.DepartmentId) ? actual with { Unattributed = true } : null;
    }

    /// <param name="DepartmentId">The person's department on that day, or today's for a KPI that does not use the history.</param>
    internal sealed record ScopedActual(Guid Id, Guid KpiDefinitionId, Guid EmployeeId, DateOnly Date,
        decimal Value, decimal? Denominator, bool Unattributed = false, Guid DepartmentId = default);
}
