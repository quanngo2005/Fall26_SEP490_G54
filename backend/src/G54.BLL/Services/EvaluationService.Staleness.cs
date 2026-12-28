using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class EvaluationService
{
    /// <summary>
    /// Employees whose calculated evaluation has no input fingerprint (saved before 5D) and whose Actual changed after it was
    /// calculated. An evaluation with a fingerprint is compared on the fingerprint instead (KPI-CALC 5D, P5D-05).
    /// </summary>
    private static async Task<HashSet<Guid>> LoadLegacyStaleEmployeeIdsAsync(
        AppDbContext db,
        EvaluationPeriod period,
        IEnumerable<PerformanceEvaluation> evaluations,
        CancellationToken cancellationToken)
    {
        var calculated = evaluations
            .Where(pe => pe.CalculatedAt.HasValue && TryDeserializeSnapshot(pe.SnapshotJson)?.Fingerprint is null)
            .ToList();
        if (calculated.Count == 0)
        {
            return [];
        }

        var employeeIds = calculated.Select(pe => pe.EmployeeId).Distinct().ToArray();
        var latest = await db.ActualProgresses.AsNoTracking().IgnoreQueryFilters()
            .Where(a => a.TargetAssignment.EmployeeId.HasValue
                && employeeIds.Contains(a.TargetAssignment.EmployeeId.Value)
                && (a.TargetAssignment.EvaluationPeriodId == period.Id
                    || (a.ProgressDate >= period.StartDate && a.ProgressDate <= period.EndDate)))
            .GroupBy(a => a.TargetAssignment.EmployeeId!.Value)
            .Select(g => new { EmployeeId = g.Key, UpdatedAt = g.Max(a => a.UpdatedAt) })
            .ToDictionaryAsync(a => a.EmployeeId, a => a.UpdatedAt, cancellationToken);

        return calculated
            .Where(pe => latest.TryGetValue(pe.EmployeeId, out var updatedAt) && updatedAt > pe.CalculatedAt)
            .Select(pe => pe.EmployeeId)
            .ToHashSet();
    }
}
