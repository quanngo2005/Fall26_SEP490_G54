using G54.BLL.Common.Models;
using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Dtos.CampaignCustomer;

// =========================================================================
// Campaign customers - manager side (docs/api/CAMPAIGN_CONTRACT.md §5)
// =========================================================================

public sealed record CampaignCustomerDto(
    Guid Id,
    string? CustomerCif,
    string CustomerName,
    string? Phone,
    string? Note,
    Guid? AssigneeEmployeeId,
    string? AssigneeEmployeeName,
    string ContactStatus,
    bool? CallAnswered,
    int MissedCallCount,
    DateTimeOffset? AppointmentAt,
    DateTimeOffset? MetAt,
    Guid? ClosedWorkTypeId,
    string? ClosedWorkTypeName,
    string? LostReason,
    string? LostNote,
    Guid? WorkId,
    string? WorkStatus,
    DateTimeOffset UpdatedAt,
    bool CanReopen = false,
    string? NextStepType = null,
    DateTimeOffset? NextStepAt = null,
    string? Group = null,
    IReadOnlyList<string>? OtherCampaigns = null,
    DateTimeOffset? LastContactAt = null,
    string? WorkCode = null,
    WorkKpiStatusDto? WorkKpi = null,
    Guid? PendingSubmissionId = null,
    bool CanReassign = false,
    string? ReassignBlock = null);

public sealed record CampaignCustomerStatusCountDto(string Status, int Count);

public sealed record CampaignCustomerAssigneeSummaryDto(
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    int Assigned,
    int Handled,
    int Closed,
    Guid? DepartmentId = null,
    string? DepartmentName = null,
    int Reached = 0,
    int Confirmed = 0,
    int AppointmentLate = 0,
    int Unattended = 0);

/// <summary>Counted with every filter of the list except the status and the group.</summary>
public sealed record CampaignCustomerFilteredDto(int Total, IReadOnlyList<CampaignCustomerStatusCountDto> ByGroup);

public sealed record CampaignCustomerSummaryDto(
    int Total,
    int Unassigned,
    IReadOnlyList<CampaignCustomerStatusCountDto> ByStatus,
    IReadOnlyList<CampaignCustomerStatusCountDto> ByLostReason,
    IReadOnlyList<CampaignCustomerAssigneeSummaryDto> ByAssignee,
    IReadOnlyList<CampaignCustomerStatusCountDto>? ByGroup = null,
    int WaitingCore = 0,
    int CoreConfirmed = 0,
    CampaignCustomerFilteredDto? Filtered = null);

public sealed record CampaignCustomerListResultDto(
    PagedResult<CampaignCustomerDto> Page,
    CampaignCustomerSummaryDto Summary);

public sealed record CampaignCustomerAllocationCountDto(
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    int Count);

public sealed record AllocateCampaignCustomersResultDto(
    int AssignedCount,
    IReadOnlyList<CampaignCustomerAllocationCountDto> ByEmployee);

// ---- requests ----------------------------------------------------------------------------------------------

public sealed record AllocateCampaignCustomersRequestDto(
    string? Rule,
    IReadOnlyList<Guid>? EmployeeIds,
    IReadOnlyList<Guid>? CustomerIds = null,
    IReadOnlyList<CampaignCustomerAssignmentDto>? Assignments = null);

/// <summary>A customer given to a chosen person instead of by the rule.</summary>
public sealed record CampaignCustomerAssignmentDto(Guid CustomerId, Guid EmployeeId);

/// <param name="Inviting">Customers neither agreed nor lost, in every running campaign.</param>
public sealed record CampaignReceiverDto(Guid EmployeeId, string EmployeeCode, string EmployeeName, int Inviting, bool CanReceive);

public sealed record ReassignCampaignCustomerRequestDto(Guid EmployeeId);

// =========================================================================
// Campaign customers - employee side (docs/api/CAMPAIGN_CONTRACT.md §5, "My campaigns")
// =========================================================================

public sealed record MyCampaignSummaryDto(
    Guid CampaignId,
    string CampaignCode,
    string CampaignName,
    string Status,
    DateOnly StartDate,
    DateOnly EndDate,
    int TotalAssigned,
    int Handled,
    int Closed,
    IReadOnlyList<CampaignCustomerStatusCountDto> ByStatus,
    IReadOnlyList<CampaignCustomerStatusCountDto>? ByGroup = null,
    int WaitingCore = 0,
    int CoreConfirmed = 0);

public sealed record UpdateCampaignCustomerContactRequestDto(
    string Status,
    bool? CallAnswered,
    DateTimeOffset? AppointmentAt,
    DateTimeOffset? MetAt,
    IReadOnlyList<string>? TransactionCodes = null,
    string? Note = null,
    string? LostReason = null,
    string? CustomerCif = null,
    IReadOnlyList<Guid>? MistakenTransactionIds = null);

public sealed record ReopenCampaignCustomerRequestDto(string? ReasonCode, string? Reason);
