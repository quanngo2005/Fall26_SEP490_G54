using System;
using System.Collections.Generic;

namespace G54.DAL.Entities;

public partial class ResultSubmission
{
    public Guid Id { get; set; }

    public Guid WorkId { get; set; }

    public Guid SubmitterEmployeeId { get; set; }

    public int SubmissionNo { get; set; }

    public string? Comment { get; set; }

    public DateTimeOffset SubmittedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public SubmissionStatus Status { get; set; }

    /// <summary>When the period that owned this submission was locked while still SUBMITTED/UNDER_REVIEW, the next
    /// open period of the same type that it was carried over to (BR carry-over); <c>null</c> when not carried over.</summary>
    public Guid? CarriedOverToPeriodId { get; set; }

    /// <summary>KPI-CALC F2 (P3R-01): business date of the evidenced event. Required before an approval writes Actual;
    /// the submission itself may be saved without it. Never replaced by the approval date.</summary>
    public DateOnly? EvidenceDate { get; set; }

    /// <summary>KPI-CALC F4 (P3D-04): source transaction code declared with a manual result, normalized
    /// (trim + upper invariant) into the same code space as Core Banking imports.</summary>
    public string? TransactionCode { get; set; }

    /// <summary>KPI-CALC F4 (P3D-05): amount declared with <see cref="TransactionCode"/>, compared with the other channel.</summary>
    public decimal? TransactionAmount { get; set; }

    public virtual EvaluationPeriod? CarriedOverToPeriod { get; set; }

    public virtual ICollection<Evidence> Evidences { get; set; } = new List<Evidence>();

    public virtual Employee SubmitterEmployee { get; set; } = null!;

    public virtual ICollection<Verification> Verifications { get; set; } = new List<Verification>();

    public virtual Work Work { get; set; } = null!;
}
