namespace G54.BLL.Dtos.TargetAllocation;

// Period detail and mid-year reallocation of a sent year (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Period detail and
// mid-year reallocation").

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
    IReadOnlyList<EmployeePeriodPointDto> Series)
{
    /// <summary>The shared KPI status (docs/api/TARGET_ALLOCATION_CONTRACT.md).</summary>
    public required string Status { get; init; }

    public string? StatusReason { get; init; }

    /// <summary>Actual through the closed cutoff, on the same day as <c>Expected</c>.</summary>
    public decimal? ClosedActual { get; init; }
}

public sealed record EmployeePeriodKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string AggregationType,
    string Direction,
    string GroupName,
    bool Editable,
    decimal? Target,
    decimal? Actual,
    decimal? Expected,
    decimal? DepartmentTarget,
    IReadOnlyList<EmployeePeriodPointDto> Children,
    IReadOnlyList<EmployeePeriodPointDto> Series,
    IReadOnlyList<EmployeePeriodCellDto> Employees)
{
    public required string Status { get; init; }

    public string? StatusReason { get; init; }

    /// <summary>Actual through the closed cutoff, on the same day as <c>Expected</c>.</summary>
    public decimal? ClosedActual { get; init; }
}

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
    IReadOnlyList<EmployeePeriodKpiDto> Kpis)
{
    /// <summary>Working days of the period that are over; today is never closed.</summary>
    public int ClosedDays { get; init; }

    public int WorkingDays { get; init; }

    public DateOnly? ClosedThrough { get; init; }
}

public sealed record EmployeePeriodCellInput(Guid KpiId, Guid EmployeeId, decimal Value);

/// <summary><c>PUT /target-assignments/employee-plan/period</c>: moves numbers between employees of an open period.</summary>
public sealed record SaveEmployeePeriodRequest(
    Guid DepartmentId,
    int Year,
    string Period,
    string? Reason,
    IReadOnlyList<EmployeePeriodCellInput> Cells);
