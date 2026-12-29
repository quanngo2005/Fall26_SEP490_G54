using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services;

/// <summary>A department's sent employee targets: period detail, transfers, changes and the requests the branch manager answers.</summary>
public interface IEmployeePeriodService
{
    Task<EmployeePeriodDto> GetAsync(Guid departmentId, int year, string period, Guid userId, CancellationToken cancellationToken);

    /// <summary>The numbers a change starts from.</summary>
    Task<EmployeeAdjustmentDto> GetAdjustmentAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken);

    /// <summary>Writes what the manager may decide and sends the rest to the branch manager.</summary>
    Task<EmployeeChangesResultDto> ChangeAsync(SaveEmployeeChangesRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Gives one employee's target of a month to another with the work handed over, by the rules of <see cref="ChangeAsync"/>:
    /// the branch manager answers for a month that has begun, unless they hand the work over themselves. A KPI that cannot
    /// change (none left to give, nobody to take it, a request waiting, a month ended or locked) is left alone.
    /// </summary>
    Task<EmployeeChangesResultDto> MoveWithWorkAsync(WorkTargetMove move, Guid userId, CancellationToken cancellationToken);

    /// <summary>The requests a department sent, latest first.</summary>
    Task<IReadOnlyList<TargetChangeRequestDto>> ListDepartmentRequestsAsync(Guid departmentId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The department takes a request back before it is answered.</summary>
    Task WithdrawRequestAsync(Guid requestId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The requests of a branch's departments, latest first.</summary>
    Task<IReadOnlyList<TargetChangeRequestDto>> ListBranchRequestsAsync(Guid branchId, Guid userId, CancellationToken cancellationToken);

    Task<TargetChangeRequestDetailDto> GetRequestAsync(Guid requestId, Guid userId, CancellationToken cancellationToken);

    /// <summary>The branch manager approves (the numbers take effect) or rejects with a note.</summary>
    Task<TargetChangeRequestDto> DecideRequestAsync(Guid requestId, bool approve, string? note, Guid userId, CancellationToken cancellationToken);

    Task<EmployeeTransferDto> GetTransferAsync(Guid departmentId, int year, Guid? fromEmployeeId, int? fromMonth, string? reasonType, Guid userId, CancellationToken cancellationToken);

    Task<EmployeeTransferDto> SaveTransferAsync(SaveEmployeeTransferRequest request, Guid userId, CancellationToken cancellationToken);

    /// <summary>The transfers of a year, latest first.</summary>
    Task<IReadOnlyList<EmployeeTransferHistoryDto>> GetTransferHistoryAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken);
}

/// <summary>What a work is expected to bring to its KPIs, moving between two employees of a department in a month.</summary>
public sealed record WorkTargetMove(
    Guid DepartmentId, DateOnly Month, Guid FromEmployeeId, Guid ToEmployeeId, IReadOnlyCollection<Guid> KpiIds, decimal Amount, string Reason);
