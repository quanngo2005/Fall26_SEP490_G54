using G54.BLL.Common.Models;
using G54.BLL.Dtos.TransactionConflict;

namespace G54.BLL.Services;

/// <summary>Transaction codes that came again with another amount or date (docs/api/LEDGER_ADJUSTMENT_CONTRACT.md).</summary>
public interface ITransactionConflictService
{
    Task<PagedResult<TransactionConflictDto>> ListAsync(Guid accountId, TransactionConflictFilterDto filter, CancellationToken ct = default);

    /// <summary>Closes the conflict with a note. The ledger is not touched: taking the new amount is a ledger adjustment made first.</summary>
    Task<TransactionConflictDto> ResolveAsync(Guid id, Guid accountId, ResolveTransactionConflictDto request, CancellationToken ct = default);
}
