using System.ComponentModel.DataAnnotations;
using G54.BLL.Dtos.Work;

namespace G54.BLL.Dtos.Customer;

/// <summary><c>POST /customers/{id}/contacts</c> body (docs/api/CUSTOMER_CARE_CONTRACT.md §4.4).</summary>
public sealed record RecordCustomerContactDto
{
    /// <summary><c>CALL | MESSAGE | MEETING</c>.</summary>
    [Required(ErrorMessage = "Kênh liên hệ là bắt buộc.")]
    public string? Channel { get; init; }

    [StringLength(500, ErrorMessage = "Ghi chú không được vượt quá 500 ký tự.")]
    public string? Note { get; init; }

    /// <summary>One line per invitation the contact was about.</summary>
    [Required(ErrorMessage = "Kết quả liên hệ là bắt buộc.")]
    public IReadOnlyList<CustomerContactResultDto>? Results { get; init; }

    /// <summary>One line per service the customer agreed to or asked for.</summary>
    public IReadOnlyList<CustomerContactWorkDto>? Works { get; init; }

    /// <summary>Null keeps a plan that is not due yet.</summary>
    public WorkContactNextStepDto? NextStep { get; init; }

    public string? CustomerCif { get; init; }
}

/// <summary>A null <c>CampaignCustomerId</c> is the services in use, outside any invitation.</summary>
public sealed record CustomerContactResultDto(Guid? CampaignCustomerId, string? Result, string? LostReason = null);

/// <summary>Exactly one of the two ids: the invitation the customer agreed to, or the work type of another service.</summary>
public sealed record CustomerContactWorkDto(Guid? CampaignCustomerId, Guid? WorkTypeId, DateOnly? DueDate);

/// <summary><c>PUT /customers/{id}/next-step</c> body (§4.6).</summary>
public sealed record SetCustomerNextStepDto(string? Type, DateTimeOffset? At = null, IReadOnlyList<Guid>? CampaignCustomerIds = null);

/// <summary>
/// The customer after a contact was recorded or taken back. <c>CustomerId</c> differs from the requested one when the CIF
/// that was entered belongs to a customer already on record.
/// </summary>
public sealed record CustomerContactDto(
    Guid CustomerId,
    Guid ContactId,
    DateTimeOffset? UndoUntil,
    IReadOnlyList<CustomerInvitationStatusDto> Invitations,
    IReadOnlyList<CustomerContactCreatedWorkDto> Works,
    WorkContactNextStepDto? NextStep);

public sealed record CustomerInvitationStatusDto(Guid CampaignCustomerId, string ContactStatus);

/// <summary><c>Created</c> is false for an open work the contact was joined to.</summary>
public sealed record CustomerContactCreatedWorkDto(Guid WorkId, string Code, string WorkTypeName, DateOnly? DueDate, bool Created);

public sealed record CustomerNextStepDto(Guid CustomerId, WorkContactNextStepDto? NextStep, IReadOnlyList<CustomerInvitationStatusDto> Invitations);
