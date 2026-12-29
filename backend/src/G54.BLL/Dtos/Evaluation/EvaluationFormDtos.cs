namespace G54.BLL.Dtos.Evaluation;

public sealed record EvaluationEmployeeDto(
    Guid Id,
    string EmployeeCode,
    string FullName,
    string DepartmentName,
    Guid DepartmentId,
    string JobPositionTitle,
    Guid JobPositionId);

public sealed record EvaluationPeriodDto(
    Guid Id,
    string Code,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string PeriodType,
    string Status);

public sealed record EvaluationProfileSummaryDto(
    Guid Id,
    string Code,
    string Name,
    int Version);

/// <summary>
/// One KPI leaf of a group. WeightPercent is its share of the root group: its weight among its siblings multiplied
/// by the weights of its parent groups, so the active leaves of a group add up to 100; AppliedWeightPercent is the share the
/// score used once the N/A KPIs left theirs. ScoreStatus is SCORED, NOT_APPLICABLE, NO_SAMPLE, MISSING_TARGET,
/// MISSING_SOURCE or PARTIAL; the last three hold the total back. Null on snapshots taken before the status existed.
/// </summary>
public sealed record EvaluationKpiItemDto(
    Guid KpiDefinitionId,
    string KpiCode,
    string KpiName,
    string Unit,
    decimal WeightPercent,
    decimal? TargetValue,
    decimal? ActualValue,
    decimal? AchievementPercent,
    decimal? ComponentScore,
    bool IsBaselineMet = false,
    bool IsIncentiveEligible = false,
    decimal? CapPoints = null,
    decimal? BaselinePoints = null,
    decimal? WeightedActualPoints = null,
    decimal? PreviousComponentScore = null,
    string? ScoreStatus = null,
    decimal? AppliedWeightPercent = null);

/// <summary>
/// Why the total score is held back (P5D-04). Code is MISSING_TARGET, MISSING_SOURCE or PARTIAL for one KPI, or one of the
/// group codes below, for which KpiCode and KpiName are null.
/// </summary>
public sealed record ScoreBlockerDto(string Code, string GroupName, string? KpiCode, string? KpiName)
{
    /// <summary>A group with a positive weight whose KPIs are all validly N/A.</summary>
    public const string GroupNotApplicable = "GROUP_NOT_APPLICABLE";

    /// <summary>A group without an active KPI that has not been scored.</summary>
    public const string GroupNotScored = "GROUP_NOT_SCORED";
}

/// <summary>
/// A root group of the evaluation profile tree. EvaluationProfileItemId is the tree node and the key of its
/// qualitative score; GroupCode is the code of the catalog KPI group of its KPIs. GroupScore is null only when the
/// calculator has no score for the group (it scores every root group, so not in practice).
/// </summary>
public sealed record EvaluationCriterionGroupDto(
    Guid EvaluationProfileItemId,
    string GroupCode,
    string GroupName,
    decimal WeightPercent,
    decimal? GroupScore,
    List<EvaluationKpiItemDto> KpiItems,
    decimal? QualitativeScore = null,
    string? QualitativeNotes = null,
    bool IsQualitative = false);

public sealed record EvaluationRiskEventDto(
    Guid Id,
    string Code,
    string EventType,
    string Description,
    string Severity,
    decimal PenaltyPoints,
    DateTimeOffset OccurredAt);

public sealed record EvaluationCalculationSummaryDto(
    decimal? BusinessScore,
    decimal? ServiceQualityScore,
    decimal? OperationsScore,
    decimal TotalRiskPenalty,
    decimal? TotalScore,
    decimal? WeightedScore,
    IReadOnlyList<ScoreBlockerDto>? Blockers = null);

public sealed record PerformanceEvaluationStateDto(
    Guid? Id,
    decimal? TotalScore,
    string Status,
    Guid? ReviewerEmployeeId,
    string? ReviewerName,
    DateTimeOffset? CalculatedAt,
    DateTimeOffset? ApprovedAt,
    string? Comment,
    string? CoachingPlan,
    bool CoachingRequired,
    decimal? GeneralQualitativeScore = null,
    string? FinalTierCode = null);

public sealed record PreviousPeriodSummaryDto(
    string PeriodCode,
    decimal TotalScore,
    string? Tier,
    decimal? ScoreDifference);

public sealed record EvaluationCriteriaSummaryDto(
    int AchievedCount,
    int NearCount,
    int BelowCount,
    int TotalCount,
    decimal? AchievedRatePercent);

public sealed record EvaluationSlaSummaryDto(
    int OnTimeCompletedCount,
    int OverdueCount,
    int InProgressCount,
    decimal? OnTimeRatePercent,
    int CompletedWithDeadlineCount = 0,
    int PendingCount = 0,
    int LegacyExcludedCount = 0);

public sealed record EvaluationFormSettingsDto(
    int MaxCommentLength,
    decimal KpiMetThresholdPercent,
    decimal KpiNearThresholdPercent);

public sealed record EvaluationFormDto(
    EvaluationEmployeeDto Employee,
    EvaluationPeriodDto Period,
    EvaluationProfileSummaryDto Profile,
    List<EvaluationCriterionGroupDto> CriteriaGroups,
    List<EvaluationRiskEventDto> RiskEvents,
    EvaluationCalculationSummaryDto Summary,
    PerformanceEvaluationStateDto CurrentEvaluation,
    bool CanEdit,
    bool CanComplete,
    int PendingSubmissionCount,
    int OpenAppealCount,
    bool HasOpenDispute,
    PreviousPeriodSummaryDto? PreviousPeriod,
    EvaluationCriteriaSummaryDto? CriteriaSummary = null,
    EvaluationSlaSummaryDto? SlaSummary = null,
    EvaluationFormSettingsDto? FormSettings = null,
    EvaluationPeriodOptionDto? ComparePeriod = null,
    IReadOnlyList<EvaluationPeriodOptionDto>? CompareOptions = null);

public sealed record QualitativeScoreInputDto(
    Guid EvaluationProfileItemId,
    decimal Score,
    string? Notes = null);

public sealed record SubmitEvaluationRequestDto(
    Guid EmployeeId,
    Guid PeriodId,
    string? Comment = null,
    string? CoachingPlan = null,
    bool CoachingRequired = false,
    List<QualitativeScoreInputDto>? QualitativeScores = null,
    bool IsDraft = false,
    decimal? GeneralQualitativeScore = null);

public sealed record EvaluationResultDto(
    Guid EvaluationId,
    Guid EmployeeId,
    Guid PeriodId,
    decimal? TotalScore,
    string Status,
    string? ProposedTier,
    DateTimeOffset? CalculatedAt,
    string Message);

public sealed record EvaluationPeriodOptionDto(
    Guid Id,
    string Code,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string PeriodType,
    string Status,
    bool IsActive);

public sealed record DepartmentEmployeeEvaluationSummaryDto(
    Guid EmployeeId,
    string EmployeeCode,
    string FullName,
    string JobPositionTitle,
    Guid JobPositionId,
    Guid DepartmentId,
    string DepartmentName,
    Guid? EvaluationId,
    decimal? TotalScore,
    string EvaluationStatus,
    string? ProposedTier,
    DateTimeOffset? CalculatedAt,
    decimal? QuantitativeScore,
    decimal? QualitativeScore,
    bool HasOpenDispute,
    int PendingSubmissionCount,
    bool CanEvaluate,
    DateTimeOffset? UpdatedAt,
    decimal? QuantitativeScoreChange,
    IReadOnlyList<string>? ProposedTierExplanation = null);

public sealed record EvaluationFormExportDto(
    byte[] Content,
    string FileName);
