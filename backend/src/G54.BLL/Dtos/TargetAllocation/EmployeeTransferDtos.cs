namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// DM transfer of one employee's targets to colleagues (sent year).
// docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: transfer targets".
// =========================================================================

/// <summary>
/// <c>GET /target-assignments/employee-plan/transfer</c>: what leaves the employee from <c>FromMonth</c> on, per KPI and
/// open month, and the colleagues who can take it.
/// </summary>
public sealed record EmployeeTransferDto(
    Guid DepartmentId,
    int Year,
    int FromMonth,
    IReadOnlyList<EmployeeTransferPersonDto> Employees,
    Guid? FromEmployeeId,
    IReadOnlyList<EmployeeTransferMonthDto> OpenMonths,
    IReadOnlyList<EmployeeTransferMonthDto> Months,
    IReadOnlyList<EmployeeTransferQuarterDto> Quarters,
    IReadOnlyList<EmployeeTransferKpiDto> Kpis);

/// <summary>An employee of the department holding targets of the year; <c>Active</c> false for one who has left.</summary>
public sealed record EmployeeTransferPersonDto(Guid Id, string Code, string Name, bool Active);

/// <summary>A month (1-12); <c>State</c> is <c>CURRENT</c> or <c>UPCOMING</c>.</summary>
public sealed record EmployeeTransferMonthDto(int Index, string Code, string State);

/// <summary>An open quarter (1-4) the secondary targets move in.</summary>
public sealed record EmployeeTransferQuarterDto(int Index, string Code);

/// <summary>
/// A KPI the employee holds. Not additive (average / ratio): listed, never moved. Every list follows <c>Months</c>
/// (or <c>Quarters</c> for the secondary ones).
/// </summary>
public sealed record EmployeeTransferKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    bool Additive,
    IReadOnlyList<decimal> Current,
    IReadOnlyList<decimal> Achieved,
    IReadOnlyList<decimal> Keeps,
    IReadOnlyList<decimal> Transfer,
    IReadOnlyList<EmployeeTransferReceiverDto> Receivers,
    IReadOnlyList<decimal>? Secondary,
    IReadOnlyList<EmployeeTransferReceiverDto> SecondaryReceivers);

/// <summary>A colleague who can take the KPI, with the targets in effect.</summary>
public sealed record EmployeeTransferReceiverDto(Guid EmployeeId, IReadOnlyList<decimal> Current);

/// <summary><c>PUT /target-assignments/employee-plan/transfer</c>.</summary>
public sealed record SaveEmployeeTransferRequest(
    Guid DepartmentId,
    int Year,
    Guid FromEmployeeId,
    int FromMonth,
    string? Reason,
    string? SecondaryMode,
    IReadOnlyList<EmployeeTransferKpiInput> Kpis);

/// <summary>
/// The split of one KPI: per receiver, one value per month (and per quarter for the secondary part). <c>Moves</c> is
/// what the manager saw moving; when the numbers changed since, the save is refused (409) instead of mis-splitting.
/// </summary>
public sealed record EmployeeTransferKpiInput(
    Guid KpiId,
    IReadOnlyList<EmployeeTransferValuesInput> Receivers,
    IReadOnlyList<EmployeeTransferValuesInput>? Secondary,
    IReadOnlyList<decimal>? Moves = null);

public sealed record EmployeeTransferValuesInput(Guid EmployeeId, IReadOnlyList<decimal> Values);
