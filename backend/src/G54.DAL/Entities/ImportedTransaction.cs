namespace G54.DAL.Entities;

/// <summary>Why a Core row waits for a person instead of being credited (docs/api/WORK_LIFECYCLE_CONTRACT.md §4).</summary>
public static class TransactionReviewReason
{
    public const string LockedPeriod = "LOCKED_PERIOD";
    public const string FinalEvaluation = "FINAL_EVALUATION";
    public const string WorkClosed = "WORK_CLOSED";
    public const string EmployeeMismatch = "EMPLOYEE_MISMATCH";
}

public static class TransactionReviewStatus
{
    public const string Waiting = "WAITING";
    public const string Credited = "CREDITED";
    public const string Dismissed = "DISMISSED";
}

public sealed class ImportedTransaction
{
    public Guid Id { get; set; }
    public Guid ImportBatchId { get; set; }
    public string TransactionCode { get; set; } = null!;
    public string? CustomerCode { get; set; }
    public Guid EmployeeId { get; set; }
    public string ProductCode { get; set; } = null!;
    public DateOnly TransactionDate { get; set; }
    public decimal Amount { get; set; }
    public decimal? Denominator { get; set; }
    public string? ReferEmployeeCode { get; set; }

    /// <summary><see cref="TransactionReviewReason"/>; null when the row never needed a review.</summary>
    public string? ReviewReason { get; set; }

    /// <summary><see cref="TransactionReviewStatus"/>; set exactly when <see cref="ReviewReason"/> is.</summary>
    public string? ReviewStatus { get; set; }

    /// <summary>The employee who resolved the review; null when the cause went away and the reconcile credited the row itself.</summary>
    public Guid? ResolvedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ResolutionNote { get; set; }

    public ImportBatch ImportBatch { get; set; } = null!;
    public Employee Employee { get; set; } = null!;
    public Employee? ResolvedByNavigation { get; set; }
}
