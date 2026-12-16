namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// Year plan versions (BM edits a published plan through a new version).
// docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan: new version, edit, impact, apply".
// =========================================================================

/// <summary><c>POST /target-assignments/year-plan/versions</c>.</summary>
public sealed record CreateTargetPlanVersionRequest(Guid BranchId, int Year, string? Name);

/// <summary>One number of a version: <c>Applied</c> is the value in effect, <c>Editable</c> false for a closed period.</summary>
public sealed record TargetPlanVersionValueDto(decimal? Value, decimal? Applied, bool Editable);

/// <summary>The branch (<c>DepartmentId</c> null) or one department: year, 4 quarters, 12 months.</summary>
public sealed record TargetPlanVersionRowDto(
    Guid? DepartmentId,
    TargetPlanVersionValueDto Year,
    IReadOnlyList<TargetPlanVersionValueDto> Quarters,
    IReadOnlyList<TargetPlanVersionValueDto> Months);

public sealed record TargetPlanVersionKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string AggregationType,
    TargetPlanVersionRowDto Branch,
    IReadOnlyList<TargetPlanVersionRowDto> Departments);

/// <summary>
/// A department of the version: <c>Changed</c> when any of its numbers differs from the version in effect;
/// <c>Status</c> is UNCHANGED, WAITING_DM (its employees hold targets, the DM must confirm) or CONFIRMED.
/// </summary>
public sealed record TargetPlanVersionDepartmentDto(Guid DepartmentId, string Name, bool Changed, bool HasEmployeeTargets, string Status);

public sealed record TargetPlanVersionDetailDto(
    Guid Id,
    int Number,
    string Name,
    string Status,
    string? Reason,
    Guid BranchId,
    int Year,
    IReadOnlyList<YearPlanPeriodDto> Periods,
    IReadOnlyList<TargetPlanVersionKpiDto> Kpis,
    IReadOnlyList<TargetPlanVersionDepartmentDto> Departments)
{
    /// <summary>A branch-year row of the plan, for the "remind the manager" call (<c>POST /{branchYearId}/departments/{id}/remind</c>).</summary>
    public Guid? BranchYearId { get; init; }
}

/// <summary>One edited number: the branch when <c>DepartmentId</c> is null; <c>PeriodType</c> YEAR, QUARTER or MONTH.</summary>
public sealed record TargetPlanVersionCellInput(Guid KpiId, Guid? DepartmentId, string PeriodType, int Index, decimal Value);

/// <summary><c>PUT /target-assignments/year-plan/versions/{id}/cells</c>.</summary>
public sealed record SaveTargetPlanVersionCellsRequest(IReadOnlyList<TargetPlanVersionCellInput> Cells);

/// <summary><c>POST /target-assignments/year-plan/versions/{id}/apply</c>.</summary>
public sealed record ApplyTargetPlanVersionRequest(string? Reason);

/// <summary>A changed number of the version: the branch when <c>DepartmentId</c> is null.</summary>
public sealed record TargetPlanVersionChangeDto(
    Guid KpiId,
    string KpiCode,
    string Unit,
    Guid? DepartmentId,
    string DepartmentName,
    string PeriodCode,
    decimal OldValue,
    decimal NewValue);

/// <summary>
/// The estimated effect on one employee's target of a changed department period: the new value splits the
/// department's new number in proportion to the employees' current ones. <c>Actual</c> is what was achieved so far.
/// </summary>
public sealed record TargetPlanVersionEmployeeImpactDto(
    Guid EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    Guid DepartmentId,
    Guid KpiId,
    string KpiCode,
    string PeriodCode,
    decimal OldValue,
    decimal NewValue,
    decimal Actual,
    decimal? OldPercent,
    decimal? NewPercent,
    bool BelowActual);

/// <summary><c>GET /target-assignments/year-plan/versions/{id}/impact</c>.</summary>
public sealed record TargetPlanVersionImpactDto(
    IReadOnlyList<TargetPlanVersionChangeDto> Departments,
    IReadOnlyList<TargetPlanVersionEmployeeImpactDto> Employees);
