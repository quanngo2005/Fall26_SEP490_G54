using G54.BLL.Common.Models;
using G54.BLL.Dtos.TransactionReview;

namespace G54.BLL.Services;

/// <summary>Core rows a person has to decide. Contract: docs/api/WORK_LIFECYCLE_CONTRACT.md §4.</summary>
public interface ITransactionReviewService
{
    Task<PagedResult<TransactionReviewDto>> ListAsync(Guid accountId, TransactionReviewFilterDto filter, CancellationToken ct = default);

    Task<TransactionReviewDto> ResolveAsync(
        Guid importedTransactionId, Guid accountId, ResolveTransactionReviewDto request, CancellationToken ct = default);
}
