using System.ComponentModel.DataAnnotations;
using G54.BLL.Dtos.EvaluationPeriod;

namespace G54.BLL.Dtos.Evaluation;

public sealed record PersonalEvaluationCriteriaItemDto(
    Guid Id,
    string Name,
    decimal WeightPercent,
    string ActualTargetDisplay,
    decimal? Score,
    decimal? WeightedScore,
    bool HasDrilldown,
    Guid? KpiDefinitionId = null,
    decimal? BaselinePoints = null,
    decimal? WeightedActualPoints = null,
    bool IsBaselineMet = false,
    bool IsIncentiveEligible = false,
    string TargetDisplay = "—",
    string ActualDisplay = "—",
    decimal? CapPoints = null,
    decimal? PreviousScore = null,
    string? ScoreStatus = null);

public sealed record PersonalEvaluationCriteriaGroupDto(
    Guid EvaluationProfileItemId,
    string GroupCode,
    string GroupName,
    decimal WeightPercent,
    decimal? GroupScore,
    IReadOnlyList<PersonalEvaluationCriteriaItemDto> Criteria);

public sealed record PersonalEvaluationViewDto(
    Guid PeriodId,
    string PeriodName,
    string PeriodCode,
    string Status,
    string AppealDeadlineText,
    int AppealRemainingDays,
    bool CanAppeal,
    decimal? TotalPeScore,
    decimal? ScoreDelta,
    string? PreviousPeriodName,
    decimal? PreviousPeriodScore,
    string? Tier,
    IReadOnlyList<string> AllTiers,
    string? RankingPercentile,
    int? RankingPosition,
    int? RankingTotalEmployees,
    string RankingRoleTitle,
    IReadOnlyList<PersonalEvaluationCriteriaItemDto> Criteria,
    decimal? QualityRatio,
    decimal RiskPenalty,
    string? ManagerFeedback,
    IReadOnlyList<PersonalEvaluationCriteriaGroupDto>? CriteriaGroups = null,
    EvaluationCriteriaSummaryDto? CriteriaSummary = null,
    EvaluationSlaSummaryDto? SlaSummary = null,
    int RiskCount = 0,
    IReadOnlyList<EvaluationRiskEventDto>? RiskEvents = null,
    IReadOnlyList<FocusKpiSummaryDto>? FocusKpis = null,
    Guid? EvaluationId = null,
    string PeriodStatus = "OPEN",
    bool IsStaticSnapshot = false,
    DateTimeOffset? NumbersPublishedAt = null,
    int AppealWindowDays = 0,
    bool IsPublished = false,
    bool IsUnpublishedAtLock = false,
    DateTimeOffset? AutoLockAt = null);

public sealed record PersonalCriteriaLedgerItemDto(
    Guid Id,
    string TxCode,
    string Date,
    string Amount,
    decimal KpiContribution,
    string Status,
    string OccurredOn,
    Guid? WorkId = null,
    string? WorkCode = null,
    string? WorkTitle = null);

