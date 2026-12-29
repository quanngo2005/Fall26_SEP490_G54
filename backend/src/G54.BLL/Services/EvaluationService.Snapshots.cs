using System.Text.Json;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Evaluation;
using G54.DAL;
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
        EvaluationCriteriaSummaryDto? CriteriaSummary,
        string? Kind = null,
        string? Fingerprint = null,
        int? Rank = null,
        int? RankTotal = null,
        string? DepartmentName = null,
        Guid? JobPositionId = null,
        string? JobPositionTitle = null,
        string? SystemTier = null,
        string? TierCap = null,
        bool? StaleAtLock = null);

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

    /// <summary>The on-time figures to show: the stored ones of a locked period or a published result, otherwise the current ones.</summary>
    internal static async Task<Dictionary<Guid, EvaluationSlaSummaryDto>> LoadReportedSlaAsync(
        AppDbContext db,
        IReadOnlyCollection<Guid> employeeIds,
        EvaluationPeriod period,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var summaries = await WorkPunctuality.LoadAsync(db, employeeIds, period, today, cancellationToken);
        var isLocked = period.Status is PeriodStatus.Locked or PeriodStatus.Closed;
        var stored = await db.PerformanceEvaluations.AsNoTracking()
            .Where(pe => pe.EvaluationPeriodId == period.Id && employeeIds.Contains(pe.EmployeeId)
                && (isLocked || pe.Status == PerformanceEvaluationStatus.Final))
            .Select(pe => new { pe.EmployeeId, pe.SnapshotJson })
            .ToListAsync(cancellationToken);
        foreach (var evaluation in stored)
        {
            var snapshot = TryDeserializeSnapshot(evaluation.SnapshotJson);
            if (snapshot?.SlaSummary is { } frozen && (isLocked || IsPublishedSnapshot(snapshot)))
            {
                summaries[evaluation.EmployeeId] = frozen;
            }
        }

        return summaries;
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
        string kind,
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
        var owners = await EvaluationRoster.OwnerMapAsync(db, empIds, period, cancellationToken);
        var slaByEmployee = await WorkPunctuality.LoadAsync(db, empIds, period, timeProvider.GetBusinessToday(), cancellationToken);

        var profilesByPosition = await LoadProfilesByPositionAsync(
            employees.Values.Select(e => e.JobPositionId),
            period,
            cancellationToken);

        var subjects = new List<PerformanceScoreSubject>();
        foreach (var pe in evaluations)
        {
            if (IsPublishedSnapshot(TryDeserializeSnapshot(pe.SnapshotJson)))
            {
                continue;
            }

            if (employees.TryGetValue(pe.EmployeeId, out var emp)
                && profilesByPosition.TryGetValue(emp.JobPositionId, out var profile))
            {
                subjects.Add(new PerformanceScoreSubject(
                    emp.Id,
                    pe.DepartmentId ?? owners.GetValueOrDefault(emp.Id, emp.DepartmentId),
                    profile,
                    ParseStoredComment(pe.Comment, logger).QualitativeScores));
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

            pe.DepartmentId ??= owners.GetValueOrDefault(emp.Id, emp.DepartmentId);
            var frozen = TryDeserializeSnapshot(pe.SnapshotJson);
            if (IsPublishedSnapshot(frozen))
            {
                continue;
            }

            // Only an approved (FINAL) result has a tier; anything else keeps its score with no tier (P5Z-05, N28).
            // An unpublished result at the lock shows no tier and no rank either (contract section 5, N19).
            var tier = pe.Status == PerformanceEvaluationStatus.Final && kind != SnapshotUnpublishedAtLock ? pe.FinalTier : null;

            scoredMap.TryGetValue(pe.EmployeeId, out var scored);
            // M7 (P5A-06): the stored total keeps the group scores and penalty it was saved with. Today's detail is frozen
            // only when it still matches that score; otherwise it is left out and the snapshot says the score was stale.
            var staleAtLock = frozen?.Fingerprint is { } savedPrint
                && (scored is null || savedPrint != Fingerprint(pe.EvaluationProfileId, scored));
            if (staleAtLock)
            {
                scored = null;
            }

            var quantitativeGroups = scored?.Groups.Where(g => !g.IsQualitative).ToList() ?? [];

            var criteriaGroups = quantitativeGroups.Select(group =>
            {
                var kpiItems = group.Kpis.Select(ToKpiItemDto).ToList();

                return new EvaluationCriterionGroupDto(
                    group.EvaluationProfileItemId,
                    group.CatalogGroupCode,
                    group.Name,
                    group.WeightPercent,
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
            var slaSummary = slaByEmployee[emp.Id];

            var approved = frozen?.Kind == SnapshotApproved || staleAtLock ? frozen : null;
            var snapshot = new EvaluationStaticSnapshot(
                pe.DepartmentId,
                tier,
                pe.TotalScore,
                approved?.BusinessScore ?? businessScore,
                approved?.ServiceQualityScore ?? serviceQualityScore,
                approved?.OperationsScore ?? operationsScore,
                approved?.WeightedKpiScore ?? scored?.WeightedScore,
                approved?.RiskPenalty ?? scored?.RiskPenalty ?? 0m,
                criteriaGroups,
                riskEvents,
                slaSummary,
                criteriaSummary,
                Kind: pe.Status == PerformanceEvaluationStatus.Final ? kind : SnapshotUnpublishedAtLock,
                Fingerprint: frozen?.Fingerprint,
                Rank: tier is null ? null : approved?.Rank,
                RankTotal: approved?.RankTotal,
                DepartmentName: approved?.DepartmentName,
                JobPositionId: approved?.JobPositionId ?? emp.JobPositionId,
                JobPositionTitle: approved?.JobPositionTitle ?? emp.JobPosition?.Title,
                SystemTier: approved?.SystemTier,
                TierCap: approved?.TierCap,
                StaleAtLock: staleAtLock ? true : null);

            pe.SnapshotJson = SerializeSnapshot(snapshot);
        }
    }
}
