namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// DM re-split of a BM version waiting for the managers (PENDING_DM).
// docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: re-split a BM version".
// =========================================================================

/// <summary>
/// <c>GET /target-assignments/employee-plan/revision</c>: the BM version waiting for this department, its changed
/// numbers and the employees' changed quarters to re-split.
/// </summary>
public sealed record EmployeeRevisionDto(
    Guid VersionId,
    int Number,
    string Name,
    string? Reason,
    string Status,
    DateTimeOffset? ConfirmedAt,
    int DepartmentCount,
    int ConfirmedCount,
    IReadOnlyList<TargetPlanVersionChangeDto> Changes,
    IReadOnlyList<EmployeeRevisionKpiDto> Kpis)
{
    public string? ReasonType { get; init; }

    public TargetPlanVersionDocumentDto? Document { get; init; }
}

/// <summary>
/// A KPI with changed quarters and the department's year before and after; every employee list is in the order of
/// <c>Quarters</c>. The employees of a SUM or BALANCE KPI add up to the department's number, those of another one each keep
/// to its level.
/// </summary>
public sealed record EmployeeRevisionKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string AggregationType,
    string Direction,
    decimal OldYear,
    decimal NewYear,
    IReadOnlyList<EmployeeRevisionQuarterDto> Quarters,
    IReadOnlyList<EmployeeRevisionEmployeeDto> Employees)
{
    /// <summary>The department gets the KPI with this version: nobody has a number of it yet.</summary>
    public bool IsNew { get; init; }

    public string GroupName { get; init; } = string.Empty;
}

/// <summary>A changed quarter of the department: the number in effect and the BM's new one.</summary>
public sealed record EmployeeRevisionQuarterDto(Guid PeriodId, string Code, int Index, decimal OldValue, decimal NewValue);

/// <summary>
/// One employee: the year in effect and the one an average or ratio gets with the version (that of a KPI that is shared
/// out follows from the numbers given), then by quarter the target in effect, VALID actuals to date, the suggestion (new department number split in proportion
/// to the targets in effect, largest remainder; an average or ratio follows the department's level) and the numbers the
/// manager confirmed (null before).
/// </summary>
public sealed record EmployeeRevisionEmployeeDto(
    Guid EmployeeId,
    string Code,
    string Name,
    decimal Year,
    decimal NewYear,
    IReadOnlyList<decimal> Current,
    IReadOnlyList<decimal?> Achieved,
    IReadOnlyList<decimal> Suggested,
    IReadOnlyList<decimal>? Confirmed);

/// <summary>The new targets of one employee for the changed quarters, in the order of the KPI's <c>Quarters</c>.</summary>
public sealed record EmployeeRevisionRowInput(Guid KpiId, Guid EmployeeId, IReadOnlyList<decimal> Values);

/// <summary><c>PUT /target-assignments/employee-plan/revision</c>: confirm (or confirm again) the re-split.</summary>
public sealed record ConfirmEmployeeRevisionRequest(Guid DepartmentId, Guid VersionId, IReadOnlyList<EmployeeRevisionRowInput> Rows);

/// <summary>The BM version waiting for the department, on the year list.</summary>
public sealed record EmployeePlanRevisionSummaryDto(Guid VersionId, int Number, string Name, string? ReasonType, string? Reason, string Status);
