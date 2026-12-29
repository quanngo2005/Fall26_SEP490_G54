namespace G54.DAL.Entities;

public static class WorkTransactionStatus
{
    public const string InReview = "IN_REVIEW";
    public const string Matched = "MATCHED";
    public const string NotMatched = "NOT_MATCHED";
}

public static class WorkTransactionReason
{
    /// <summary>The assignee declared the code was typed by mistake: it keeps its row but leaves reconciliation, counts and KPI, and others may use the code.</summary>
    public const string EnteredByMistake = "ENTERED_BY_MISTAKE";
}

public static class KpiValueSource
{
    public const string Count = "COUNT";
    public const string Amount = "AMOUNT";
}

public sealed class WorkTransaction
{
    public Guid Id { get; set; }
    public Guid WorkId { get; set; }

    /// <summary>The submission this code supports, closed with it when Core confirms every code. Null until a result is submitted.</summary>
    public Guid? SubmissionId { get; set; }
    public string TransactionCode { get; set; } = null!;
    public string Status { get; set; } = WorkTransactionStatus.InReview;
    public string? Reason { get; set; }
    public Guid? ImportedTransactionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Work Work { get; set; } = null!;
    public ImportedTransaction? ImportedTransaction { get; set; }
}
