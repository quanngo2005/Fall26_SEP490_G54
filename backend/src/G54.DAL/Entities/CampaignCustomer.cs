using System;

namespace G54.DAL.Entities;

public partial class CampaignCustomer : IBaseEntity
{
    public Guid Id { get; set; }

    public Guid BusinessCampaignId { get; set; }

    /// <summary>Null until the customer is closed when it was imported by phone number only.</summary>
    public string? CustomerCif { get; set; }

    public string CustomerName { get; set; } = null!;

    public string? Phone { get; set; }

    public string? Note { get; set; }

    public Guid? AssigneeEmployeeId { get; set; }

    public DateTimeOffset? AssignedAt { get; set; }

    public CampaignContactStatus ContactStatus { get; set; }

    public bool? CallAnswered { get; set; }

    public int MissedCallCount { get; set; }

    public DateTimeOffset? AppointmentAt { get; set; }

    public DateTimeOffset? MetAt { get; set; }

    /// <summary>The plan for this invitation, one of <see cref="ContactNextStep"/>; set together with <see cref="NextStepAt"/>.</summary>
    public string? NextStepType { get; set; }

    public DateTimeOffset? NextStepAt { get; set; }

    public Guid? ClosedWorkTypeId { get; set; }

    public string? LostReason { get; set; }

    public string? LostNote { get; set; }

    public Guid? WorkId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    /// <summary>KPI-CALC F6: shared Customer of this Lead's CIF; null until linked (transition, CA-approved).</summary>
    public Guid? CustomerId { get; set; }

    public virtual Customer? Customer { get; set; }

    public virtual BusinessCampaign BusinessCampaign { get; set; } = null!;

    public virtual Employee? AssigneeEmployee { get; set; }

    public virtual WorkType? ClosedWorkType { get; set; }

    public virtual Work? Work { get; set; }
}
