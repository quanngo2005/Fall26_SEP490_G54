namespace G54.BLL.Dtos.TransactionReview;

// docs/api/WORK_LIFECYCLE_CONTRACT.md §4
public sealed record TransactionReviewFilterDto
{
    /// <summary>WAITING (default), CREDITED or DISMISSED.</summary>
    public string? Status { get; init; }

    public string? Reason { get; init; }

    public Guid? DepartmentId { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

/// <param name="Action">CREDIT or DISMISS.</param>
/// <param name="EmployeeId">Who gets the KPI; required for CREDIT.</param>
public sealed record ResolveTransactionReviewDto(string? Action, Guid? EmployeeId, string? Note);

public sealed record ReviewEmployeeDto(Guid Id, string Code, string FullName);

public sealed record ReviewWorkDto(Guid Id, string Code, ReviewEmployeeDto Assignee);

public sealed record ReviewPeriodDto(Guid Id, string Name, string Status);

public sealed record TransactionReviewDto(
    Guid ImportedTransactionId,
    string TransactionCode,
    DateOnly TransactionDate,
    decimal Amount,
    string ProductCode,
    string? CustomerCif,
    ReviewEmployeeDto CoreEmployee,
    ReviewWorkDto? Work,
    ReviewPeriodDto? OriginalPeriod,
    string ReviewReason,
    string ReviewStatus,
    bool CanCredit,
    string? ResolvedByName,
    DateTimeOffset? ResolvedAt,
    string? ResolutionNote);
