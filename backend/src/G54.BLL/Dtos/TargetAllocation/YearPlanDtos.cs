namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// Year plan (BM sets the year for the branch and each department, then the quarters).
// docs/api/TARGET_ALLOCATION_CONTRACT.md, section "Year plan".
// =========================================================================

/// <summary>One past year of a KPI for the branch or one department; quarter lists have 4 items (null = none).</summary>
public sealed record YearPlanHistoryDto(
    int Year,
    decimal? Target,
    decimal? Actual,
    IReadOnlyList<decimal?> ActualQuarters,
    IReadOnlyList<decimal?> TargetQuarters);

/// <summary>A number of the plan: null when nothing is entered. <c>Source</c> is USER / SUGGESTED / IMPORTED.</summary>
public sealed record YearPlanValueDto(decimal? Value, string? Source);

public sealed record YearPlanDepartmentCellDto(
    Guid DepartmentId,
    bool Eligible,
    int Headcount,
    Guid? DeptYearId,
    YearPlanValueDto Year,
    IReadOnlyList<YearPlanValueDto> Quarters,
    IReadOnlyList<YearPlanHistoryDto> History);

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
    IReadOnlyList<YearPlanDepartmentCellDto> Departments);

public sealed record YearPlanDepartmentDto(Guid Id, string Code, string Name);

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
    IReadOnlyList<YearPlanCatalogKpiDto> Catalog);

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
    DateTimeOffset? UpdatedAt);

/// <summary>Saved versions of one year: how many and when the latest was saved.</summary>
public sealed record TargetPlanDraftYearSummary(int Year, int Count, DateTimeOffset UpdatedAt);

/// <summary><c>POST /target-assignments/year-plan</c>: creates the DRAFT plan with the picked KPIs.</summary>
public sealed record CreateYearPlanRequest(Guid BranchId, int Year, IReadOnlyList<Guid> KpiIds);

/// <summary><c>PUT /target-assignments/year-plan/kpis</c>: adds / removes KPIs of a DRAFT plan.</summary>
public sealed record UpdateYearPlanKpisRequest(Guid BranchId, int Year, IReadOnlyList<Guid>? Add, IReadOnlyList<Guid>? Remove);

/// <summary>One year number: the branch when <c>DepartmentId</c> is null. A null value clears the cell.</summary>
public sealed record YearPlanCellInput(Guid KpiId, Guid? DepartmentId, decimal? Value, string? Source);

/// <summary><c>PUT /target-assignments/year-plan/cells</c>.</summary>
public sealed record SaveYearPlanCellsRequest(Guid BranchId, int Year, IReadOnlyList<YearPlanCellInput> Cells);

/// <summary>
/// One department's quarters of a SUM KPI (4 values, null = empty). The branch quarters are the sum of the
/// department quarters, so they are not sent; a KPI with no department takes its branch quarters (<c>DepartmentId</c> null).
/// </summary>
public sealed record YearPlanQuarterInput(Guid KpiId, Guid? DepartmentId, IReadOnlyList<decimal?> Quarters, IReadOnlyList<string?>? Sources);

/// <summary><c>PUT /target-assignments/year-plan/quarters</c>.</summary>
public sealed record SaveYearPlanQuartersRequest(Guid BranchId, int Year, IReadOnlyList<YearPlanQuarterInput> Rows);
