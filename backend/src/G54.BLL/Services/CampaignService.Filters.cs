using G54.BLL.Common;
using G54.BLL.Dtos.Campaign;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>Filters of the campaign list and the options they offer (docs/api/CAMPAIGN_CONTRACT.md §3.1).</summary>
public sealed partial class CampaignService
{
    /// <summary>Every filter of the list except the status, which the tabs count by.</summary>
    private static async Task<IQueryable<BusinessCampaign>> FilterAsync(
        IQueryable<BusinessCampaign> query,
        string? search,
        Guid? objectiveId,
        CampaignListFilter? filter,
        CancellationToken cancellationToken)
    {
        if (objectiveId is { } objective)
        {
            query = query.Where(c => c.BusinessObjectiveId == objective);
        }

        if (filter?.WorkTypeId is { } workType)
        {
            query = query.Where(c => c.CampaignWorkTypes.Any(t => t.WorkTypeId == workType));
        }

        if (filter?.DepartmentId is { } department)
        {
            query = query.Where(c => c.OwnerDepartmentId == department);
        }

        if (filter?.From is { } from)
        {
            query = query.Where(c => c.EndDate >= from);
        }

        if (filter?.To is { } to)
        {
            query = query.Where(c => c.StartDate <= to);
        }

        var keyword = TextFold.Fold(search ?? string.Empty);
        if (keyword.Length == 0)
        {
            return query;
        }

        // PostgreSQL has no accent-insensitive match here; a caller reads few campaigns, so their names are matched in memory.
        var names = await query.Select(c => new { c.Id, c.Code, c.Name }).ToListAsync(cancellationToken);
        var ids = names
            .Where(c => TextFold.Fold(c.Code).Contains(keyword, StringComparison.Ordinal)
                || TextFold.Fold(c.Name).Contains(keyword, StringComparison.Ordinal))
            .Select(c => c.Id)
            .ToList();
        return query.Where(c => ids.Contains(c.Id));
    }

    private static Task<List<CampaignWorkTypeOptionDto>> GetWorkTypeOptionsAsync(
        IQueryable<BusinessCampaign> readable, CancellationToken cancellationToken) =>
        readable.SelectMany(c => c.CampaignWorkTypes)
            .Select(t => new { t.WorkTypeId, t.WorkType.Name })
            .Distinct()
            .OrderBy(t => t.Name)
            .Select(t => new CampaignWorkTypeOptionDto(t.WorkTypeId, t.Name))
            .ToListAsync(cancellationToken);

    /// <summary>The units a branch-wide reader can filter by; a department reader has nothing to choose between.</summary>
    private async Task<List<CampaignDepartmentOptionDto>> GetDepartmentOptionsAsync(
        CampaignAccess.Scope scope, IQueryable<BusinessCampaign> readable, CancellationToken cancellationToken)
    {
        if (scope.Level < AccessScope.BranchLevel)
        {
            return [];
        }

        var departments = db.Departments.AsNoTracking()
            .Where(d => d.Status == RecordStatus.Active
                && (d.LevelType != DepartmentLevelType.Team || readable.Any(c => c.OwnerDepartmentId == d.Id)));
        if (scope.DepartmentIds is { } ids)
        {
            departments = departments.Where(d => ids.Contains(d.Id));
        }

        return await departments
            .OrderBy(d => d.LevelType)
            .ThenBy(d => d.Name)
            .Select(d => new CampaignDepartmentOptionDto(d.Id, d.Name, d.LevelType.ToString().ToUpperInvariant()))
            .ToListAsync(cancellationToken);
    }
}
