namespace G54.BLL.Dtos.TransactionImport;

// docs/api/TRANSACTION_IMPORT_CONTRACT.md
public sealed record ImportRowErrorDto(int Row, string Field, string Code, string Message);

public sealed record ImportBatchDto(
    Guid Id,
    string FileName,
    string Status,
    int TotalRows,
    int ImportedRows,
    int DuplicateRows,
    int ErrorRows,
    List<ImportRowErrorDto>? Errors,
    DateTimeOffset ImportedAt,
    Guid ImportedBy,
    ReconcileSummaryDto? Reconcile = null)
{
    /// <summary>Day the source confirmed the data complete through; null when not confirmed or when the batch has row errors.</summary>
    public DateOnly? DataCompleteThrough { get; init; }

    /// <summary>Imported rows of this file kept for the review queue instead of being credited; only in the import response.</summary>
    public int? ReviewRows { get; init; }

    /// <summary>The unit, with everything below it, the confirmation speaks for.</summary>
    public Guid? CoveredDepartmentId { get; init; }
}

/// <summary>What the importer confirms with the file: all rows of the unit up to and including the day are in BPMS after it.</summary>
public sealed record ImportCoverageDto(DateOnly DataCompleteThrough, Guid DepartmentId);

/// <summary>How the work transaction codes found in a batch ended up after the automatic reconcile (UC87).</summary>
public sealed record ReconcileSummaryDto(int Matched, int NotMatched, int InReview);

public sealed record ImportedTransactionDto(
    Guid Id,
    string TransactionCode,
    string EmployeeCode,
    string ProductCode,
    DateOnly TransactionDate,
    decimal Amount,
    decimal? Denominator,
    string? ReferEmployeeCode,
    string? CustomerCode = null);
