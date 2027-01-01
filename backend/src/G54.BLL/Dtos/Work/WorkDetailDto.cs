using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Dtos.Work;

public sealed record WorkDetailDto(
    Guid Id,
    string Code,
    string Title,
    string? Description,
    Guid? WorkTypeId,
    string? WorkTypeName,
    Guid? BusinessCampaignId,
    string? BusinessCampaignName,
    Guid AssigneeEmployeeId,
    string? AssigneeEmployeeName,
    string? AssigneeEmployeeCode,
    string Priority,
    string Status,
    DateOnly? PlannedStartDate,
    DateOnly? PlannedEndDate,
    decimal? EstimatedHours,
    DateTimeOffset UpdatedAt,
    string? CustomerName = null,
    string? CustomerCif = null,
    DateTimeOffset? AssignedAt = null,
    Guid? AssignedByEmployeeId = null,
    string? AssignedByName = null,
    string? AssignedByPositionTitle = null,
    IReadOnlyList<WorkChecklistItemDto>? ChecklistItems = null,
    int? ProgressPercent = null,
    IReadOnlyList<WorkKpiDto>? RelatedKpis = null,
    bool CanEditPlan = false,
    bool CanUpdateChecklist = false,
    WorkKpiStatusDto? Kpi = null,
    DateOnly? EffectiveDeadline = null,
    string? Outcome = null,
    DateTimeOffset? CompletedAt = null,
    bool CanClose = false,
    bool CanReopen = false,
    string? CreationSource = null,
    DateTimeOffset? ExclusionConfirmedAt = null,
    string? CustomerPhone = null,
    string? NextStepType = null,
    DateTimeOffset? NextStepAt = null,
    Guid? UndoableContactId = null,
    DateTimeOffset? UndoUntil = null,
    string? BusinessCampaignCode = null,
    WorkClosingDto? Closing = null,
    DateOnly? CoreDataThrough = null,
    IReadOnlyList<WorkDetailTransactionDto>? Transactions = null,
    IReadOnlyList<WorkRiskEventDto>? RiskEvents = null);

/// <summary>Who ended the work, when and why.</summary>
public sealed record WorkClosingDto(string? ByName, DateTimeOffset At, string? Reason);

/// <param name="TransactionDate">The day in the Core file; null until the code matches.</param>
/// <param name="CoreWorkTypeName">What Core recorded instead, for a code of another product.</param>
public sealed record WorkDetailTransactionDto(
    Guid Id, string TransactionCode, string Status, string? Reason, DateOnly? TransactionDate, decimal? Amount, string? CoreWorkTypeName);

/// <param name="PenaltyPoints">Points taken off; null while the event is not confirmed.</param>
public sealed record WorkRiskEventDto(
    Guid Id, string Code, string EventType, string Description, string Severity, string Status, DateTimeOffset OccurredAt, decimal? PenaltyPoints);
