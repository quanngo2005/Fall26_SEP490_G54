namespace G54.BLL.Dtos.TargetAllocation;

// =========================================================================
// DM transfer of one employee's targets to colleagues (sent year).
// docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan: transfer targets".
// =========================================================================

/// <summary>
/// <c>GET /target-assignments/employee-plan/transfer</c>: what leaves the employee from <c>FromMonth</c> on, per KPI and
/// open month, and the colleagues who can take it. <c>ReasonType</c> is the reason in effect
/// (<see cref="EmployeeTransferReasons"/>); <c>Months</c> is empty when no month of the year can move for it.
/// </summary>
public sealed record EmployeeTransferDto(
    Guid DepartmentId,
    int Year,
    int FromMonth,
    IReadOnlyList<EmployeeTransferPersonDto> Employees,
    Guid? FromEmployeeId,
    string ReasonType,
    IReadOnlyList<EmployeeTransferMonthDto> OpenMonths,
    IReadOnlyList<EmployeeTransferMonthDto> Months,
    IReadOnlyList<EmployeeTransferQuarterDto> Quarters,
    IReadOnlyList<EmployeeTransferKpiDto> Kpis);

/// <summary>Why targets move. The reason decides what the running month keeps.</summary>
public static class EmployeeTransferReasons
{
    /// <summary>Leaves the bank: keeps what was achieved, hands over every KPI.</summary>
    public const string Leaving = "LEAVING";

    /// <summary>Moves to another department: like leaving.</summary>
    public const string DepartmentChange = "DEPARTMENT_CHANGE";

    /// <summary>Stays in the department: hands over a part, from a month that has not started.</summary>
    public const string Reassign = "REASSIGN";

    public static readonly IReadOnlyList<string> All = [Leaving, DepartmentChange, Reassign];
}

/// <summary>
/// An employee of the department. <c>Active</c> is false for one who has left or is about to; <c>Holds</c> when they hold
/// targets of the year (only those can hand over); <c>JoinedMonth</c> 1-12 when hired within the year; <c>Reasons</c>
/// the transfer reasons HR's record allows, the usual one first. <c>MovesTo</c> and <c>MovesOn</c>: the department HR
/// moves them to and from which day, null when they stay.
/// </summary>
public sealed record EmployeeTransferPersonDto(
    Guid Id, string Code, string Name, bool Active, bool Holds, int? JoinedMonth, IReadOnlyList<string> Reasons)
{
    public string? MovesTo { get; init; }

    public DateOnly? MovesOn { get; init; }
}

/// <summary>A month (1-12); <c>State</c> is <c>CURRENT</c> or <c>UPCOMING</c>.</summary>
public sealed record EmployeeTransferMonthDto(int Index, string Code, string State);

/// <summary>An open quarter (1-4) the secondary targets move in.</summary>
public sealed record EmployeeTransferQuarterDto(int Index, string Code);

/// <summary>
/// A KPI the employee holds. Not additive (average / ratio): listed, never moved. Every list follows <c>Months</c>
/// (or <c>Quarters</c> for the secondary ones). <c>Secondary</c> is the employee's own (null when none) and
/// <c>SecondaryMoves</c> what leaves it: a quarter that has started keeps what it already brought over the primary target.
/// <c>People</c> has the numbers of everyone with the KPI in the department and of those who can receive it.
/// </summary>
public sealed record EmployeeTransferKpiDto(
    Guid KpiId,
    string Code,
    string Name,
    string Unit,
    string GroupName,
    string AggregationType,
    string Direction,
    IReadOnlyList<decimal> Current,
    IReadOnlyList<decimal> Achieved,
    IReadOnlyList<decimal> Keeps,
    IReadOnlyList<decimal> Transfer,
    IReadOnlyList<EmployeeTransferReceiverDto> Receivers,
    IReadOnlyList<decimal>? Secondary,
    IReadOnlyList<decimal>? SecondaryMoves,
    IReadOnlyList<EmployeeTransferReceiverDto> SecondaryReceivers,
    IReadOnlyList<EmployeeAdjustNumbersDto> People);

/// <summary>A colleague who can take the KPI, with the targets in effect.</summary>
public sealed record EmployeeTransferReceiverDto(Guid EmployeeId, IReadOnlyList<decimal> Current);

/// <summary><c>GET /target-assignments/employee-plan/transfers</c>: one saved transfer.</summary>
public sealed record EmployeeTransferHistoryDto(
    DateTimeOffset At,
    string? By,
    Guid FromEmployeeId,
    string? ReasonType,
    string Reason,
    IReadOnlyList<EmployeeTransferHistoryCellDto> Cells);

/// <summary>A changed number; <c>Period</c> is <c>M1</c>..<c>M12</c>, or <c>Q1*</c>..<c>Q4*</c> for a secondary target.</summary>
public sealed record EmployeeTransferHistoryCellDto(
    string KpiCode, string KpiName, string Unit, Guid EmployeeId, string EmployeeCode, string EmployeeName, string Period, decimal From, decimal To);

/// <summary><c>PUT /target-assignments/employee-plan/transfer</c>.</summary>
public sealed record SaveEmployeeTransferRequest(
    Guid DepartmentId,
    int Year,
    Guid FromEmployeeId,
    int FromMonth,
    string? ReasonType,
    string? Reason,
    string? SecondaryMode,
    IReadOnlyList<EmployeeTransferKpiInput> Kpis);

/// <summary>
/// The split of one KPI: per receiver, one value per month (and per quarter for the secondary part). <c>Moves</c> is
/// what moves: typed by the manager for <c>REASSIGN</c> (required), otherwise what they saw moving. When the numbers
/// changed since, the save is refused (409) instead of mis-splitting.
/// </summary>
public sealed record EmployeeTransferKpiInput(
    Guid KpiId,
    IReadOnlyList<EmployeeTransferValuesInput> Receivers,
    IReadOnlyList<EmployeeTransferValuesInput>? Secondary,
    IReadOnlyList<decimal>? Moves = null);

public sealed record EmployeeTransferValuesInput(Guid EmployeeId, IReadOnlyList<decimal> Values);
