using System;
using System.Collections.Generic;

namespace G54.DAL.Entities;

public partial class BusinessCampaign
{
    public Guid Id { get; set; }

    public Guid BusinessObjectiveId { get; set; }

    public Guid? ParentCampaignId { get; set; }

    public string Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string? Description { get; set; }

    public DateOnly StartDate { get; set; }

    public DateOnly EndDate { get; set; }

    /// <summary>The result the whole campaign should reach, in the unit of its KPI; null until it is set.</summary>
    public decimal? TargetValue { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public BusinessCampaignStatus Status { get; set; }

    /// <summary>The employee who created the campaign; null for legacy rows. Receives the end-date reminder.</summary>
    public Guid? CreatedBy { get; set; }

    public Guid? OwnerDepartmentId { get; set; }

    public virtual Department? OwnerDepartment { get; set; }

    public virtual Employee? CreatedByEmployee { get; set; }

    public virtual BusinessObjective BusinessObjective { get; set; } = null!;

    public virtual ICollection<CampaignCustomer> CampaignCustomers { get; set; } = new List<CampaignCustomer>();

    public virtual ICollection<CampaignWorkType> CampaignWorkTypes { get; set; } = new List<CampaignWorkType>();

    public virtual ICollection<BusinessCampaign> InverseParentCampaign { get; set; } = new List<BusinessCampaign>();

    public virtual BusinessCampaign? ParentCampaign { get; set; }

    public virtual ICollection<Participant> Participants { get; set; } = new List<Participant>();

    public virtual ICollection<Work> Works { get; set; } = new List<Work>();
}
