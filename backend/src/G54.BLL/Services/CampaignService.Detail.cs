using System.Linq.Expressions;
using System.Text.Json;
using G54.BLL.Common;
using G54.BLL.Dtos.Campaign;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// Figures only the campaign detail screen shows (docs/api/CAMPAIGN_CONTRACT.md §5.10).
public sealed partial class CampaignService
{
    /// <summary>The departments of the assignees compared; null below branch scope, a department manager never receives it.</summary>
    private async Task<IReadOnlyList<CampaignDepartmentDto>?> LoadDepartmentsAsync(
        Guid id, CampaignFigures figures, Guid currentUserId, CancellationToken cancellationToken)
    {
        var scope = await access.ResolveAsync(currentUserId, "read", cancellationToken);
        if (scope.Level < AccessScope.BranchLevel)
        {
            return null;
        }

        var assigned = db.CampaignCustomers.AsNoTracking().Where(c => c.BusinessCampaignId == id && c.AssigneeEmployeeId != null);
        async Task<Dictionary<Guid, int>> CountAsync(Expression<Func<CampaignCustomer, bool>> predicate) => await assigned
            .Where(predicate)
            .GroupBy(c => c.AssigneeEmployee!.DepartmentId)
            .Select(g => new { DepartmentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DepartmentId, x => x.Count, cancellationToken);

        var customers = await CountAsync(_ => true);
        var reached = await CountAsync(IsReached(db));
        var closed = await CountAsync(c => c.ContactStatus == CampaignContactStatus.Closed);
        var confirmed = await CountAsync(IsVerified(db));

        var creditedIds = figures.Results.Select(r => r.EmployeeId).OfType<Guid>().Distinct().ToList();
        var departmentOf = await db.Employees.AsNoTracking()
            .Where(e => creditedIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.DepartmentId, cancellationToken);
        var actual = figures.Results
            .Where(r => r.EmployeeId is { } employeeId && departmentOf.ContainsKey(employeeId))
            .GroupBy(r => departmentOf[r.EmployeeId!.Value])
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Value));

        var ids = customers.Keys.Union(actual.Keys).ToList();
        var departments = await db.Departments.AsNoTracking()
            .Where(d => ids.Contains(d.Id))
            .OrderBy(d => d.Name)
            .Select(d => new { d.Id, d.Name })
            .ToListAsync(cancellationToken);
        return departments.ConvertAll(d => new CampaignDepartmentDto(
            d.Id,
            d.Name,
            customers.GetValueOrDefault(d.Id),
            reached.GetValueOrDefault(d.Id),
            closed.GetValueOrDefault(d.Id),
            confirmed.GetValueOrDefault(d.Id),
            figures.Kpi is null ? null : actual.GetValueOrDefault(d.Id)));
    }

    /// <summary>When the campaign was completed or cancelled, and the reason typed; null while it is still open.</summary>
    private async Task<(DateTimeOffset At, string? Reason)?> LoadEndingAsync(BusinessCampaign campaign, CancellationToken cancellationToken)
    {
        if (campaign.Status is BusinessCampaignStatus.Planned or BusinessCampaignStatus.Running)
        {
            return null;
        }

        var entityId = campaign.Id.ToString();
        var log = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityName == "BusinessCampaign" && a.EntityId == entityId && (a.Action == "Complete" || a.Action == "Cancel"))
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => new { a.OccurredAt, a.NewValues })
            .FirstOrDefaultAsync(cancellationToken);
        if (log is null)
        {
            return null;
        }

        using var values = JsonDocument.Parse(log.NewValues ?? "{}");
        return (log.OccurredAt, values.RootElement.TryGetProperty("reason", out var reason) ? reason.GetString() : null);
    }
}
