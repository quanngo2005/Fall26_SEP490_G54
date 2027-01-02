using System;
using System.Collections.Generic;

namespace G54.DAL.Entities;

public partial class Work : IBaseEntity
{
    public Guid Id { get; set; }

    public Guid? WorkTypeId { get; set; }

    public Guid? BusinessCampaignId { get; set; }

    public Guid AssigneeEmployeeId { get; set; }

    public Guid? ParentWorkId { get; set; }

    public Guid CreatedBy { get; set; }

    public string Code { get; set; } = null!;

    public string Title { get; set; } = null!;

    public string? Description { get; set; }

    public decimal? EstimatedHours { get; set; }

    public DateOnly? PlannedStartDate { get; set; }

    public DateOnly? PlannedEndDate { get; set; }

    /// <summary>
    /// Expected result of this work in the unit of the work type's KPI (accounts, VND billion, ...); null when no
    /// target was set. Set when work is generated in batch from a campaign.
    /// </summary>
    public decimal? TargetValue { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>When the work was assigned (created); rows that predate the column were backfilled from <see cref="UpdatedAt"/>.</summary>
    public DateTimeOffset AssignedAt { get; set; }

    /// <summary>The customer the work is for (SCR-WRK-03); free text and optional.</summary>
    public string? CustomerName { get; set; }

    /// <summary>The customer's CIF code, as typed by whoever assigned the work.</summary>
    public string? CustomerCif { get; set; }

    /// <summary>How the work was closed, one of <see cref="WorkOutcome"/>; null while open or for works closed before the outcome existed.</summary>
    public string? Outcome { get; set; }

    /// <summary>When the result was achieved, which decides the period a work counts for.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Who the work came from, one of <see cref="WorkCreationSource"/>; null for older works.</summary>
    public string? CreationSource { get; set; }

    /// <summary>The manager who agreed that this stopped work does not count against its assignee's on-time rate.</summary>
    public Guid? ExclusionConfirmedBy { get; set; }

    public DateTimeOffset? ExclusionConfirmedAt { get; set; }

    /// <summary>The shared customer of <c>CustomerCif</c>; null while no customer with that CIF is on record.</summary>
    public Guid? CustomerId { get; set; }

    public string? CustomerPhone { get; set; }

    /// <summary>What the assignee plans to do next with the customer, one of <see cref="ContactNextStep"/>; set together with <see cref="NextStepAt"/>.</summary>
    public string? NextStepType { get; set; }

    public DateTimeOffset? NextStepAt { get; set; }

    /// <summary>The <see cref="CustomerContact"/> this work was created from; taking that contact back closes the work.</summary>
    public Guid? SourceContactId { get; set; }

    public WorkPriority Priority { get; set; }
    public WorkStatus Status { get; set; }

    public virtual Employee AssigneeEmployee { get; set; } = null!;

    public virtual BusinessCampaign? BusinessCampaign { get; set; }

    public virtual Employee CreatedByNavigation { get; set; } = null!;

    public virtual ICollection<WorkChecklistItem> ChecklistItems { get; set; } = new List<WorkChecklistItem>();

    public virtual ICollection<WorkActivity> Activities { get; set; } = new List<WorkActivity>();

    public virtual ICollection<Work> InverseParentWork { get; set; } = new List<Work>();

    public virtual Work? ParentWork { get; set; }

    public virtual ICollection<ResultSubmission> ResultSubmissions { get; set; } = new List<ResultSubmission>();

    public virtual ICollection<TaskHandover> TaskHandovers { get; set; } = new List<TaskHandover>();

    public virtual WorkType? WorkType { get; set; }
}
