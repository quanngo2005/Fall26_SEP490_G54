namespace G54.BLL.Dtos.WorkTransaction;

// docs/api/WORK_TRANSACTION_CONTRACT.md
public sealed record AddWorkTransactionsRequestDto(List<string>? TransactionCodes, string? CustomerCif = null);

public sealed record CorrectCustomerCifRequestDto(string? CustomerCif, string? Reason);

public sealed record WorkTransactionDto(Guid Id, string TransactionCode, string Status, string? Reason, DateTimeOffset UpdatedAt);

public sealed record WorkTransactionsDto(Guid WorkId, string WorkStatus, List<WorkTransactionDto> Items, WorkKpiStatusDto Kpi);

/// <summary>Whether Core Banking has confirmed the KPI of a work. Derived when read (docs/api/WORK_LIFECYCLE_CONTRACT.md §2).</summary>
public sealed record WorkKpiStatusDto(string Status, int MatchedCount, int TotalCount, string? Reason);
