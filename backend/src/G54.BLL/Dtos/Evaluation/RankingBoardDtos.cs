using G54.BLL.Dtos.EvaluationPeriod;

namespace G54.BLL.Dtos.Evaluation;

/// <summary>One tier of the board: the configured headcount (null when not configured) and the employees placed in it.</summary>
public sealed record RankingBoardTierDto(
    string TierCode,
    int? Headcount,
    int ActualCount,
    bool IsFilled);

/// <summary>A metric in the selected period and in the compare period, with the change between them (null when either is missing).</summary>
public sealed record RankingBoardDeltaDto(
    decimal? Value,
    decimal? PreviousValue,
    decimal? Change);

/// <summary>
/// One employee of the board. <c>Rank</c> is the official rank (shared on a tie, null when not ranked) and does not follow
/// the screen's sort. <c>ScoreTier</c> is the tier of the score alone, <c>TierCap</c> the strictest mandatory cap,
/// <c>SystemTier</c> the tier after the caps, <c>FinalTier</c> the tier after calibration.
/// </summary>
public sealed record RankingBoardStaffRowDto(
    int? Rank,
    Guid EmployeeId,
    string EmployeeCode,
    string FullName,
    RankingBoardDeltaDto OnTimeSla,
    int OnTimeCompletedCount,
    int CompletedWithDeadlineCount,
    int? AchievedCriteria,
    int? TotalCriteria,
    IReadOnlyList<RankingBoardCriterionDto> Criteria,
    RankingBoardDeltaDto RiskEventCount,
    IReadOnlyList<RankingBoardRiskEventDto> RiskEvents,
    RankingBoardDeltaDto RiskPenalty,
    RankingBoardDeltaDto QuantitativeScore,
    string? SystemTier,
    string? FinalTier,
    string? AdjustmentReason,
    string EvaluationStatus,
    int FocusKpisMet = 0,
    int FocusKpisTotal = 0,
    string? MaxAllowedTier = null,
    IReadOnlyList<RankingBoardCriterionDto>? FocusKpiDetails = null,
    int IncentiveKpiCount = 0,
    bool IsOnPip = false,
    bool IsDepartmentManager = false,
    DateTimeOffset? NumbersPublishedAt = null,
    string? ScoreTier = null,
    string? TierCap = null,
    string? RankExclusionReason = null,
    string? FocusPendingReason = null,
    bool IsCalibrationOutdated = false,
    bool IsStale = false,
    bool IsPublished = false,
    bool IsUnpublishedAtLock = false);

/// <summary>One KPI of the criteria count: its target, its actual value and whether it reached the threshold.</summary>
public sealed record RankingBoardCriterionDto(
    string KpiName,
    decimal? ActualValue,
    decimal TargetValue,
    string Unit,
    bool IsAchieved,
    bool IsIncentiveEligible = false);

/// <summary>A confirmed risk event of the employee in the period.</summary>
public sealed record RankingBoardRiskEventDto(
    string Code,
    string Description,
    string Severity);

public sealed record RankingBoardOverviewDto(
    Guid DepartmentId,
    string DepartmentName,
    Guid PeriodId,
    string PeriodCode,
    string PeriodName,
    Guid? ComparePeriodId,
    string? ComparePeriodCode,
    int RankingLockDay,
    DateOnly RankingLockDate,
    bool IsLocked,
    bool CanSendToDirector,
    bool IsSentToDirector,
    IReadOnlyList<string> SendBlockers,
    IReadOnlyList<RankingBoardTierDto> Tiers,
    IReadOnlyList<RankingBoardStaffRowDto> StaffRows,
    DateTimeOffset GeneratedAt,
    bool IsTeam = false,
    IReadOnlyList<FocusKpiSummaryDto>? FocusKpis = null,
    string PeriodStatus = "OPEN",
    bool IsStaticSnapshot = false,
    DateTimeOffset? NumbersPublishedAt = null,
    bool HasDraftEvaluations = false,
    PeriodTierRatioSetDto? TargetRatios = null,
    decimal DeviationTolerancePercent = 0m,
    PeriodTierRatioSetDto? ActualRatios = null,
    IReadOnlyList<string>? ExceededRatioTiers = null,
    string? DepartmentDeviationReason = null,
    string? BmRejectionReason = null);

public sealed record RankingBoardAdjustmentItemDto(
    Guid EmployeeId,
    string FinalTier,
    string? Reason);

public sealed record SaveRankingBoardRequestDto(
    Guid DepartmentId,
    Guid PeriodId,
    IReadOnlyList<RankingBoardAdjustmentItemDto> Adjustments,
    string? DepartmentDeviationReason = null);

public sealed record AutoAssignRankingBoardRequestDto(
    Guid DepartmentId,
    Guid PeriodId);

public sealed record BulkCalculateRankingBoardRequestDto(
    Guid DepartmentId,
    Guid PeriodId);

public sealed record BulkCalculateResultDto(
    Guid DepartmentId,
    Guid PeriodId,
    int CalculatedCount,
    int SkippedDisputedCount,
    int SkippedFinalCount,
    string Message);

public sealed record PublishDepartmentNumbersRequestDto(
    Guid DepartmentId,
    Guid PeriodId);

public sealed record PublishDepartmentNumbersResultDto(
    Guid DepartmentId,
    Guid PeriodId,
    DateTimeOffset PublishedAt,
    int PublishedCount,
    int AppealWindowDays,
    string Message);

public sealed record RankingBoardSendResultDto(
    Guid DepartmentId,
    Guid PeriodId,
    string Status,
    DateTimeOffset SentAt,
    string Message);

public sealed record RankingBoardExportDto(
    byte[] Content,
    string FileName);

public sealed record RankingCompareMetricDto(
    string Key,
    string Label,
    decimal? Value1,
    decimal? Value2,
    string? Winner,
    decimal? Difference,
    IReadOnlyList<RankingCompareMetricDto> Children);

public sealed record RankingCompareEmployeeDto(
    Guid EmployeeId,
    string EmployeeCode,
    string FullName);

public sealed record RankingCompareDto(
    RankingCompareEmployeeDto Employee1,
    RankingCompareEmployeeDto Employee2,
    IReadOnlyList<RankingCompareMetricDto> Metrics);
