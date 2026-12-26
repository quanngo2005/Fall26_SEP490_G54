namespace G54.BLL.Dtos.TargetAllocation;

// Period detail of a sent year (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Period detail").

/// <summary>A year, quarter or month: <c>Code</c> is YEAR, Q1..Q4 or M1..M12; <c>State</c> ENDED / CURRENT / UPCOMING.</summary>
public sealed record EmployeePeriodInfoDto(string Code, string Name, DateOnly StartDate, DateOnly EndDate, string State);

public sealed record EmployeePeriodEmployeeDto(Guid Id, string Code, string Name, string? JobPositionName, string? TeamName);

/// <summary>One point of a chart or one child period: the plan and the actual (null before any actual exists).</summary>
public sealed record EmployeePeriodPointDto(string Label, decimal? Target, decimal? Actual);

public sealed record EmployeePeriodCellDto(
    Guid EmployeeId,
    decimal? Target,
    decimal? Actual,
    decimal? Expected,
    bool Derived,
    IReadOnlyList<EmployeePeriodPointDto> Series);

public sealed record EmployeePeriodKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string AggregationType,
    string Direction,
    string GroupName,
    decimal? Target,
    decimal? Actual,
    decimal? Expected,
    decimal? DepartmentTarget,
    IReadOnlyList<EmployeePeriodPointDto> Children,
    IReadOnlyList<EmployeePeriodPointDto> Series,
    IReadOnlyList<EmployeePeriodCellDto> Employees);

public sealed record EmployeePeriodDto(
    Guid DepartmentId,
    string DepartmentName,
    int Year,
    DateOnly Today,
    EmployeePeriodInfoDto Period,
    IReadOnlyList<EmployeePeriodInfoDto> Children,
    bool Editable,
    string? LockedReason,
    IReadOnlyList<EmployeePeriodEmployeeDto> Employees,
    IReadOnlyList<EmployeePeriodKpiDto> Kpis);
