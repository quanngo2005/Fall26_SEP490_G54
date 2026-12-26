namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// Year plan (BM sets the year for the branch and each department, then the quarters).
// docs/api/TARGET_ALLOCATION_CONTRACT.md, section "Year plan".
// =========================================================================

/// <summary>
/// One year of a KPI for the branch or one department: quarter lists have 4 items, month lists 12 (null = none).
/// The month lists are empty where only quarters are loaded (employee plan).
/// </summary>
public sealed record YearPlanHistoryDto(
    int Year,
    decimal? Target,
    decimal? Actual,
    IReadOnlyList<decimal?> ActualQuarters,
    IReadOnlyList<decimal?> TargetQuarters)
{
    public IReadOnlyList<decimal?> ActualMonths { get; init; } = [];

    public IReadOnlyList<decimal?> TargetMonths { get; init; } = [];
}

/// <summary>A number of the plan: null when nothing is entered. <c>Source</c> is USER / SUGGESTED / IMPORTED.</summary>
public sealed record YearPlanValueDto(decimal? Value, string? Source);

public sealed record YearPlanDepartmentCellDto(
    Guid DepartmentId,
    bool Eligible,
    int Headcount,
    Guid? DeptYearId,
    YearPlanValueDto Year,
    IReadOnlyList<YearPlanValueDto> Quarters,
    IReadOnlyList<YearPlanHistoryDto> History)
{
    /// <summary>12 month targets (empty values when the quarter has no months yet).</summary>
    public IReadOnlyList<YearPlanValueDto> Months { get; init; } = [];

    /// <summary>This year's targets and actuals by quarter and month.</summary>
    public YearPlanHistoryDto? Progress { get; init; }
}

public sealed record YearPlanKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string AggregationType,
    string Direction,
    string GroupCode,
    string GroupName,
    Guid BranchYearId,
    string Status,
    YearPlanValueDto Year,
    IReadOnlyList<YearPlanValueDto> Quarters,
    IReadOnlyList<YearPlanHistoryDto> History,
    IReadOnlyList<YearPlanDepartmentCellDto> Departments)
{
    /// <summary>12 month targets of the branch (empty values when the quarter has no months yet).</summary>
    public IReadOnlyList<YearPlanValueDto> Months { get; init; } = [];

    /// <summary>This year's branch targets and actuals by quarter and month.</summary>
    public YearPlanHistoryDto? Progress { get; init; }
}

public sealed record YearPlanDepartmentDto(Guid Id, string Code, string Name);

/// <summary><c>GET /target-assignments/year-plan/employees</c>: one row per employee and SUM KPI of a published year.</summary>
public sealed record YearPlanEmployeesDto(int Year, IReadOnlyList<YearPlanEmployeeDto> Rows);

/// <summary>
/// One employee's share of a KPI: the sent target with its 4 quarters and 12 months, the VALID actuals by month (null =
/// none) and what the DM gave on top. An employee without a target is listed when there are actuals.
/// </summary>
public sealed record YearPlanEmployeeDto(
    Guid KpiId,
    Guid DepartmentId,
    Guid EmployeeId,
    string EmployeeName,
    decimal? Target,
    IReadOnlyList<decimal?> TargetQuarters,
    IReadOnlyList<decimal?> TargetMonths,
    IReadOnlyList<decimal?> ActualMonths,
    YearPlanSecondaryDto? Secondary);

/// <summary>A secondary (DM stretch) target of an employee, with its 4 quarters. Never part of the BM's number.</summary>
public sealed record YearPlanSecondaryDto(decimal Year, IReadOnlyList<decimal> Quarters);

/// <summary>An ACTIVE catalogue KPI that is not in the plan yet (picker / "add KPI").</summary>
public sealed record YearPlanCatalogKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string AggregationType,
    string GroupName,
    bool HadPreviousYearTarget);

public sealed record YearPlanDto(
    Guid BranchId,
    string BranchCode,
    int Year,
    bool HasYearPeriod,
    string Status,
    IReadOnlyList<int> HistoryYears,
    IReadOnlyList<YearPlanDepartmentDto> Departments,
    IReadOnlyList<YearPlanKpiDto> Kpis,
    IReadOnlyList<YearPlanCatalogKpiDto> Catalog)
{
    /// <summary>The year, its 4 quarters and its 12 months.</summary>
    public IReadOnlyList<YearPlanPeriodDto> Periods { get; init; } = [];

    /// <summary>Published versions of the year, newest first.</summary>
    public IReadOnlyList<TargetPlanVersionDto> Versions { get; init; } = [];
}

/// <summary>
/// A period of the plan year. <c>Type</c> is YEAR, QUARTER or MONTH and <c>Index</c> 1 (year), 1-4 or 1-12;
/// <c>State</c> is ENDED, CURRENT or UPCOMING against today; <c>Locked</c> when the status is LOCKED or CLOSED.
/// </summary>
public sealed record YearPlanPeriodDto(
    Guid Id,
    string Code,
    string Type,
    int Index,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    string State,
    bool Locked);

/// <summary>A published version of the year plan (<c>target_plan_version</c>).</summary>
public sealed record TargetPlanVersionDto(
    Guid Id,
    int Number,
    string Name,
    string Status,
    string? ReasonType,
    string? Reason,
    DateTimeOffset? AppliedAt,
    string? AppliedByName);

/// <summary>
/// One year of the branch on the plan list (<c>GET /target-assignments/year-plans</c>). Status is DRAFT, ACTIVE or
/// CLOSED; <c>YearDone</c> and <c>QuarterDone</c> count the KPIs whose branch year number / 4 quarters are set.
/// </summary>
public sealed record YearPlanSummaryDto(
    int Year,
    string Status,
    int KpiCount,
    int YearDone,
    int QuarterDone,
    int VersionCount,
    DateTimeOffset? UpdatedAt)
{
    /// <summary>Published versions of the year, newest first (empty while the plan is a draft).</summary>
    public IReadOnlyList<TargetPlanVersionDto> Versions { get; init; } = [];
}

/// <summary>Saved versions of one year: how many and when the latest was saved.</summary>
public sealed record TargetPlanDraftYearSummary(int Year, int Count, DateTimeOffset UpdatedAt);

/// <summary><c>POST /target-assignments/year-plan</c>: creates the DRAFT plan with the picked KPIs.</summary>
public sealed record CreateYearPlanRequest(Guid BranchId, int Year, IReadOnlyList<Guid> KpiIds);

/// <summary><c>PUT /target-assignments/year-plan/kpis</c>: adds / removes KPIs of a DRAFT plan.</summary>
public sealed record UpdateYearPlanKpisRequest(Guid BranchId, int Year, IReadOnlyList<Guid>? Add, IReadOnlyList<Guid>? Remove);

/// <summary>
/// One year number: the branch when <c>DepartmentId</c> is null. A null value clears the cell; the department keeps the KPI.
/// </summary>
public sealed record YearPlanCellInput(Guid KpiId, Guid? DepartmentId, decimal? Value, string? Source);

/// <summary><c>PUT /target-assignments/year-plan/cells</c>.</summary>
public sealed record SaveYearPlanCellsRequest(Guid BranchId, int Year, IReadOnlyList<YearPlanCellInput> Cells);

/// <summary>A KPI given to a department.</summary>
public sealed record YearPlanDepartmentKpiInput(Guid KpiId, Guid DepartmentId);

/// <summary>
/// <c>PUT /target-assignments/year-plan/departments</c>: gives KPIs of a DRAFT plan to departments (with no number yet) or
/// takes them back with their numbers.
/// </summary>
public sealed record UpdateYearPlanDepartmentsRequest(
    Guid BranchId, int Year, IReadOnlyList<YearPlanDepartmentKpiInput>? Add, IReadOnlyList<YearPlanDepartmentKpiInput>? Remove);

/// <summary>
/// One KPI of the catalogue with the branch numbers of the two years before (newest last) for the import template.
/// <c>Target</c> is the number of the plan year when it was imported, never a proposed or typed one.
/// </summary>
public sealed record KpiDictionaryItemDto(
    string Code,
    string Name,
    string GroupName,
    string Unit,
    string? Formula,
    string AggregationType,
    string Direction,
    string? Description,
    bool IsActive,
    IReadOnlyList<KpiDictionaryYearDto> History,
    decimal? Target);

public sealed record KpiDictionaryYearDto(int Year, decimal? Target, decimal? Actual);

/// <summary>Every KPI in use (or retired) with the branch code: the content of the year-target template.</summary>
public sealed record KpiDictionaryDto(string BranchCode, int Year, IReadOnlyList<KpiDictionaryItemDto> Kpis);

/// <summary>
/// One department's quarters of a SUM KPI (4 values, null = empty). The branch quarters are the sum of the
/// department quarters, so they are not sent; a KPI with no department takes its branch quarters (<c>DepartmentId</c> null).
/// </summary>
public sealed record YearPlanQuarterInput(Guid KpiId, Guid? DepartmentId, IReadOnlyList<decimal?> Quarters, IReadOnlyList<string?>? Sources);

/// <summary><c>PUT /target-assignments/year-plan/quarters</c>.</summary>
public sealed record SaveYearPlanQuartersRequest(Guid BranchId, int Year, IReadOnlyList<YearPlanQuarterInput> Rows);

/// <summary>
/// The 3 months of one quarter (1-4) of a SUM KPI for a department, or for the branch when the KPI has no department.
/// All 3 null clears them.
/// </summary>
public sealed record YearPlanMonthInput(Guid KpiId, Guid? DepartmentId, int Quarter, IReadOnlyList<decimal?> Months);

/// <summary><c>PUT /target-assignments/year-plan/months</c>.</summary>
public sealed record SaveYearPlanMonthsRequest(Guid BranchId, int Year, IReadOnlyList<YearPlanMonthInput> Rows);
