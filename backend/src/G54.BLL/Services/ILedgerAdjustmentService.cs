using G54.BLL.Dtos.LedgerAdjustment;

namespace G54.BLL.Services;

public interface ILedgerAdjustmentService
{
    Task<LedgerAdjustmentDto> AdjustAsync(Guid originalResultId, LedgerAdjustmentRequestDto request,
        Guid actorUserId, CancellationToken ct);
}
