namespace G54.BLL.Services;

public interface IKpiBalanceSnapshotService
{
    Task<int> RecordAsync(Guid employeeId, Guid kpiId, DateOnly businessDate, decimal value, string sourceReference,
        string? changeReason = null, Guid? actorEmployeeId = null, CancellationToken cancellationToken = default);
}
