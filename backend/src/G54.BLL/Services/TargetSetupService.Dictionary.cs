using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>The KPI dictionary behind the year-target template (GET /target-assignments/import/template).</summary>
public sealed partial class TargetSetupService
{
    public async Task<KpiDictionaryDto> GetKpiDictionaryAsync(Guid branchId, int year, Guid userId, CancellationToken cancellationToken)
    {
        var branch = await LoadPlanBranchAsync(branchId, userId, cancellationToken);
        var kpis = await uow.KpiDefinitions.Query(false)
            .AsNoTracking()
            .Include(k => k.KpiGroup)
            .Where(k => k.Status == KpiStatus.Active || k.Status == KpiStatus.Inactive || k.Status == KpiStatus.Archived)
            .OrderBy(k => k.KpiGroup.Code).ThenBy(k => k.Code)
            .ToListAsync(cancellationToken);
        var years = Enumerable.Range(year - YearPlanHistoryDepth, YearPlanHistoryDepth).ToList();
        // the branch counts what its departments achieved
        var departments = await LoadPlanDepartmentsAsync(branchId, cancellationToken);
        var history = await LoadPlanHistoryAsync(branchId, departments, kpis, years, cancellationToken);
        // only assigned numbers go into the file: a proposed or typed one read back would become assigned
        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken);
        List<TargetAssignment> yearRows = yearPeriod is null ? [] : await LoadBranchYearRowsAsync(branchId, yearPeriod.Id, false, cancellationToken);
        var assigned = yearRows
            .Where(r => r.ValueSource == TargetValueSources.Imported)
            .ToDictionary(r => r.KpiDefinitionId, r => (decimal?)r.TargetValue);
        return new KpiDictionaryDto(branch.Code, year, kpis.Select(k => new KpiDictionaryItemDto(
            k.Code, k.Name, k.KpiGroup.Name, k.Unit, k.Formula, k.AggregationType.ToEnumString(), k.Direction.ToEnumString(),
            k.Description, k.Status == KpiStatus.Active,
            history.For(k, null, years).Select(h => new KpiDictionaryYearDto(h.Year, h.Target, h.Actual)).ToList(),
            assigned.GetValueOrDefault(k.Id))).ToList());
    }
}
