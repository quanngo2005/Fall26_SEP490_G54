using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;

namespace G54.UnitTests;

/// <summary>Remembers the targets a handover asks to move; <see cref="Answer"/> is what it is told.</summary>
internal sealed class RecordingWorkTargets : IEmployeePeriodService
{
    public List<(WorkTargetMove Move, Guid User)> Moves { get; } = [];

    public Func<WorkTargetMove, EmployeeChangesResultDto> Answer { get; set; } = _ => new EmployeeChangesResultDto([], []);

    public Task<EmployeeChangesResultDto> MoveWithWorkAsync(WorkTargetMove move, Guid userId, CancellationToken cancellationToken)
    {
        Moves.Add((move, userId));
        return Task.FromResult(Answer(move));
    }

    public Task<EmployeePeriodDto> GetAsync(Guid departmentId, int year, string period, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<EmployeeAdjustmentDto> GetAdjustmentAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<EmployeeChangesResultDto> ChangeAsync(SaveEmployeeChangesRequest request, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<TargetChangeRequestDto>> ListDepartmentRequestsAsync(Guid departmentId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task WithdrawRequestAsync(Guid requestId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<TargetChangeRequestDto>> ListBranchRequestsAsync(Guid branchId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<TargetChangeRequestDetailDto> GetRequestAsync(Guid requestId, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<TargetChangeRequestDto> DecideRequestAsync(Guid requestId, bool approve, string? note, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<EmployeeTransferDto> GetTransferAsync(Guid departmentId, int year, Guid? fromEmployeeId, int? fromMonth, string? reasonType, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<EmployeeTransferDto> SaveTransferAsync(SaveEmployeeTransferRequest request, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<EmployeeTransferHistoryDto>> GetTransferHistoryAsync(Guid departmentId, int year, Guid userId, CancellationToken cancellationToken) => throw new NotSupportedException();
}
