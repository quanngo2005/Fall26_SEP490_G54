namespace G54.BLL.Dtos.TransactionConflict;

// docs/api/LEDGER_ADJUSTMENT_CONTRACT.md, section "Transaction conflicts"
public sealed record TransactionConflictFilterDto
{
    /// <summary>OPEN (default) or RESOLVED.</summary>
    public string? Status { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 20;
}

public sealed record ResolveTransactionConflictDto(string? Note);

public sealed record ConflictEmployeeDto(Guid Id, string Code, string FullName);

public sealed record ConflictSideDto(decimal Amount, DateOnly Date, ConflictEmployeeDto Employee);

/// <summary>One credited line of the recorded result, what <c>POST /verified-results/{id}/adjustments</c> works on.</summary>
public sealed record ConflictKpiDto(Guid KpiDefinitionId, string KpiCode, Guid EmployeeId, decimal Value);

/// <param name="Adjusted">The recorded result has already been changed through a ledger adjustment.</param>
public sealed record TransactionConflictDto(
    Guid Id,
    string TransactionCode,
    string Status,
    ConflictSideDto Incoming,
    ConflictSideDto Recorded,
    Guid VerifiedResultId,
    bool Adjusted,
    IReadOnlyList<ConflictKpiDto> RecordedKpis,
    DateTimeOffset CreatedAt,
    string? ResolvedByName,
    DateTimeOffset? ResolvedAt,
    string? ResolutionNote);
