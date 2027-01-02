using G54.BLL.Common.Models;
using G54.DAL.Entities;

namespace G54.BLL.Dtos.Campaign;

// =========================================================================
// Campaign Query & Detail DTOs (SCR-CMP-01 & SCR-CMP-02)
// =========================================================================

/// <summary>More filters of the campaign list; <c>From</c>/<c>To</c> keep the campaigns that overlap the range.</summary>
public sealed record CampaignListFilter(Guid? WorkTypeId = null, Guid? DepartmentId = null, DateOnly? From = null, DateOnly? To = null);

public sealed record CampaignWorkTypeOptionDto(Guid Id, string Name);

public sealed record CampaignDepartmentOptionDto(Guid Id, string Name, string Level);

public sealed record CampaignSummaryDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    Guid BusinessObjectiveId,
    string BusinessObjectiveCode,
    string BusinessObjectiveName,
    int ParticipantsCount,
    int WorkTypesCount,
    int GeneratedWorksCount,
    int CompletedWorksCount,
    DateTimeOffset UpdatedAt,
    decimal ProgressPercent = 0m,
    decimal TimeElapsedPercent = 0m,
    decimal PaceGap = 0m,
    string? KpiCode = null,
    string? KpiName = null,
    string? TargetUnit = null,
    decimal? TargetValue = null,
    decimal? ActualValue = null,
    int CustomerTotal = 0,
    int CustomerHandled = 0,
    int CustomerClosed = 0,
    int BlockingIssueCount = 0,
    int WarningIssueCount = 0,
    string? OwnerDepartmentName = null,
    string? OwnerDepartmentLevel = null);

public sealed record CampaignObjectiveDto(
    Guid Id,
    string Code,
    string Name,
    string? Description);

public sealed record CampaignWorkTypeItemDto(
    Guid WorkTypeId,
    string Code,
    string Name,
    string? Process,
    string? ExpectedResult,
    string? RequiredEvidence,
    string? TargetUnit = null);

public sealed record CampaignParticipantItemDto(
    Guid EmployeeId,
    string EmployeeCode,
    string FullName,
    string? JobPositionTitle,
    string? DepartmentName,
    int AssignedTasksCount,
    int CompletedTasksCount);

/// <summary>
/// Cumulative progress at the end of each week. <c>CustomersWithoutHistory</c> were handled before contacts were kept, so
/// no week counts them.
/// </summary>
public sealed record CampaignWeeklyProgressDto(int CustomerTotal, int CustomersWithoutHistory, IReadOnlyList<CampaignWeekDto> Weeks, int CustomerAssigned = 0);

/// <summary><c>Contacts</c> is the number made in the week; <c>Handled</c> and <c>Agreed</c> add up since the start.</summary>
public sealed record CampaignWeekDto(DateOnly From, DateOnly To, int Contacts, int Handled, int Agreed, decimal TimeElapsedPercent, int Reached = 0);

public sealed record CampaignMetricsDto(
    int TotalWorksCount,
    int CompletedWorksCount,
    int InExecutionWorksCount,
    int PendingWorksCount,
    decimal ProgressPercent,
    int CustomerTotal = 0,
    int CustomerUnassigned = 0,
    int CustomerClosed = 0,
    int CustomerHandled = 0,
    int CustomerVerified = 0,
    int CustomerLost = 0,
    decimal TimeElapsedPercent = 0m,
    int DaysLeft = 0,
    int CustomerAssigned = 0,
    int CustomerReached = 0,
    int CustomerWaitingCore = 0);

/// <param name="ActualValue">The part of the campaign's actual value credited to employees of the department.</param>
public sealed record CampaignDepartmentDto(
    Guid DepartmentId, string DepartmentName, int Assigned, int Reached, int Closed, int Confirmed, decimal? ActualValue);

/// <summary>One thing a plan needs before approval; the employee fields are null for an issue of the whole plan.</summary>
public sealed record CampaignApprovalIssueDto(
    string Code,
    bool IsBlocking,
    Guid? EmployeeId = null,
    string? EmployeeName = null,
    string? JobPositionTitle = null);

public sealed record CampaignDetailDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    CampaignObjectiveDto BusinessObjective,
    List<CampaignWorkTypeItemDto> WorkTypes,
    List<CampaignParticipantItemDto> Participants,
    CampaignMetricsDto Metrics,
    bool CanGenerateBatchWork,
    bool CanApprove,
    DateTimeOffset UpdatedAt,
    string? KpiName = null,
    string? TargetUnit = null,
    decimal? TargetValue = null,
    decimal? ActualValue = null,
    IReadOnlyList<CampaignApprovalIssueDto>? ApprovalIssues = null,
    string? OwnerDepartmentName = null,
    string? OwnerDepartmentLevel = null,
    string? CreatedByName = null,
    bool CanManage = false,
    DateTimeOffset? EndedAt = null,
    string? EndReason = null,
    IReadOnlyList<CampaignDepartmentDto>? ByDepartment = null);

public sealed record CampaignOverviewMetricsDto(
    int TotalCampaigns,
    int RunningCampaigns,
    int PlannedCampaigns,
    int CompletedCampaigns,
    int TotalTasksGenerated,
    int TotalCompletedTasks,
    int SlowCampaignCount = 0);

public sealed record CampaignListOverviewDto(
    CampaignOverviewMetricsDto Metrics,
    PagedResult<CampaignSummaryDto> Campaigns,
    bool CanCreate,
    bool CanReview,
    DateOnly BusinessDate,
    int PendingApprovalCount,
    IReadOnlyList<CampaignWorkTypeOptionDto> WorkTypeOptions,
    IReadOnlyList<CampaignDepartmentOptionDto> DepartmentOptions);

// =========================================================================
// Campaign Command DTOs
// =========================================================================

public sealed record CreateCampaignRequestDto(
    Guid BusinessObjectiveId,
    string Name,
    string? Description,
    DateOnly StartDate,
    DateOnly EndDate,
    List<Guid>? WorkTypeIds = null,
    List<Guid>? ParticipantEmployeeIds = null,
    decimal? TargetValue = null);

public sealed record UpdateCampaignRequestDto(
    string Name,
    string? Description,
    DateOnly StartDate,
    DateOnly EndDate,
    List<Guid>? WorkTypeIds = null,
    List<Guid>? ParticipantEmployeeIds = null,
    decimal? TargetValue = null);

public sealed record CampaignDecisionRequestDto(
    string Decision,
    string? Note = null);

public sealed record CampaignDecisionResultDto(
    Guid CampaignId,
    string Status,
    DateTimeOffset DecidedAt,
    string Message);

/// <summary>Body of <c>POST /campaigns/{id}/cancel</c> (§5.7): a reason is required and stored in the audit log.</summary>
public sealed record CancelCampaignRequestDto(string Reason);

// =========================================================================
// Batch Work Generator DTOs (SCR-CMP-01 - UC24 / UC71)
// =========================================================================

public sealed record BatchLeadItemDto(
    string? CustomerCode,
    string? CustomerName,
    string? Note);

public sealed record BatchWorkGeneratorRequestDto(
    Guid WorkTypeId,
    string LeadPoolSource,
    string AllocationRule,
    int TotalLeadsCount,
    string? WorkTitleTemplate = null,
    decimal? EstimatedHours = 1.0m,
    DateOnly? PlannedStartDate = null,
    DateOnly? PlannedEndDate = null,
    string? Priority = "MEDIUM",
    List<Guid>? TargetEmployeeIds = null,
    List<BatchLeadItemDto>? Leads = null,
    decimal? TargetValue = null);

public sealed record BatchWorkGenerateResultDto(
    Guid CampaignId,
    string CampaignCode,
    int TotalGenerated,
    int ParticipantCount,
    decimal TasksPerParticipantAverage,
    List<string> GeneratedTaskCodes,
    string LeadPoolSource,
    DateTimeOffset GeneratedAt,
    string Message);
