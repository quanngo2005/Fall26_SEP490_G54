namespace G54.DAL.Entities;

/// <summary>Values of <see cref="WorkActivity.Channel"/> (varchar with <c>ck_work_activity_channel</c>).</summary>
public static class ContactChannel
{
    public const string Call = "CALL";
    public const string Message = "MESSAGE";
    public const string Meeting = "MEETING";
}

/// <summary>Values of <see cref="WorkActivity.ContactResult"/> (varchar with <c>ck_work_activity_contact_result</c>).</summary>
public static class ContactResult
{
    public const string NoAnswer = "NO_ANSWER";
    public const string Talked = "TALKED";
    public const string Agreed = "AGREED";
    public const string Lost = "LOST";

    // Only for a customer's services in use, never for an invitation.
    public const string WantsMore = "WANTS_MORE";
    public const string NeedsSupport = "NEEDS_SUPPORT";
    public const string Complaint = "COMPLAINT";
}

/// <summary>Values of <see cref="Work.NextStepType"/> (varchar with <c>ck_work_next_step</c>).</summary>
public static class ContactNextStep
{
    public const string CallBack = "CALL_BACK";
    public const string Appointment = "APPOINTMENT";
    public const string SendDocuments = "SEND_DOCUMENTS";
}

/// <summary>One contact with a customer (CUSTOMER_CARE_CONTRACT.md §2.2), whatever number of invitations it was about.</summary>
public sealed class CustomerContact
{
    public Guid Id { get; set; }

    public Guid CustomerId { get; set; }

    public Guid EmployeeId { get; set; }

    /// <summary>One of <see cref="ContactChannel"/>; null only for contacts reported before the channel was asked for.</summary>
    public string? Channel { get; set; }

    public string? Note { get; set; }

    public string? NextStepType { get; set; }

    public DateTimeOffset? NextStepAt { get; set; }

    public DateTimeOffset ContactedAt { get; set; }

    public DateTimeOffset? UndoneAt { get; set; }

    /// <summary>What the contact changed, as it was before; null for contacts that cannot be taken back.</summary>
    public string? UndoState { get; set; }

    public Customer Customer { get; set; } = null!;

    public Employee Employee { get; set; } = null!;

    public ICollection<CustomerContactResult> Results { get; set; } = [];
}

/// <summary>What one contact gave for one invitation, or for the services in use when <see cref="CampaignCustomerId"/> is null.</summary>
public sealed class CustomerContactResult
{
    public Guid Id { get; set; }

    public Guid ContactId { get; set; }

    public Guid? CampaignCustomerId { get; set; }

    /// <summary>One of <see cref="ContactResult"/>.</summary>
    public string Result { get; set; } = null!;

    public string? LostReason { get; set; }

    public CustomerContact Contact { get; set; } = null!;

    public CampaignCustomer? CampaignCustomer { get; set; }
}
