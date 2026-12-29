using System;
using System.Collections.Generic;

namespace G54.DAL.Entities;

/// <summary>Why a submission was returned (docs/api/WORK_LIFECYCLE_CONTRACT.md §7).</summary>
public static class ResubmitReason
{
    public const string EmployeeError = "EMPLOYEE_ERROR";
    public const string CustomerRequest = "CUSTOMER_REQUEST";
}

public partial class Verification
{
    public Guid Id { get; set; }

    public Guid ResultSubmissionId { get; set; }

    public Guid VerifierEmployeeId { get; set; }

    public int RoundNo { get; set; }

    public string? Comment { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>Last Vietnam day to resubmit after a return.</summary>
    public DateOnly? ResubmitDeadline { get; set; }

    /// <summary>Why the submission was returned; null on rows written before this column and by older clients.</summary>
    public string? ReasonCategory { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public VerificationDecision Decision { get; set; }

    public virtual ResultSubmission ResultSubmission { get; set; } = null!;

    public virtual VerifiedWorkResult? VerifiedWorkResult { get; set; }

    public virtual Employee VerifierEmployee { get; set; } = null!;
}
