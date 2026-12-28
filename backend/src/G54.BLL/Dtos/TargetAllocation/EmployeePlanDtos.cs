namespace G54.BLL.Dtos.TargetAllocation;

// Employee plan of a department (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan").

/// <summary>One year of the department in <c>GET /target-assignments/employee-plans</c>.</summary>
public sealed record EmployeePlanSummaryDto(
    int Year,
    string DepartmentStatus,
    string Status,
    Guid? AnchorDeptYearId,
    int KpiCount,
    int YearDone,
    int QuarterDone,
    int VersionCount,
    bool DepartmentChanged,
    DateTimeOffset? UpdatedAt)
{
    /// <summary>A BM version waiting for this department to re-split and confirm, null when none.</summary>
    public EmployeePlanRevisionSummaryDto? Revision { get; init; }
}

public sealed record EmployeePlanEmployeeDto(Guid Id, string Code, string Name, string? JobPositionName, string? AckStatus);

/// <summary>
/// The department's own numbers for a KPI (a quarter before it got the KPI is null), and the BM's previous value when it was
/// changed after publishing.
/// </summary>
public sealed record EmployeePlanDepartmentDto(
    decimal Year,
    IReadOnlyList<decimal?> Quarters,
    decimal? PreviousValue,
    DateTimeOffset? ChangedAt);

public sealed record EmployeePlanCellDto(
    Guid EmployeeId,
    YearPlanValueDto Year,
    IReadOnlyList<YearPlanValueDto> Quarters,
    IReadOnlyList<YearPlanHistoryDto> History)
{
    /// <summary>The DM stretch target on top of the primary one (SUM KPIs), null when none.</summary>
    public EmployeePlanSecondaryDto? Secondary { get; init; }

    /// <summary>False for someone who left or no longer works on the KPI: their numbers stay as they are.</summary>
    public bool Responsible { get; init; } = true;
}

/// <summary>A secondary (stretch) target of one employee: the year and its 4 quarters.</summary>
public sealed record EmployeePlanSecondaryDto(decimal Year, IReadOnlyList<decimal?> Quarters);

public sealed record EmployeePlanKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string AggregationType,
    string Direction,
    string GroupCode,
    string GroupName,
    Guid DeptYearId,
    string DepartmentStatus,
    string Status,
    EmployeePlanDepartmentDto Department,
    IReadOnlyList<YearPlanHistoryDto> History,
    IReadOnlyList<EmployeePlanCellDto> Employees);

public sealed record EmployeePlanDto(
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    int Year,
    string DepartmentStatus,
    string Status,
    Guid? AnchorDeptYearId,
    IReadOnlyList<int> HistoryYears,
    IReadOnlyList<EmployeePlanEmployeeDto> Employees,
    IReadOnlyList<EmployeePlanKpiDto> Kpis);

/// <summary>One employee year number; <c>Value</c> null deletes the employee's year and quarters.</summary>
public sealed record EmployeePlanCellInput(Guid KpiId, Guid EmployeeId, decimal? Value, string? Source);

public sealed record SaveEmployeePlanCellsRequest(Guid DepartmentId, int Year, IReadOnlyList<EmployeePlanCellInput> Cells);

/// <summary>The 4 quarters of one employee for a SUM KPI; a null quarter is removed.</summary>
public sealed record EmployeePlanQuarterInput(Guid KpiId, Guid EmployeeId, IReadOnlyList<decimal?> Quarters, IReadOnlyList<string?>? Sources);

public sealed record SaveEmployeePlanQuartersRequest(Guid DepartmentId, int Year, IReadOnlyList<EmployeePlanQuarterInput> Rows);

/// <summary>
/// A secondary target of one employee for a SUM KPI: the year and optionally its 4 quarters (split by the employee's
/// primary quarters when omitted). A null year removes it.
/// </summary>
public sealed record EmployeePlanSecondaryInput(Guid KpiId, Guid EmployeeId, decimal? Year, IReadOnlyList<decimal>? Quarters);

/// <summary><c>PUT /target-assignments/employee-plan/secondary</c>.</summary>
public sealed record SaveEmployeePlanSecondaryRequest(Guid DepartmentId, int Year, IReadOnlyList<EmployeePlanSecondaryInput> Rows);

/// <summary>One saved version in the list of a year's employee plan drafts.</summary>
public sealed record EmployeePlanDraftItemDto(Guid Id, string Name, DateTimeOffset UpdatedAt, string? UpdatedByName);

public sealed record EmployeePlanDraftDto(
    Guid Id,
    Guid DepartmentId,
    int Year,
    string Name,
    string Payload,
    DateTimeOffset UpdatedAt,
    string? UpdatedByName);

public sealed record CreateEmployeePlanDraftRequest(Guid DepartmentId, int Year, string? Name, string? Payload);

public sealed record UpdateEmployeePlanDraftRequest(string? Name, string? Payload);
