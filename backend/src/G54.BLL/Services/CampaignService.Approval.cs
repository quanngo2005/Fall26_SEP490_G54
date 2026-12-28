using System.Text.Json;
using G54.BLL.Dtos.Campaign;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>What a campaign plan still needs before it can be approved (docs/api/CAMPAIGN_CONTRACT.md §3.4).</summary>
public sealed partial class CampaignService
{
    /// <summary>The approval issues of each campaign, one query per kind of check for the whole list.</summary>
    private async Task<Dictionary<Guid, List<CampaignApprovalIssueDto>>> GetApprovalIssuesAsync(
        List<Guid> campaignIds,
        CancellationToken cancellationToken)
    {
        if (campaignIds.Count == 0)
        {
            return [];
        }

        var campaigns = await db.BusinessCampaigns.AsNoTracking()
            .Where(c => campaignIds.Contains(c.Id))
            .Select(c => new { c.Id, c.StartDate, c.EndDate, c.TargetValue })
            .ToListAsync(cancellationToken);

        // Same pick as ResolveCampaignKpisAsync, but on the day the campaign starts instead of today.
        var kpiOf = (await (
                from type in db.CampaignWorkTypes.AsNoTracking()
                join mapping in db.WorkTypeKpis on type.WorkTypeId equals mapping.WorkTypeId
                where campaignIds.Contains(type.BusinessCampaignId)
                    && mapping.EffectiveFrom <= type.BusinessCampaign.StartDate
                    && (mapping.EffectiveTo == null || mapping.EffectiveTo >= type.BusinessCampaign.StartDate)
                orderby mapping.IsRequired descending, mapping.EffectiveFrom, mapping.Id
                select new { type.BusinessCampaignId, mapping.KpiDefinitionId, mapping.KpiDefinition.AggregationType })
                .ToListAsync(cancellationToken))
            .GroupBy(k => k.BusinessCampaignId)
            .Select(g => g.First())
            .Where(k => k.AggregationType == KpiAggregationType.Sum)
            .ToDictionary(k => k.BusinessCampaignId, k => k.KpiDefinitionId);

        var participants = await db.Participants.AsNoTracking()
            .Where(p => campaignIds.Contains(p.BusinessCampaignId) && p.Employee.Status == EmployeeStatus.Active)
            .OrderBy(p => p.Employee.EmployeeCode)
            .Select(p => new
            {
                p.BusinessCampaignId,
                p.EmployeeId,
                p.Employee.FullName,
                JobPositionTitle = p.Employee.JobPosition != null ? p.Employee.JobPosition.Title : null,
                PositionFits = p.BusinessCampaign.CampaignWorkTypes.All(t =>
                    t.WorkType.JobPositionWorkTypes.Any(j => j.JobPositionId == p.Employee.JobPositionId)),
            })
            .ToListAsync(cancellationToken);

        var kpiIds = kpiOf.Values.Distinct().ToList();
        var employeeIds = participants.Select(p => p.EmployeeId).Distinct().ToList();
        var targets = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.Status == TargetAssignmentStatus.Active && kpiIds.Contains(t.KpiDefinitionId)
                && t.EmployeeId != null && employeeIds.Contains(t.EmployeeId.Value))
            .Select(t => new { t.EmployeeId, t.KpiDefinitionId, t.EvaluationPeriod.StartDate, t.EvaluationPeriod.EndDate })
            .ToListAsync(cancellationToken);

        return campaigns.ToDictionary(c => c.Id, c =>
        {
            var issues = new List<CampaignApprovalIssueDto>();
            var hasKpi = kpiOf.TryGetValue(c.Id, out var kpiId);
            var people = participants.Where(p => p.BusinessCampaignId == c.Id).ToList();
            if (!hasKpi)
            {
                issues.Add(new("KPI_MISSING", true));
            }

            if (c.TargetValue is null)
            {
                issues.Add(new("TARGET_MISSING", true));
            }

            if (people.Count == 0)
            {
                issues.Add(new("NO_ACTIVE_PARTICIPANT", true));
            }

            issues.AddRange(people.Where(p => !p.PositionFits)
                .Select(p => new CampaignApprovalIssueDto("POSITION_MISMATCH", true, p.EmployeeId, p.FullName, p.JobPositionTitle)));
            issues.AddRange(people
                .Where(p => hasKpi && !targets.Any(t => t.EmployeeId == p.EmployeeId && t.KpiDefinitionId == kpiId
                    && t.StartDate <= c.EndDate && t.EndDate >= c.StartDate))
                .Select(p => new CampaignApprovalIssueDto("PARTICIPANT_NO_KPI_TARGET", false, p.EmployeeId, p.FullName, p.JobPositionTitle)));
            return issues;
        });
    }

    /// <summary>Number of issue kinds (not people) of the planned campaigns in the list.</summary>
    private async Task<List<CampaignSummaryDto>> AddIssueCountsAsync(List<CampaignSummaryDto> items, CancellationToken cancellationToken)
    {
        var issuesOf = await GetApprovalIssuesAsync(
            items.Where(c => c.Status == "PLANNED").Select(c => c.Id).ToList(), cancellationToken);
        return items.ConvertAll(c => issuesOf.TryGetValue(c.Id, out var issues)
            ? c with
            {
                BlockingIssueCount = issues.Where(i => i.IsBlocking).Select(i => i.Code).Distinct().Count(),
                WarningIssueCount = issues.Where(i => !i.IsBlocking).Select(i => i.Code).Distinct().Count(),
            }
            : c);
    }

    private void AddAuditLog(BusinessCampaign campaign, string action, string? reason, Guid actorId) =>
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            EntityName = "BusinessCampaign",
            EntityId = campaign.Id.ToString(),
            Action = action,
            NewValues = JsonSerializer.Serialize(new { status = campaign.Status.ToString().ToUpperInvariant(), reason }),
            ActorId = actorId,
            OccurredAt = campaign.UpdatedAt,
        });
}
