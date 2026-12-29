namespace G54.BLL.Dtos.DataImport;

public sealed record ImportSummaryDto(int TotalRows, int Valid, int Invalid, int Create, int Update);

public sealed record ImportErrorDto(string Column, string Code, string Message);

/// <summary><c>Action</c> is <c>CREATE</c>, <c>UPDATE</c> or <c>INVALID</c>.</summary>
public sealed record ImportPreviewRowDto(
    int RowNumber, string Action, Dictionary<string, string?> Data, IReadOnlyList<ImportErrorDto> Errors,
    IReadOnlyList<ImportErrorDto>? Warnings = null)
{
    /// <summary>Set when an employee row names another department than the current one.</summary>
    public ImportTransferDto? Transfer { get; init; }
}

/// <summary>
/// A department change of an employee row: it takes effect on <c>EffectiveFrom</c>. <c>KpiCount</c> KPIs still have targets
/// in the old department from that day on, for its manager (<c>ManagerName</c>, null when it has none) to hand over.
/// </summary>
public sealed record ImportTransferDto(string FromDepartment, string ToDepartment, DateOnly EffectiveFrom, int KpiCount, string? ManagerName);

public sealed record ImportPreviewDto(string FileName, ImportSummaryDto Summary, IReadOnlyList<ImportPreviewRowDto> Rows);

public sealed record ImportNewAccountDto(string EmployeeCode, string Username, string TemporaryPassword);

public sealed record ImportSkippedRowDto(int RowNumber, IReadOnlyList<ImportErrorDto> Errors);

/// <summary>KPI-CALC CA-06: a written row that still needs attention.</summary>
public sealed record ImportRowWarningsDto(int RowNumber, IReadOnlyList<ImportErrorDto> Warnings);

public sealed record ImportCommitResultDto(
    int Created,
    int Updated,
    int Skipped,
    IReadOnlyList<ImportNewAccountDto> NewAccounts,
    IReadOnlyList<ImportSkippedRowDto> Errors,
    IReadOnlyList<ImportRowWarningsDto>? Warnings = null);
