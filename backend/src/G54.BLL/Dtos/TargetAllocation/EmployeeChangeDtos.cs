namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// Changes of a sent year by the DM, and the requests the BM answers.
// docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: adjust targets" and "Change requests".
// =========================================================================

/// <summary>
/// <c>GET /target-assignments/employee-plan/adjustment</c>: the numbers a change starts from, for the 12 months, the 4
/// quarters and everyone who holds a KPI or can take it.
/// </summary>
public sealed record EmployeeAdjustmentDto(
    Guid DepartmentId,
    int Year,
    IReadOnlyList<EmployeeAdjustPeriodDto> Months,
    IReadOnlyList<EmployeeAdjustPeriodDto> Quarters,
    IReadOnlyList<EmployeeAdjustPersonDto> Employees,
    IReadOnlyList<EmployeeAdjustKpiDto> Kpis);

/// <summary>A month or quarter; <c>State</c> is ENDED / CURRENT / UPCOMING. <c>Open</c> is false once ended or locked.</summary>
public sealed record EmployeeAdjustPeriodDto(int Index, string Code, string State, bool Open);

/// <summary>An employee; <c>JoinedMonth</c> is 1-12 when hired within the year.</summary>
public sealed record EmployeeAdjustPersonDto(Guid Id, string Code, string Name, bool Active, int? JoinedMonth);

/// <summary>
/// A KPI of the department with the department's own year and quarters. <c>Waiting</c> lists the periods
/// (<c>M11</c>, <c>Q4</c>) with a request the branch manager has not answered.
/// </summary>
public sealed record EmployeeAdjustKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string GroupName,
    string AggregationType,
    string Direction,
    decimal? Year,
    IReadOnlyList<decimal?> Quarters,
    IReadOnlyList<string> Waiting,
    IReadOnlyList<EmployeeAdjustNumbersDto> People);

/// <summary>
/// Targets (null for someone without the KPI) and VALID actuals of an employee; months and quarters that have not
/// started have no actual, <c>YearActual</c> is the one of the year so far. <c>Secondary</c> has the 4 quarters.
/// </summary>
public sealed record EmployeeAdjustNumbersDto(
    Guid EmployeeId,
    decimal? Year,
    IReadOnlyList<decimal?> Quarters,
    IReadOnlyList<decimal?> Months,
    IReadOnlyList<decimal?> Actuals,
    IReadOnlyList<decimal?> QuarterActuals,
    decimal? YearActual,
    IReadOnlyList<decimal> Secondary);

/// <summary>
/// <c>POST /target-assignments/employee-plan/changes</c>: new numbers of one period. <c>Kind</c> is <c>MONTH</c> (period
/// <c>M1</c>..<c>M12</c>), <c>RATIO</c> (the first open quarter) or <c>SECONDARY</c> (an open quarter).
/// </summary>
public sealed record SaveEmployeeChangesRequest(
    Guid DepartmentId,
    int Year,
    string Kind,
    string Period,
    string? ReasonType,
    string? Reason,
    IReadOnlyList<EmployeeChangeCellInput> Cells);

/// <summary>A number the manager saw (<c>From</c>) and the one they want. Refused (409) when it changed since.</summary>
public sealed record EmployeeChangeCellInput(Guid KpiId, Guid EmployeeId, decimal From, decimal To);

/// <summary>The codes of the KPIs that are in effect at once, and of those sent to the branch manager.</summary>
public sealed record EmployeeChangesResultDto(IReadOnlyList<string> Applied, IReadOnlyList<string> Requested);

/// <summary>
/// A request as listed for the DM and the BM. <c>Status</c> is PENDING / APPROVED / REJECTED / WITHDRAWN / EXPIRED (pending
/// when its period ended or was locked). <c>Lines</c> has everyone who held the KPI when it was sent.
/// </summary>
public sealed record TargetChangeRequestDto(
    Guid Id,
    Guid DepartmentId,
    string DepartmentName,
    int Year,
    string Kind,
    string Period,
    Guid KpiId,
    string KpiCode,
    string KpiName,
    string Unit,
    string Direction,
    string Status,
    string ReasonType,
    string Reason,
    string? RequestedBy,
    DateTimeOffset RequestedAt,
    string? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DecisionNote,
    IReadOnlyList<TargetChangeRequestLineDto> Lines);

public sealed record TargetChangeRequestLineDto(Guid EmployeeId, string EmployeeCode, string EmployeeName, decimal From, decimal To);

/// <summary><c>GET /target-assignments/change-requests/{id}</c>: the request with the numbers in effect of its KPI.</summary>
public sealed record TargetChangeRequestDetailDto(TargetChangeRequestDto Request, EmployeeAdjustmentDto Adjustment);

/// <summary>The branch manager's answer; the note is required for a rejection.</summary>
public sealed record DecideTargetChangeRequest(string? Note);
