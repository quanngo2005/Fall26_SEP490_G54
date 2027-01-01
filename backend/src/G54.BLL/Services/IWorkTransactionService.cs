using G54.BLL.Dtos.TransactionImport;
using G54.BLL.Dtos.WorkTransaction;

namespace G54.BLL.Services;

public interface IWorkTransactionService
{
    Task<WorkTransactionsDto> ListAsync(Guid workId, Guid userId, CancellationToken ct = default);

    Task<WorkTransactionsDto> AddAsync(Guid workId, Guid userId, AddWorkTransactionsRequestDto request, CancellationToken ct = default);

    /// <summary>
    /// Records transaction codes on a lead Work being closed from My campaigns (CAMPAIGN_CONTRACT.md §5.5): shares
    /// the validation/limit/duplicate/submit core with <see cref="AddAsync"/>, without the ownership check (the
    /// caller already owns the customer row, not necessarily the Work's current assignee) or the lock check.
    /// </summary>
    Task<WorkTransactionsDto> AddForLeadCloseAsync(G54.DAL.Entities.Work work, IReadOnlyList<string> codes, CancellationToken ct = default);

    /// <summary>
    /// Adds the codes sent together with a result, inside the caller's transaction and after the submission is saved. A campaign
    /// customer without a CIF gets <paramref name="customerCif"/> first.
    /// </summary>
    Task AddWithSubmissionAsync(Guid workId, Guid userId, IReadOnlyList<string> codes, string? customerCif, CancellationToken ct = default);

    Task<WorkTransactionsDto> RemoveAsync(Guid workId, Guid transactionId, Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Corrects a mistyped customer CIF before the work is confirmed: the work and its campaign customer change together,
    /// the change is logged with its reason, and codes refused for the wrong customer are reconciled again. Refused once
    /// a code has matched.
    /// </summary>
    Task<WorkTransactionsDto> CorrectCustomerCifAsync(Guid workId, Guid userId, CorrectCustomerCifRequestDto request, CancellationToken ct = default);

    /// <summary>
    /// Re-checks every IN_REVIEW code (and every code that timed out with NO_IMPORT_TIMEOUT) that now has an imported row,
    /// and counts how they ended up.
    /// </summary>
    Task<ReconcileSummaryDto> ReconcileBatchAsync(Guid batchId, CancellationToken ct = default);

    /// <summary>
    /// Reconciles again the NOT_MATCHED codes of an appealed work whose Core row exists, in case the cause is gone. The
    /// work needs <c>WorkType.WorkTypeKpis.KpiDefinition</c> loaded.
    /// </summary>
    Task RetryNotMatchedAsync(G54.DAL.Entities.Work work, CancellationToken ct = default);

    /// <summary>
    /// Credits <paramref name="beneficiaryId"/> for a Core row a manager accepted from the review queue and matches its code.
    /// The caller owns the transaction and the row locks.
    /// </summary>
    Task CreditReviewedAsync(
        G54.DAL.Entities.WorkTransaction item, G54.DAL.Entities.ImportedTransaction imported, Guid beneficiaryId, CancellationToken ct = default);

    /// <summary>
    /// Whether <see cref="CreditReviewedAsync"/> could credit the Core employee or the assignee now: no lock on the day, no
    /// FINAL evaluation, and the work still fits the Core row.
    /// </summary>
    Task<bool> CanCreditReviewedAsync(Guid workId, G54.DAL.Entities.ImportedTransaction imported, CancellationToken ct = default);

    /// <summary>
    /// Moves IN_REVIEW codes with no imported row after <c>reconcilePendingDays</c> to NOT_MATCHED / NO_IMPORT_TIMEOUT
    /// and notifies the assignee and their manager. Returns how many codes timed out.
    /// </summary>
    Task<int> ExpireStaleInReviewAsync(DateTimeOffset now, CancellationToken ct = default);
}
