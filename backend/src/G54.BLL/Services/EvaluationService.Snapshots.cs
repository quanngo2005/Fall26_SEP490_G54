using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Evaluation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class EvaluationService
{
    internal sealed record EvaluationStaticSnapshot(
        Guid? DepartmentId,
        string? FinalTier,
        decimal? TotalScore,
        decimal? BusinessScore,
        decimal? ServiceQualityScore,
        decimal? OperationsScore,
        decimal? WeightedKpiScore,
        decimal RiskPenalty,
        IReadOnlyList<EvaluationCriterionGroupDto> CriteriaGroups,
        IReadOnlyList<EvaluationRiskEventDto> RiskEvents,
        EvaluationSlaSummaryDto? SlaSummary,
        EvaluationCriteriaSummaryDto? CriteriaSummary);

    private static string SerializeSnapshot(EvaluationStaticSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, JsonOptions);

    private static EvaluationStaticSnapshot? TryDeserializeSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<EvaluationStaticSnapshot>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<HashSet<Guid>> LoadDepartmentManagerEmployeeIdsAsync(CancellationToken cancellationToken)
    {
        var dmRoleUserEmpIds = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.Role.Code == RoleCodes.DeptManager
                && ur.Role.Status == RecordStatus.Active
                && !ur.Account.IsLocked)
            .Select(ur => ur.Account.EmployeeId)
            .ToListAsync(cancellationToken);

        return dmRoleUserEmpIds.ToHashSet();
    }

    private static bool IsDepartmentManager(Employee emp, HashSet<Guid> dmRoleEmployeeIds)
    {
        if (dmRoleEmployeeIds.Contains(emp.Id))
        {
            return true;
        }

        var posCode = emp.JobPosition?.Code;
        return string.Equals(posCode, JobPositionCodes.SalesManager, StringComparison.OrdinalIgnoreCase)
            || string.Equals(posCode, JobPositionCodes.PgdDirector, StringComparison.OrdinalIgnoreCase)
            || string.Equals(posCode, JobPositionCodes.DeptManager, StringComparison.OrdinalIgnoreCase);
    }

    private async Task CapturePeriodSnapshotsAsync(
        EvaluationPeriod period,
        List<PerformanceEvaluation> evaluations,
        CancellationToken cancellationToken)
    {
        if (evaluations.Count == 0)
        {
            return;
        }

        var empIds = evaluations.Select(e => e.EmployeeId).Distinct().ToList();
        var employees = await db.Employees.AsNoTracking()
            .Include(e => e.JobPosition)
            .Where(e => empIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, cancellationToken);

        var profilesByPosition = await LoadProfilesByPositionAsync(
            employees.Values.Select(e => e.JobPositionId),
            period,
            cancellationToken);

        var subjects = new List<PerformanceScoreSubject>();
        foreach (var pe in evaluations)
        {
            if (!string.IsNullOrWhiteSpace(pe.SnapshotJson))
            {
                continue;
            }

            if (employees.TryGetValue(pe.EmployeeId, out var emp)
                && profilesByPosition.TryGetValue(emp.JobPositionId, out var profile))
            {
                subjects.Add(new PerformanceScoreSubject(
                    emp.Id,
                    pe.DepartmentId ?? emp.DepartmentId,
                    profile,
                    new Dictionary<Guid, QualitativeScoreInputDto>()));
            }
        }

        var scoredMap = subjects.Count > 0
            ? await calculator.CalculateAsync(subjects, period, cancellationToken)
            : new Dictionary<Guid, PerformanceScoreResult>();

        var kpiMetThreshold = Params.EvalKpiMetThresholdPercent;
        var kpiNearThreshold = Params.EvalKpiNearThresholdPercent;

        foreach (var pe in evaluations)
        {
            if (!employees.TryGetValue(pe.EmployeeId, out var emp))
            {
                continue;
            }

            pe.DepartmentId ??= emp.DepartmentId;
            pe.FinalTier ??= ResolveFinalTierCode(pe);

            if (!string.IsNullOrWhiteSpace(pe.SnapshotJson))
            {
                continue;
            }

            scoredMap.TryGetValue(pe.EmployeeId, out var scored);
            var quantitativeGroups = scored?.Groups.Where(g => !g.IsQualitative).ToList() ?? [];
            var totalQuantWeight = quantitativeGroups.Sum(g => g.WeightPercent);

            var criteriaGroups = quantitativeGroups.Select(group =>
            {
                var kpiItems = group.Kpis.Select(kpi => new EvaluationKpiItemDto(
                    kpi.KpiDefinitionId,
                    kpi.Code,
                    kpi.Name,
                    kpi.Unit,
                    Math.Round(kpi.SharePercent, 2),
                    kpi.TargetValue is > 0m ? kpi.TargetValue : null,
                    kpi.ResolvedActualValue ?? kpi.ActualValue,
                    kpi.AchievementPercentCapped,
                    kpi.ComponentScore,
                    kpi.IsBaselineMet,
                    kpi.IsIncentiveEligible,
                    kpi.CapPoints,
                    kpi.BaselinePoints,
                    kpi.WeightedActualValue)).ToList();

                var normalizedWeight = totalQuantWeight > 0m
                    ? Math.Round(group.WeightPercent * 100m / totalQuantWeight, 2)
                    : group.WeightPercent;

                return new EvaluationCriterionGroupDto(
                    group.EvaluationProfileItemId,
                    group.CatalogGroupCode,
                    group.Name,
                    normalizedWeight,
                    group.Score,
                    kpiItems);
            }).ToList();

            var riskEvents = (scored?.RiskEvents ?? [])
                .Select(re => new EvaluationRiskEventDto(
                    re.Id,
                    re.Code,
                    re.EventType,
                    re.Description,
                    re.Severity.ToString().ToUpperInvariant(),
                    RiskPenalty(re, Params),
                    re.OccurredAt))
                .ToList();

            var (businessScore, serviceQualityScore, operationsScore) = scored?.ComponentScores() ?? (null, null, null);
            var allKpis = criteriaGroups.SelectMany(g => g.KpiItems).ToList();
            var achievedCount = allKpis.Count(k => k.AchievementPercent.HasValue && k.AchievementPercent.Value >= kpiMetThreshold);
            var nearCount = allKpis.Count(k => k.AchievementPercent.HasValue && k.AchievementPercent.Value < kpiMetThreshold && k.AchievementPercent.Value >= kpiNearThreshold);
            var totalCount = allKpis.Count;
            var belowCount = totalCount - achievedCount - nearCount;
            decimal? achievedRate = totalCount > 0
                ? Math.Round((decimal)achievedCount * 100m / totalCount, 1, MidpointRounding.AwayFromZero)
                : null;
            var criteriaSummary = new EvaluationCriteriaSummaryDto(achievedCount, nearCount, belowCount, totalCount, achievedRate);
            var slaSummary = await LoadEmployeeSlaSummaryAsync(emp.Id, period, cancellationToken);

            var snapshot = new EvaluationStaticSnapshot(
                pe.DepartmentId,
                pe.FinalTier,
                pe.TotalScore,
                businessScore,
                serviceQualityScore,
                operationsScore,
                scored?.QuantitativeScore,
                scored?.RiskPenalty ?? 0m,
                criteriaGroups,
                riskEvents,
                slaSummary,
                criteriaSummary);

            pe.SnapshotJson = SerializeSnapshot(snapshot);
        }
    }
}
