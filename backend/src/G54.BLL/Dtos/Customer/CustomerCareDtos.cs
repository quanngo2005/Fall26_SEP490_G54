using G54.BLL.Common.Models;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Dtos.Work;

namespace G54.BLL.Dtos.Customer;

/// <summary><c>GET /my-customers</c> query (docs/api/CUSTOMER_CARE_CONTRACT.md §4.1).</summary>
public sealed class CustomerCareFilterDto
{
    /// <summary>One of <c>CustomerCareViews</c>; empty means <c>TODAY</c>.</summary>
    public string? View { get; set; }

    /// <summary>Case-insensitive contains on the customer name, CIF or phone.</summary>
    public string? Search { get; set; }

    public Guid? CampaignId { get; set; }

    /// <summary>Cannot be combined with <see cref="CampaignId"/>.</summary>
    public bool OutsideCampaigns { get; set; }

    /// <summary>One of <c>CustomerGroups</c>, the group of the customer in <see cref="CampaignId"/>.</summary>
    public string? Group { get; set; }

    /// <summary>Only customers without a CIF, or whose CIF was opened in the current quarter.</summary>
    public bool NewOnly { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 10;
}

/// <param name="Counts">By view, with every filter except the view.</param>
/// <param name="Sources">Without any filter.</param>
/// <param name="Campaign">Only when the list is filtered by one campaign.</param>
public sealed record CustomerCareListDto(
    PagedResult<CustomerCareDto> Page,
    IReadOnlyDictionary<string, int> Counts,
    CustomerSourcesDto Sources,
    CustomerCareCampaignDto? Campaign);

public record CustomerCareDto(
    Guid Id,
    string? Name,
    string? Cif,
    string? Phone,
    bool IsNew,
    CustomerLastContactDto? LastContact,
    WorkContactNextStepDto? NextStep,
    IReadOnlyList<CustomerCareReasonDto> Reasons,
    IReadOnlyList<CustomerInvitationDto> Invitations,
    IReadOnlyList<CustomerOpenWorkDto> OpenWorks,
    IReadOnlyList<string> UsedServices);

/// <param name="Result">The result that matters most when the contact was about several invitations.</param>
/// <param name="Note">Null for a contact of another employee.</param>
public sealed record CustomerLastContactDto(DateTimeOffset At, string? Channel, string? Result, string? Note);

public sealed record CustomerCareReasonDto(string Code, int Days);

public sealed record CustomerInvitationDto(
    Guid CampaignCustomerId,
    Guid CampaignId,
    string CampaignCode,
    string CampaignName,
    Guid? WorkTypeId,
    string? WorkTypeName,
    string ContactStatus,
    string Group,
    DateOnly EndDate);

/// <param name="WorkId">Null for a work the caller may not read.</param>
public sealed record CustomerOpenWorkDto(Guid? WorkId, string? WorkTypeName, string Status, DateOnly? PlannedEndDate, string AssigneeName);

public sealed record CustomerSourcesDto(IReadOnlyList<CustomerSourceCampaignDto> Campaigns, int Outside);

public sealed record CustomerSourceCampaignDto(Guid CampaignId, string Code, string Name, bool Ended, int Count);

/// <param name="DaysLeft">Negative once the end date has passed.</param>
public sealed record CustomerCareCampaignDto(
    Guid CampaignId,
    string Code,
    string Name,
    bool Ended,
    int DaysLeft,
    IReadOnlyList<CampaignCustomerStatusCountDto> ByGroup,
    int CoreConfirmed);

/// <summary><c>GET /customers/{id}</c>: a row of the list, with who looks after the customer.</summary>
public sealed record CustomerDetailDto : CustomerCareDto
{
    public CustomerDetailDto(CustomerCareDto care)
        : base(care)
    {
    }

    /// <summary>Null while nobody looks after the customer.</summary>
    public CustomerOwnerDto? Owner { get; init; }

    public required CustomerSourcesDto Sources { get; init; }

    /// <summary>The caller may record a contact: the customer is theirs.</summary>
    public bool CanContact { get; init; }
}

public sealed record CustomerOwnerDto(Guid EmployeeId, string Name);

/// <param name="Kind"><c>CONTACT | WORK_CREATED | RESULT_SUBMITTED</c>; the fields that do not apply to it are null.</param>
/// <param name="Note">Null for a contact of another employee.</param>
public sealed record CustomerTimelineItemDto(
    DateTimeOffset At,
    string Kind,
    string EmployeeName,
    string? Channel = null,
    IReadOnlyList<CustomerTimelineResultDto>? Results = null,
    string? Note = null,
    WorkContactNextStepDto? NextStep = null,
    string? WorkTypeName = null);

/// <param name="CampaignCode">Null for the services in use, outside any campaign.</param>
public sealed record CustomerTimelineResultDto(string Result, string? CampaignCode);

/// <summary><c>GET /customers/{id}/contact-form</c> (§4.3).</summary>
/// <param name="NextStep">A plan that is not due yet; saving without a new one keeps it.</param>
/// <param name="HasUsedServices">The contact may also be about the services in use.</param>
/// <param name="WorkTypes">The services the caller may add.</param>
/// <param name="OpenWorks">The caller's own; agreeing to the same service joins the open work.</param>
public sealed record CustomerContactFormDto(
    Guid CustomerId,
    string? Name,
    string? Cif,
    string? Phone,
    IReadOnlyList<CustomerTimelineItemDto> RecentContacts,
    WorkContactNextStepDto? NextStep,
    IReadOnlyList<CustomerContactFormInvitationDto> Invitations,
    bool HasUsedServices,
    IReadOnlyList<CustomerContactFormWorkTypeDto> WorkTypes,
    IReadOnlyList<CustomerContactFormWorkDto> OpenWorks);

/// <param name="Note">What the campaign list said about the customer.</param>
public sealed record CustomerContactFormInvitationDto(CustomerInvitationDto Invitation, string? Note, IReadOnlyList<CustomerContactFormOptionDto> Options);

/// <param name="LockReason">Null when the result may be recorded through the channel.</param>
public sealed record CustomerContactFormOptionDto(string Channel, string Result, string? LockReason);

public sealed record CustomerContactFormWorkTypeDto(Guid Id, string Code, string Name);

public sealed record CustomerContactFormWorkDto(Guid WorkId, Guid WorkTypeId, string WorkTypeName, DateOnly? PlannedEndDate);

/// <summary><c>POST /customers/lookup</c> body: the CIF, or the phone when there is no CIF.</summary>
public sealed record CustomerLookupDto(string? Cif, string? Phone);

/// <param name="OwnerName">Null when nobody looks after the customer, or somebody of another branch does.</param>
public sealed record CustomerLookupResultDto(bool Exists, string? OwnerName, bool IsMine);
