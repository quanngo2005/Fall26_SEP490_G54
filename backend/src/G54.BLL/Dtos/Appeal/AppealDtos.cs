using Microsoft.AspNetCore.Http;

namespace G54.BLL.Dtos.Appeal;

/// <summary>Whose appeals <c>GET /appeals</c> lists, as exposed in the API <c>scope</c> query.</summary>
public static class AppealScopes
{
    public const string Mine = "MINE";
    public const string Team = "TEAM";
}

/// <summary>Supported appeal types for post-cutoff evaluation appeals.</summary>
public static class AppealTypes
{
    public const string Work = "WORK";
    public const string RiskEvent = "RISK_EVENT";
}

/// <summary>Actions DM can take when reviewing an OPEN appeal.</summary>
public static class DmAppealActions
{
    public const string Return = "RETURN";
    public const string Forward = "FORWARD";
}

/// <summary>Decisions QA can take on a RISK_EVENT appeal forwarded by DM.</summary>
public static class QaAppealDecisions
{
    public const string Accept = "ACCEPT";
    public const string Reject = "REJECT";
}

/// <summary>Structured discrepancy codes for instant Work vs Core Banking comparison.</summary>
public static class WorkDiscrepancyCodes
{
    public const string NoCoreTransaction = "NO_CORE_TRANSACTION";
    public const string CustomerCifMismatch = "CUSTOMER_CIF_MISMATCH";
    public const string EmployeeMismatch = "EMPLOYEE_MISMATCH";
    public const string ProductMismatch = "PRODUCT_MISMATCH";
    public const string NotMatched = "NOT_MATCHED";
    public const string InReview = "IN_REVIEW";
}

/// <summary>Multipart form of <c>POST /evaluations/{evaluationId}/appeals</c>.</summary>
public sealed class CreateEvaluationAppealRequestDto
{
    public string? AppealType { get; set; }

    public Guid? WorkId { get; set; }

    public Guid? RiskEventId { get; set; }

    public string? Reason { get; set; }

    public List<IFormFile>? Files { get; set; }
}

/// <summary>Request for <c>POST /appeals/{id}/dm-review</c>.</summary>
public sealed record DmReviewAppealRequestDto
{
    public string? Action { get; init; }

    public string? Note { get; init; }
}

/// <summary>Multipart form for <c>POST /appeals/{id}/qa-decision</c>.</summary>
public sealed class QaDecideAppealRequestDto
{
    public string? Decision { get; set; }

    public string? Note { get; set; }

    public List<IFormFile>? Files { get; set; }
}

/// <summary>Multipart form for <c>POST /appeals/{id}/bm-reject</c>.</summary>
public sealed class BmRejectAppealRequestDto
{
    public string? Note { get; set; }

    public List<IFormFile>? Files { get; set; }
}

/// <summary>Request for <c>POST /appeals/work/submit-to-head-office</c>.</summary>
public sealed record SubmitWorkAppealsToHeadOfficeRequestDto
{
    public Guid? PeriodId { get; init; }

    public IReadOnlyList<Guid>? AppealIds { get; init; }

    public string? Note { get; init; }
}

public sealed record HeadOfficeSyncResultDto(
    int ProcessedCount,
    IReadOnlyList<string> UpdatedWorkCodes,
    IReadOnlyList<Guid> RecalculatedEvaluationIds,
    IReadOnlyList<AppealDetailDto> Appeals);

public sealed record AppealFilterDto
{
    /// <summary>
    /// UPPER_SNAKE status filter (OPEN, UNDER_REVIEW, RETURNED, FORWARDED_TO_BM, FORWARDED_TO_QA, ACCEPTED, REJECTED, WITHDRAWN).
    /// </summary>
    public string? Status { get; init; }

    /// <summary>Optional filter by appeal type: WORK or RISK_EVENT.</summary>
    public string? AppealType { get; init; }

    /// <summary>Only appeals belonging to this evaluation period.</summary>
    public Guid? PeriodId { get; init; }

    /// <summary>Only appeals of employees holding this job position.</summary>
    public Guid? JobPositionId { get; init; }

    /// <summary>
    /// Whose appeals: <c>MINE</c> only the caller's own, <c>TEAM</c> only other employees' within the caller's scope;
    /// empty means both; unknown value is 400.
    /// </summary>
    public string? Scope { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

public sealed record AppealEvidenceDto(
    Guid Id,
    string FileName,
    long? FileSize,
    string? MimeType,
    string PreviewUrl,
    string DownloadUrl,
    bool IsResponseEvidence = false);

/// <summary>Core Banking transaction comparison item for an appealed or eligible work.</summary>
public sealed record AppealTransactionDto(
    string TransactionCode,
    string Status,
    string? Reason,
    string? ImportBatchFileName = null,
    string? ProductCode = null,
    decimal? Amount = null,
    DateOnly? TransactionDate = null,
    string? CoreCustomerCif = null,
    string? CoreEmployeeCode = null);

/// <summary>KPI definition linked to a work's WorkType.</summary>
public sealed record AppealWorkKpiDto(
    Guid KpiDefinitionId,
    string KpiCode,
    string KpiName,
    string Unit,
    bool IsRequired,
    decimal Multiplier);

/// <summary>Eligible work item with instant Core Banking &amp; CIF comparison for employee appeal creation.</summary>
public sealed record EligibleAppealWorkDto(
    Guid WorkId,
    string WorkCode,
    string WorkTitle,
    string WorkStatus,
    string? WorkTypeName,
    string? ProductCode,
    string? CustomerName,
    string? CustomerCif,
    decimal? TargetValue,
    decimal? LatestSubmissionValue,
    bool HasDiscrepancy,
    IReadOnlyList<string> DiscrepancyCodes,
    bool HasOpenAppeal,
    IReadOnlyList<AppealTransactionDto> Transactions,
    IReadOnlyList<AppealWorkKpiDto>? Kpis = null);

/// <summary>Risk event detail snapshot for eligible list and appeal detail.</summary>
public sealed record AppealRiskEventDto(
    Guid RiskEventId,
    string Code,
    string EventType,
    string Severity,
    string Status,
    string Description,
    decimal PenaltyPoints,
    DateTimeOffset OccurredAt,
    DateTimeOffset RecordedAt,
    string RecordedByName,
    string? WorkCode = null,
    bool HasOpenAppeal = false,
    DateTimeOffset? ReversedAt = null,
    string? ReversalReason = null,
    string? WorkTitle = null,
    IReadOnlyList<AppealEvidenceDto>? Evidences = null);

public sealed record AppealListItemDto(
    Guid Id,
    Guid PerformanceEvaluationId,
    Guid EvaluationPeriodId,
    string EvaluationPeriodName,
    string AppealType,
    Guid? WorkId,
    string? WorkCode,
    string? WorkTitle,
    Guid? RiskEventId,
    string? RiskEventCode,
    string? RiskEventType,
    string? RiskEventSeverity,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string Status,
    DateTimeOffset FiledAt,
    DateTimeOffset? ForwardedAt,
    DateTimeOffset? DecidedAt,
    DateTimeOffset? SubmittedToHoAt,
    DateTimeOffset UpdatedAt,
    string? JobPositionTitle = null,
    string? ForwardedByEmployeeName = null,
    string? DmNote = null,
    string? ResolvedByEmployeeName = null,
    string? Note = null,
    bool IsPostLockException = false);

public sealed record AppealDetailDto(
    Guid Id,
    Guid PerformanceEvaluationId,
    Guid EvaluationPeriodId,
    string EvaluationPeriodName,
    string AppealType,
    Guid? WorkId,
    string? WorkCode,
    string? WorkTitle,
    string? WorkStatus,
    string? WorkTypeName,
    string? WorkProductCode,
    string? WorkCustomerName,
    string? WorkCustomerCif,
    decimal? WorkTargetValue,
    Guid? RiskEventId,
    AppealRiskEventDto? RiskEvent,
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string Status,
    DateTimeOffset FiledAt,
    Guid? ForwardedByEmployeeId,
    string? ForwardedByEmployeeName,
    DateTimeOffset? ForwardedAt,
    string? DmNote,
    DateTimeOffset? DecidedAt,
    DateTimeOffset? SubmittedToHoAt,
    DateTimeOffset UpdatedAt,
    string Reason,
    string? Note,
    Guid? ResolvedByEmployeeId,
    string? ResolvedByEmployeeName,
    IReadOnlyList<AppealEvidenceDto> Evidences,
    IReadOnlyList<AppealEvidenceDto> ResponseEvidences,
    IReadOnlyList<AppealTransactionDto> Transactions,
    IReadOnlyList<string> DiscrepancyCodes,
    bool CanDmReview = false,
    bool CanQaDecide = false,
    bool CanBmAct = false,
    IReadOnlyList<AppealWorkKpiDto>? WorkKpis = null,
    bool IsPostLockException = false,
    string? CoreStatus = null);
