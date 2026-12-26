using G54.BLL.Common;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>
/// Tier-3 eligibility (docs/api/TARGET_ALLOCATION_CONTRACT.md, Phase 3): the active employees who work in a department
/// subtree during what is left of the year and hold a responsible position for a KPI (job-position KPI links, falling back
/// to work-type links), and the rest.
/// </summary>
internal static class TargetEmployeeEligibility
{
    public static async Task<(List<Employee> Eligible, List<Employee> Ineligible, string? MostCommonJobPositionName)>
        LoadAsync(IUnitOfWork uow, Guid departmentId, Guid kpiId, EvaluationPeriod year, DateOnly today, CancellationToken cancellationToken)
    {
        var hierarchy = await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), cancellationToken);
        var subtree = hierarchy.Subtree(departmentId);
        var employees = await uow.Employees.Query(false)
            .AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => e.Status == EmployeeStatus.Active)
            .WorkingIn(uow.Repository<EmployeeDepartmentHistory>().Query(false), subtree, year, today)
            .OrderBy(e => e.EmployeeCode)
            .ToListAsync(cancellationToken);

        if (employees.Count == 0)
        {
            return (new List<Employee>(), new List<Employee>(), null);
        }

        var jobPositionIds = employees.Select(e => e.JobPositionId).Distinct().ToList();

        var positionLinks = await uow.JobPositions.Query(false)
            .AsNoTracking()
            .Where(p => jobPositionIds.Contains(p.Id) && p.KpiDefinitions.Any())
            .Select(p => new { p.Id, IsEligible = p.KpiDefinitions.Any(k => k.Id == kpiId) })
            .ToListAsync(cancellationToken);

        var eligibleJobPositionIds = positionLinks.Where(p => p.IsEligible).Select(p => p.Id).ToHashSet();
        var positionsWithKpiLinks = positionLinks.Select(p => p.Id).ToHashSet();

        var positionsWithoutKpiLinks = jobPositionIds.Where(jp => !positionsWithKpiLinks.Contains(jp)).ToList();
        if (positionsWithoutKpiLinks.Count > 0)
        {
            var asOf = year.StartDate;
            var workTypeKpiLinks = await uow.WorkTypeKpis.Query(false)
                .AsNoTracking()
                .Where(wk => wk.KpiDefinitionId == kpiId
                    && wk.EffectiveFrom <= asOf
                    && (wk.EffectiveTo == null || wk.EffectiveTo >= asOf))
                .Select(wk => wk.WorkTypeId)
                .ToListAsync(cancellationToken);

            if (workTypeKpiLinks.Count > 0)
            {
                var matchingJobPositions = await uow.JobPositionWorkTypes.Query(false)
                    .AsNoTracking()
                    .Where(jpwt => positionsWithoutKpiLinks.Contains(jpwt.JobPositionId) && workTypeKpiLinks.Contains(jpwt.WorkTypeId))
                    .Select(jpwt => jpwt.JobPositionId)
                    .ToListAsync(cancellationToken);

                foreach (var jp in matchingJobPositions)
                {
                    eligibleJobPositionIds.Add(jp);
                }
            }
        }

        var eligible = employees.Where(e => eligibleJobPositionIds.Contains(e.JobPositionId)).ToList();
        var ineligible = employees.Where(e => !eligibleJobPositionIds.Contains(e.JobPositionId)).ToList();
        var mostCommonJobPositionName = eligible
            .GroupBy(e => e.JobPosition.Title)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

        return (eligible, ineligible, mostCommonJobPositionName);
    }
}
