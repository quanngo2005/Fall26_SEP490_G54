using G54.BLL.Common.Models;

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
    IReadOnlyList<string>? OtherCampaigns = null);

public sealed record CampaignCustomerStatusCountDto(string Status, int Count);

public sealed record CampaignCustomerAssigneeSummaryDto(
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    int Assigned,
    int Handled,
    int Closed);

public sealed record CampaignCustomerSummaryDto(
    int Total,
    int Unassigned,
    IReadOnlyList<CampaignCustomerStatusCountDto> ByStatus,
    IReadOnlyList<CampaignCustomerStatusCountDto> ByLostReason,
    IReadOnlyList<CampaignCustomerAssigneeSummaryDto> ByAssignee,
    IReadOnlyList<CampaignCustomerStatusCountDto>? ByGroup = null,
    int WaitingCore = 0,
    int CoreConfirmed = 0);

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
    IReadOnlyList<Guid>? EmployeeIds);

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
