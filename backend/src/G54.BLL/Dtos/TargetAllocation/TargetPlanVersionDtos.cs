using G54.DAL.Entities;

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
/// <c>Status</c> is UNCHANGED, WAITING_DM (its manager must confirm) or CONFIRMED.
/// </summary>
public sealed record TargetPlanVersionDepartmentDto(Guid DepartmentId, string Name, bool Changed, bool HasEmployeeTargets, string Status);

/// <summary>The issued document behind a version, every part optional; the file is read from <c>.../{id}/document</c>.</summary>
public sealed record TargetPlanVersionDocumentDto(string? Number, DateOnly? Date, string? FileName, long? FileSize)
{
    /// <summary>Null when nothing was given.</summary>
    public static TargetPlanVersionDocumentDto? Of(TargetPlanVersion version) =>
        version is { DocumentNumber: null, DocumentDate: null, DocumentFileName: null }
            ? null
            : new TargetPlanVersionDocumentDto(version.DocumentNumber, version.DocumentDate, version.DocumentFileName, version.DocumentFileSize);
}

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

    /// <summary>BRANCH, DEPARTMENTS or PERIODS: what the numbers change (null without a change).</summary>
    public string? Kind { get; init; }

    /// <summary>The reasons that can be given for this <see cref="Kind"/>.</summary>
    public IReadOnlyList<string> Reasons { get; init; } = [];

    public string? ReasonType { get; init; }

    public TargetPlanVersionDocumentDto? Document { get; init; }
}

/// <summary>
/// One edited number: the branch when <c>DepartmentId</c> is null; <c>PeriodType</c> YEAR, QUARTER or MONTH. Null empties a
/// quarter (or the year) of who gets the KPI with this version.
/// </summary>
public sealed record TargetPlanVersionCellInput(Guid KpiId, Guid? DepartmentId, string PeriodType, int Index, decimal? Value);

/// <summary>A KPI of the branch (<c>DepartmentId</c> null) or of one department.</summary>
public sealed record TargetPlanVersionKpiInput(Guid KpiId, Guid? DepartmentId);

/// <summary>
/// <c>PUT /target-assignments/year-plan/versions/{id}/kpis</c>: gives KPIs to the branch or a department (the branch gets it
/// too), or takes back what this version gave.
/// </summary>
public sealed record SaveTargetPlanVersionKpisRequest(
    IReadOnlyList<TargetPlanVersionKpiInput>? Add, IReadOnlyList<TargetPlanVersionKpiInput>? Remove);

/// <summary><c>PUT /target-assignments/year-plan/versions/{id}/cells</c>.</summary>
public sealed record SaveTargetPlanVersionCellsRequest(IReadOnlyList<TargetPlanVersionCellInput> Cells);

/// <summary><c>POST /target-assignments/year-plan/versions/{id}/apply</c>.</summary>
public sealed record ApplyTargetPlanVersionRequest(string? ReasonType, string? Reason, string? DocumentNumber = null, DateOnly? DocumentDate = null);

/// <summary>A changed number of the version: the branch when <c>DepartmentId</c> is null.</summary>
public sealed record TargetPlanVersionChangeDto(
    Guid KpiId,
    string KpiCode,
    string Unit,
    Guid? DepartmentId,
    string DepartmentName,
    string PeriodCode,
    decimal OldValue,
    decimal NewValue)
{
    /// <summary>Nothing is in effect: the KPI, the department or the quarter comes with this version (<c>OldValue</c> is 0).</summary>
    public bool IsNew { get; init; }

    public string KpiName { get; init; } = string.Empty;

    public string GroupName { get; init; } = string.Empty;
}

/// <summary>
/// The estimated effect on one employee's target of a changed department period: the new value splits the
/// department's new number in proportion to the employees' current ones (an average or ratio follows the department's
/// level). <c>Actual</c> is what was achieved so far, 0 for an average or ratio.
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
