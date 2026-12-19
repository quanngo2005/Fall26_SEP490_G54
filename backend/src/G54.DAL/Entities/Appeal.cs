using System;
using System.Collections.Generic;

namespace G54.DAL.Entities;

public static class AppealTargetTypes
{
    public const string Work = "WORK";
    public const string RiskEvent = "RISK_EVENT";
}

public partial class Appeal
{
    public Guid Id { get; set; }

    public Guid EmployeeId { get; set; }

    public Guid PerformanceEvaluationId { get; set; }

    public string AppealType { get; set; } = AppealTargetTypes.Work;

    public Guid? WorkId { get; set; }

    public Guid? RiskEventId { get; set; }

    public Guid? ForwardedBy { get; set; }

    public DateTimeOffset? ForwardedAt { get; set; }

    public string? DmNote { get; set; }

    public Guid? ResolvedBy { get; set; }

    public DateTimeOffset? SubmittedToHoAt { get; set; }

    public string Reason { get; set; } = null!;

    public DateTimeOffset FiledAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public AppealStatus Status { get; set; }

    public virtual Employee Employee { get; set; } = null!;

    public virtual ICollection<Evidence> Evidences { get; set; } = new List<Evidence>();

    public virtual Employee? ForwardedByNavigation { get; set; }

    public virtual Employee? ResolvedByNavigation { get; set; }

    public virtual PerformanceEvaluation PerformanceEvaluation { get; set; } = null!;

    public virtual Work? Work { get; set; }

    public virtual RiskEvent? RiskEvent { get; set; }
}
