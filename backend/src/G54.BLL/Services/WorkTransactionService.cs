using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.TransactionImport;
using G54.BLL.Dtos.WorkTransaction;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed partial class WorkTransactionService(
    AppDbContext db,
    TimeProvider time,
    IOptions<SystemParametersOptions>? parameters = null,
    INotifier? notifier = null,
    ILogger<WorkTransactionService>? logger = null) : IWorkTransactionService
{
    private const int DefaultMaxCodes = 10;
    private const int MaxCodeLength = 100;
    private const string ReasonCustomerMismatch = "CUSTOMER_MISMATCH";
    private const string ReasonTransactionBeforeHandover = "TRANSACTION_BEFORE_HANDOVER";
    private const string ReasonReferrerMismatch = "REFERRER_MISMATCH";
    private const string ReasonReferrerNotCredited = "REFERRER_NOT_CREDITED";
    private const int DefaultReconcilePendingDays = 7;

    /// <summary>Reason of a code whose Core row a manager dismissed from the review queue.</summary>
    public const string ReasonReviewDismissed = "REVIEW_DISMISSED";

    /// <summary>Reason of a code that waited longer than <c>reconcilePendingDays</c> without any imported Core Banking row.</summary>
    public const string ReasonNoImportTimeout = "NO_IMPORT_TIMEOUT";
    private int MaxCodes => parameters?.Value.MaxTransactionsPerWork ?? DefaultMaxCodes;

    public async Task<WorkTransactionsDto> ListAsync(Guid workId, Guid userId, CancellationToken ct = default)
    {
        var work = await LoadOwnWorkAsync(workId, userId, ct);
        return await ToDtoAsync(work, ct);
    }

    public async Task<WorkTransactionsDto> AddAsync(
        Guid workId, Guid userId, AddWorkTransactionsRequestDto request, CancellationToken ct = default)
    {
        if (await db.CampaignCustomers.AnyAsync(c => c.WorkId == workId, ct))
        {
            return await AddForCustomerAsync(workId, userId, request, ct);
        }

        var work = await LoadOwnWorkAsync(workId, userId, ct);
        await AddCoreAsync(work, request.TransactionCodes, ct);
        return await ToDtoAsync(work, ct);
    }

    // The customer may have agreed without a CIF or a code, and may still be recorded as lost until the first code is in: the
    // same locks, in the same order, as recording a contact.
    private async Task<WorkTransactionsDto> AddForCustomerAsync(
        Guid workId, Guid userId, AddWorkTransactionsRequestDto request, CancellationToken ct)
    {
        await using var transaction = await RowLock.BeginAsync(
            db, $"SELECT 1 FROM campaign_customer WHERE work_id = {workId} FOR UPDATE", ct);
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work WHERE id = {workId} FOR UPDATE", ct);
        }

        var work = await LoadOwnWorkAsync(workId, userId, ct);
        var customer = await db.CampaignCustomers.FirstAsync(c => c.WorkId == workId, ct);
        if (customer.ContactStatus != CampaignContactStatus.Closed)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignWorkLocked, statusCode: StatusCodes.Status409Conflict);
        }

        if (customer.CustomerCif is null)
        {
            await CampaignLeadWork.AssignCifAsync(db, customer, work, request.CustomerCif, ct);
            customer.UpdatedAt = time.GetUtcNow();
            customer.UpdatedBy = userId;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
            {
                throw CampaignLeadWork.CifTaken();
            }
        }

        await AddCoreAsync(work, request.TransactionCodes, ct);
        var result = await ToDtoAsync(work, ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return result;
    }

    /// <inheritdoc/>
    public async Task<WorkTransactionsDto> AddForLeadCloseAsync(Work work, IReadOnlyList<string> codes, CancellationToken ct = default)
    {
        await AddCoreAsync(work, codes, ct);
        return await ToDtoAsync(work, ct);
    }

    /// <inheritdoc/>
    public async Task AddWithSubmissionAsync(
        Guid workId, Guid userId, IReadOnlyList<string> codes, string? customerCif, CancellationToken ct = default)
    {
        var work = await LoadOwnWorkAsync(workId, userId, ct);
        var customer = await db.CampaignCustomers.FirstOrDefaultAsync(c => c.WorkId == workId && c.CustomerCif == null, ct);
        if (customer is not null)
        {
            await CampaignLeadWork.AssignCifAsync(db, customer, work, customerCif, ct);
            customer.UpdatedAt = time.GetUtcNow();
            customer.UpdatedBy = userId;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
            {
                throw CampaignLeadWork.CifTaken();
            }
        }

        await AddCoreAsync(work, codes, ct);
    }

    /// <summary>
    /// Shared body of <see cref="AddAsync"/> / <see cref="AddForLeadCloseAsync"/>: validates the codes, the limit
    /// and duplicates before the first <c>SaveChanges</c> (a rejected code leaves the Work unchanged), submits the
    /// Work if it is not already SUBMITTED, then reconciles each new code against imported transactions.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    private async Task AddCoreAsync(Work work, IReadOnlyList<string>? requestedCodes, CancellationToken ct)
    {
        var codes = (requestedCodes ?? []).Select(NormalizeCode).Where(c => c.Length > 0).Distinct().ToList();
        if (codes.Count == 0 || codes.Any(c => c.Length > MaxCodeLength))
        {
            throw new ValidationException($"transactionCodes must hold 1+ codes of at most {MaxCodeLength} characters.");
        }

        var canSubmit = WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Submit, out var submitted);

        // KPI-CALC F1 (P3D-01/02): a DONE credit Work still takes later tranches; it stays DONE and keeps its SLA.
        // A returned Work takes codes too, but only a new submission takes it out of REJECTED.
        var keepsStatus = work.Status == WorkStatus.Rejected || (work.Status == WorkStatus.Done && work.Outcome != WorkOutcome.Refused && IsCreditWork(work));
        if (work.Status != WorkStatus.Submitted && !canSubmit && !keepsStatus)
        {
            throw new BusinessRuleException(ErrorCodes.WorkInvalidState, statusCode: StatusCodes.Status409Conflict);
        }

        if (await db.WorkTransactions.CountAsync(w => w.WorkId == work.Id && w.Reason != WorkTransactionReason.EnteredByMistake, ct) + codes.Count > MaxCodes)
        {
            throw new BusinessRuleException(ErrorCodes.WorkTransactionLimit, statusCode: StatusCodes.Status409Conflict);
        }

        if (await db.WorkTransactions.AnyAsync(w => codes.Contains(w.TransactionCode.ToUpper()) && w.Reason != WorkTransactionReason.EnteredByMistake, ct))
        {
            throw new BusinessRuleException(ErrorCodes.WorkTransactionDuplicate, statusCode: StatusCodes.Status409Conflict);
        }

        var openSubmissionId = await db.ResultSubmissions
            .Where(s => s.WorkId == work.Id && (s.Status == SubmissionStatus.Submitted || s.Status == SubmissionStatus.UnderReview))
            .OrderByDescending(s => s.SubmissionNo)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);
        var now = time.GetUtcNow();
        var added = codes.Select(c => new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmissionId = openSubmissionId,
            TransactionCode = c,
            Status = WorkTransactionStatus.InReview,
            CreatedAt = now,
            UpdatedAt = now,
        }).ToList();
        db.WorkTransactions.AddRange(added);
        if (work.Status != WorkStatus.Submitted && !keepsStatus)
        {
            work.Status = submitted;
            work.UpdatedAt = now;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            // Two people sent the same free code at the same time.
            throw new BusinessRuleException(ErrorCodes.WorkTransactionDuplicate, statusCode: StatusCodes.Status409Conflict);
        }

        var importedByCode = await LoadImportedByCodeAsync(db, codes, ct);
        foreach (var item in added)
        {
            await ReconcileAndSaveAsync(item, work, importedByCode.GetValueOrDefault(item.TransactionCode), ct);
        }

        await CompleteIfAllMatchedAsync(work, ct);
        await NotifyMismatchedAsync([(work, added)], ct);
    }

    public async Task<WorkTransactionsDto> RemoveAsync(Guid workId, Guid transactionId, Guid userId, CancellationToken ct = default)
    {
        // Read after the lock, so a code a running reconcile has just credited is seen as MATCHED and kept.
        await using var transaction = await RowLock.BeginAsync(db, $"SELECT 1 FROM work WHERE id = {workId} FOR UPDATE", ct);
        var work = await LoadOwnWorkAsync(workId, userId, ct);
        var item = await db.WorkTransactions.FirstOrDefaultAsync(w => w.Id == transactionId && w.WorkId == workId, ct)
            ?? throw new NotFoundException("Work transaction not found.");
        if (item.Status == WorkTransactionStatus.Matched || item.Reason == WorkTransactionReason.EnteredByMistake)
        {
            throw new BusinessRuleException(ErrorCodes.WorkInvalidState, statusCode: StatusCodes.Status409Conflict);
        }

        var leadStatus = await CampaignLeadWork.LeadStatusAsync(db.CampaignCustomers, work.Id, ct);
        if (leadStatus is not null && leadStatus != CampaignContactStatus.Closed)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignWorkLocked, statusCode: StatusCodes.Status409Conflict);
        }

        db.WorkTransactions.Remove(item);

        await EndWorkDisputesAsync(db, [item.TransactionCode], ct);
        await db.SaveChangesAsync(ct);

        if (work.Status == WorkStatus.Submitted && !await db.WorkTransactions.AnyAsync(w => w.WorkId == workId && w.Reason != WorkTransactionReason.EnteredByMistake, ct)
            && WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Reopen, out var reopened))
        {
            work.Status = reopened;
            work.UpdatedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }
        else
        {
            await CompleteIfAllMatchedAsync(work, ct);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return await ToDtoAsync(work, ct);
    }

    /// <summary>
    /// Reconciles every IN_REVIEW code that now has an imported row (not only the codes of <paramref name="batchId"/>),
    /// so a code left IN_REVIEW earlier (locked period, missing target) is retried by any later import. A code that timed
    /// out waiting for its row (NOT_MATCHED / <see cref="ReasonNoImportTimeout"/>) is retried too, so a late import still counts.
    /// Works and imported rows are loaded in bulk; each code is saved on its own.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862:Use StringComparison", Justification = "EF Core cannot translate string.Equals with StringComparison; upper() is translated to SQL.")]
    public async Task<ReconcileSummaryDto> ReconcileBatchAsync(Guid batchId, CancellationToken ct = default)
    {
        var pending = await db.WorkTransactions
            .Where(w => (w.Status == WorkTransactionStatus.InReview
                    || (w.Status == WorkTransactionStatus.NotMatched && w.Reason == ReasonNoImportTimeout))
                && db.ImportedTransactions.Any(t => t.TransactionCode.ToUpper() == w.TransactionCode.ToUpper()))
            .OrderBy(w => w.CreatedAt)
            .ToListAsync(ct);
        if (pending.Count == 0)
        {
            return new ReconcileSummaryDto(0, 0, 0);
        }

        var workIds = pending.Select(p => p.WorkId).Distinct().ToList();
        var works = await db.Works
            .Include(w => w.WorkType).ThenInclude(t => t!.WorkTypeKpis).ThenInclude(k => k.KpiDefinition)
            .Where(w => workIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, ct);
        var importedByCode = await LoadImportedByCodeAsync(db, pending.Select(p => p.TransactionCode), ct);

        foreach (var item in pending)
        {
            await ReconcileAndSaveAsync(
                item, works[item.WorkId], importedByCode.GetValueOrDefault(NormalizeCode(item.TransactionCode)), ct);
        }

        foreach (var workId in workIds)
        {
            await CompleteIfAllMatchedAsync(works[workId], ct);
        }

        await NotifyMismatchedAsync(
            pending.GroupBy(p => p.WorkId).Select(g => (works[g.Key], (IReadOnlyCollection<WorkTransaction>)g.ToList())),
            ct);

        return new ReconcileSummaryDto(
            pending.Count(i => i.Status == WorkTransactionStatus.Matched),
            pending.Count(i => i.Status == WorkTransactionStatus.NotMatched),
            pending.Count(i => i.Status == WorkTransactionStatus.InReview));
    }

    /// <inheritdoc/>
    public async Task RetryNotMatchedAsync(Work work, CancellationToken ct = default)
    {
        // A code already recorded elsewhere or in conflict is settled through its conflict, not by trying again.
        var refused = await db.WorkTransactions
            .Where(t => t.WorkId == work.Id && t.Status == WorkTransactionStatus.NotMatched
                && t.Reason != WorkTransactionReason.EnteredByMistake
                && t.Reason != ErrorCodes.TransactionAlreadyRecorded && t.Reason != ErrorCodes.TransactionConflict)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(ct);
        var importedByCode = await LoadImportedByCodeAsync(db, refused.Select(t => t.TransactionCode), ct);
        foreach (var item in refused)
        {
            if (importedByCode.TryGetValue(NormalizeCode(item.TransactionCode), out var imported))
            {
                await ReconcileAndSaveAsync(item, work, imported, ct);
            }
        }

        await CompleteIfAllMatchedAsync(work, ct);
    }

    /// <summary>
    /// Turns IN_REVIEW codes that still have no imported Core Banking row after <c>reconcilePendingDays</c> (counted from
    /// when the code was added) into NOT_MATCHED / <see cref="ReasonNoImportTimeout"/> and tells the assignee and their
    /// manager. Codes waiting for another reason (locked period, missing target) already have their row and are left alone,
    /// and so are codes of cancelled work. Returns how many codes timed out.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1862:Use StringComparison", Justification = "EF Core cannot translate string.Equals with StringComparison; upper() is translated to SQL.")]
    public async Task<int> ExpireStaleInReviewAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var days = parameters?.Value.ReconcilePendingDays is > 0 and var configured ? configured : DefaultReconcilePendingDays;
        var cutoff = now.AddDays(-days);
        var stale = await db.WorkTransactions
            .Include(w => w.Work)
            .Where(w => w.Status == WorkTransactionStatus.InReview
                && w.Reason == null
                && w.CreatedAt <= cutoff
                && w.Work.Status != WorkStatus.Cancelled
                && w.Work.Outcome != WorkOutcome.Refused
                && !db.ImportedTransactions.Any(t => t.TransactionCode.ToUpper() == w.TransactionCode.ToUpper()))
            .ToListAsync(ct);
        if (stale.Count == 0)
        {
            return 0;
        }

        foreach (var item in stale)
        {
            Set(item, WorkTransactionStatus.NotMatched, ReasonNoImportTimeout, now);
        }

        await db.SaveChangesAsync(ct);
        await NotifyMismatchedAsync(
            stale.GroupBy(s => s.WorkId).Select(g => (g.First().Work, (IReadOnlyCollection<WorkTransaction>)g.ToList())),
            ct);
        return stale.Count;
    }

    // A credit Work maps a KPI credited only from approved tranches (AUDIT-D02).
    private static bool IsCreditWork(Work work) =>
        work.WorkType?.WorkTypeKpis.Any(k => k.KpiDefinition?.RequiresCreditApproval == true) == true;

    /// <summary>A dispute about the work ends with the claim; a locked or FINAL row waits whether or not a work claims it.</summary>
    internal static async Task EndWorkDisputesAsync(AppDbContext db, IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        foreach (var claimed in (await LoadImportedByCodeAsync(db, codes, ct)).Values)
        {
            if (claimed is
                {
                    ReviewStatus: TransactionReviewStatus.Waiting,
                    ReviewReason: TransactionReviewReason.EmployeeMismatch or TransactionReviewReason.WorkClosed,
                })
            {
                claimed.ReviewStatus = claimed.ReviewReason = null;
            }
        }
    }

    /// <summary>Transaction codes are compared trimmed and upper-cased (Core Banking codes are case-insensitive).</summary>
    public static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    private static async Task<Dictionary<string, ImportedTransaction>> LoadImportedByCodeAsync(
        AppDbContext db, IEnumerable<string> codes, CancellationToken ct)
    {
        var result = new Dictionary<string, ImportedTransaction>(StringComparer.Ordinal);
        foreach (var chunk in codes.Select(NormalizeCode).Where(c => c.Length > 0).Distinct().Chunk(1000))
        {
            var found = await db.ImportedTransactions.Where(t => chunk.Contains(t.TransactionCode.ToUpper())).ToListAsync(ct);
            foreach (var t in found)
            {
                result.TryAdd(NormalizeCode(t.TransactionCode), t);
            }
        }

        return result;
    }

    // KPI-CALC F7: each code is reconciled and saved in its own transaction, so the ledger row lock taken by the
    // recorder holds until the credit is committed and two writers on the same target and day both count. Work row before
    // Core row (the order of the review queue), both read again after the lock: a CIF, assignee or status changed since
    // they were loaded decides, not the old one. An unexpected failure costs only this code; the next import retries it.
    private async Task ReconcileAndSaveAsync(
        WorkTransaction item, Work work, ImportedTransaction? imported, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            if (db.Database.IsRelational())
            {
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work WHERE id = {work.Id} FOR UPDATE", ct);
                await db.Entry(work).ReloadAsync(ct);
                await db.Entry(item).ReloadAsync(ct);
                if (db.Entry(item).State == EntityState.Detached || item.Status == WorkTransactionStatus.Matched
                    || item.Reason == WorkTransactionReason.EnteredByMistake)
                {
                    return; // removed, credited or declared a mistake by another request meanwhile
                }

                if (imported is not null)
                {
                    await db.Database.ExecuteSqlAsync($"SELECT 1 FROM imported_transaction WHERE id = {imported.Id} FOR UPDATE", ct);
                    await db.Entry(imported).ReloadAsync(ct);
                }
            }

            await ReconcileAsync(item, work, imported, ct);
            await db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }
        }
        catch (Exception ex) when (transaction is not null && ex is not OperationCanceledException)
        {
            await transaction.RollbackAsync(ct);
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged).ToList())
            {
                if (entry.State == EntityState.Added)
                {
                    entry.State = EntityState.Detached;
                }
                else
                {
                    await entry.ReloadAsync(ct);
                }
            }

            if (logger is not null)
            {
                LogReconcileFailed(logger, ex, item.Id);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Work transaction {WorkTransactionId} could not be reconciled; it stays as it was and the next import retries it")]
    private static partial void LogReconcileFailed(ILogger logger, Exception exception, Guid workTransactionId);

    // A code with no imported row yet, or one that cannot be credited yet (no target, locked period), stays IN_REVIEW
    // with the error code as reason so it is retried by the next import; a mismatch is final. What only a person can
    // decide also puts the Core row in the review queue (WORK_LIFECYCLE_CONTRACT.md §4).
    private async Task ReconcileAsync(WorkTransaction item, Work work, ImportedTransaction? imported, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (imported is null)
        {
            Set(item, WorkTransactionStatus.InReview, null, now);
        }
        else if (imported.ReviewStatus == TransactionReviewStatus.Dismissed)
        {
            Set(item, WorkTransactionStatus.NotMatched, ReasonReviewDismissed, now);
        }
        else if (imported.EmployeeId != work.AssigneeEmployeeId)
        {
            Set(item, WorkTransactionStatus.NotMatched, TransactionReviewReason.EmployeeMismatch, now);
            if (IsSameProduct(work, imported) && !IsCustomerMismatch(work, imported))
            {
                SendToReview(imported, TransactionReviewReason.EmployeeMismatch);
            }
        }
        else if (!IsSameProduct(work, imported))
        {
            Set(item, WorkTransactionStatus.NotMatched, "PRODUCT_MISMATCH", now);
        }
        else if (IsCustomerMismatch(work, imported))
        {
            Set(item, WorkTransactionStatus.NotMatched, ReasonCustomerMismatch, now);
        }
        else if (await CheckReferralAsync(work, imported, ct) is var (mismatch, referral) && mismatch is not null)
        {
            Set(item, WorkTransactionStatus.NotMatched, mismatch, now);
        }
        else if (work.Status == WorkStatus.Cancelled || work.Outcome == WorkOutcome.Refused)
        {
            Set(item, WorkTransactionStatus.InReview, TransactionReviewReason.WorkClosed, now);
            SendToReview(imported, TransactionReviewReason.WorkClosed);
        }
        else if (await HasFinalEvaluationAsync(imported.TransactionDate, work.AssigneeEmployeeId, referral, ct))
        {
            Set(item, WorkTransactionStatus.InReview, TransactionReviewReason.FinalEvaluation, now);
            SendToReview(imported, TransactionReviewReason.FinalEvaluation);
        }
        else
        {
            try
            {
                var referrerCredited = await VerifiedResultRecorder.RecordImportedAsync(db, item, work, imported, referral, now, time, ct);
                item.ImportedTransactionId = imported.Id;
                Set(item, WorkTransactionStatus.Matched, referrerCredited ? null : ReasonReferrerNotCredited, now);
                if (imported.ReviewStatus == TransactionReviewStatus.Waiting)
                {
                    // The cause is gone (period reopened, work handed to the right employee): nobody has to decide any more.
                    imported.ReviewStatus = TransactionReviewStatus.Credited;
                    imported.ResolvedAt = now;
                }
            }
            catch (AppException ex) when (ex.ErrorCode is ErrorCodes.MetricTypeMismatch
                or ErrorCodes.TransactionAlreadyRecorded or ErrorCodes.TransactionConflict)
            {
                // BR-09: automatic mapping is blocked and the result goes to the manager. KPI-CALC F4: a code already
                // recorded through another channel, or recorded with other data (kept for reconciliation), is final too.
                Set(item, WorkTransactionStatus.NotMatched, ex.ErrorCode, now);
            }
            catch (AppException ex)
            {
                Set(item, WorkTransactionStatus.InReview, ex.ErrorCode, now);
                if (ex.ErrorCode is ErrorCodes.PeriodLocked or ErrorCodes.MonthHardLocked)
                {
                    SendToReview(imported, TransactionReviewReason.LockedPeriod);
                }
            }
        }
    }

    // A lock or a FINAL evaluation outranks a dispute about the work, because it is what rules out crediting.
    private static void SendToReview(ImportedTransaction imported, string reason)
    {
        if (imported.ReviewReason is not (TransactionReviewReason.LockedPeriod or TransactionReviewReason.FinalEvaluation))
        {
            imported.ReviewReason = reason;
        }

        imported.ReviewStatus = TransactionReviewStatus.Waiting;
    }

    /// <summary>Whether a FINAL evaluation already covers the day for the employee credited or their referrer.</summary>
    private Task<bool> HasFinalEvaluationAsync(
        DateOnly date, Guid employeeId, VerifiedResultRecorder.ImportedReferral? referral, CancellationToken ct)
    {
        var referrerId = referral?.ReferrerEmployeeId ?? employeeId;
        return db.PerformanceEvaluations.AnyAsync(
            e => (e.EmployeeId == employeeId || e.EmployeeId == referrerId)
                && e.Status == PerformanceEvaluationStatus.Final
                && e.EvaluationPeriod.StartDate <= date && e.EvaluationPeriod.EndDate >= date,
            ct);
    }

    private static bool IsSameProduct(Work work, ImportedTransaction imported) =>
        work.WorkType?.ProductCode is { } product
        && string.Equals(product, imported.ProductCode, StringComparison.OrdinalIgnoreCase);

    // The work's customer (CIF), when set, must be the customer of the Core Banking transaction.
    private static bool IsCustomerMismatch(Work work, ImportedTransaction imported) =>
        !string.IsNullOrWhiteSpace(work.CustomerCif)
        && !string.IsNullOrWhiteSpace(imported.CustomerCode)
        && !string.Equals(work.CustomerCif.Trim(), imported.CustomerCode.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Who referred the customer: the accepted handover of the work, otherwise the file's Refer ID (BR-07) with the default
    /// 30 % share. Returns a NOT_MATCHED reason instead when the transaction happened before the handover, or when the
    /// file's Refer ID names someone other than the handover's referrer.
    /// </summary>
    private async Task<(string? Mismatch, VerifiedResultRecorder.ImportedReferral? Referral)> CheckReferralAsync(
        Work work, ImportedTransaction imported, CancellationToken ct)
    {
        var handover = await db.TaskHandovers.AsNoTracking()
            .Where(h => h.WorkId == work.Id && h.Status == HandoverStatus.Accepted)
            .OrderByDescending(h => h.AcceptedAt ?? h.HandoverAt)
            .FirstOrDefaultAsync(ct);

        Guid? fileReferrer = null;
        if (!string.IsNullOrWhiteSpace(imported.ReferEmployeeCode))
        {
            var referCode = imported.ReferEmployeeCode.Trim();
            fileReferrer = await db.Employees.AsNoTracking()
                .Where(e => e.EmployeeCode == referCode)
                .Select(e => (Guid?)e.Id)
                .FirstOrDefaultAsync(ct);
        }

        // Refer ID of the processor himself is not a referral.
        if (fileReferrer == work.AssigneeEmployeeId)
        {
            fileReferrer = null;
        }

        if (handover is not null)
        {
            var handoverDate = DateOnly.FromDateTime(handover.HandoverAt.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime);
            if (imported.TransactionDate < handoverDate)
            {
                return (ReasonTransactionBeforeHandover, null);
            }

            if (fileReferrer is { } referrer && referrer != handover.FromEmployeeId)
            {
                return (ReasonReferrerMismatch, null);
            }

            return (null, new VerifiedResultRecorder.ImportedReferral(handover.FromEmployeeId, handover.ReferrerSharePercent));
        }

        return fileReferrer is { } fromFile
            ? (null, new VerifiedResultRecorder.ImportedReferral(fromFile, TaskHandover.DefaultReferrerSharePercent))
            : (null, null);
    }

    private async Task NotifyMismatchedAsync(
        IEnumerable<(Work Work, IReadOnlyCollection<WorkTransaction> Items)> workGroups,
        CancellationToken ct)
    {
        if (notifier is null)
        {
            return;
        }

        var mismatchedByWork = workGroups
            .Select(g => (
                g.Work,
                Mismatched: g.Items
                    .Where(i => i.Status == WorkTransactionStatus.NotMatched)
                    .Select(i => (i.TransactionCode, i.Reason))
                    .ToList()))
            .Where(g => g.Mismatched.Count > 0)
            .ToList();
        if (mismatchedByWork.Count == 0)
        {
            return;
        }

        var assigneeIds = mismatchedByWork.Select(g => g.Work.AssigneeEmployeeId).Distinct().ToList();
        var assignees = await db.Employees.AsNoTracking()
            .Where(e => assigneeIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);

        var drafts = new List<NotificationDraft>();
        foreach (var (work, mismatched) in mismatchedByWork)
        {
            if (assignees.TryGetValue(work.AssigneeEmployeeId, out var assignee))
            {
                drafts.AddRange(AutomaticNotifications.TransactionMismatched(work, assignee, mismatched));
            }
        }

        await notifier.TryPublishAsync(drafts, ct);
    }

    /// <summary>
    /// Every code MATCHED: a SUBMITTED or VERIFIED Work becomes DONE. For a SUBMITTED Work, Core decides instead of the
    /// manager, so every submission still open is APPROVED too, whether or not a code points to it: nobody can decide a
    /// submission of a DONE Work any more.
    /// </summary>
    private async Task CompleteIfAllMatchedAsync(Work work, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        if (db.Database.IsRelational())
        {
            // A Work cancelled or returned since it was loaded must not become DONE.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work WHERE id = {work.Id} FOR UPDATE", ct);
            await db.Entry(work).ReloadAsync(ct);
        }

        if (work.Status is not (WorkStatus.Submitted or WorkStatus.Verified))
        {
            return;
        }

        var codes = await db.WorkTransactions.Where(w => w.WorkId == work.Id && w.Reason != WorkTransactionReason.EnteredByMistake)
            .Select(w => w.Status).ToListAsync(ct);
        if (codes.Count == 0 || codes.Any(status => status != WorkTransactionStatus.Matched))
        {
            return;
        }

        var now = time.GetUtcNow();
        if (work.Status == WorkStatus.Submitted)
        {
            foreach (var submission in await db.ResultSubmissions.Where(s => s.WorkId == work.Id).ToListAsync(ct))
            {
                if (SubmissionStateMachine.TryGetNextStatus(submission.Status, SubmissionAction.Approve, out var approved))
                {
                    submission.Status = approved;
                    submission.UpdatedAt = now;
                }
            }
        }

        work.Status = WorkStatus.Done;
        work.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        work.CompletedAt ??= await ResultAtAsync(db, work.Id, ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }
    }

    /// <summary>
    /// When the result was handed in: the accepted submission, or else the last code still claimed. Not the approval or
    /// Core date, so a late approval does not move the work to another period. Null when the work has neither.
    /// </summary>
    internal static async Task<DateTimeOffset?> ResultAtAsync(AppDbContext db, Guid workId, CancellationToken ct) =>
        await db.ResultSubmissions
            .Where(s => s.WorkId == workId && s.Status == SubmissionStatus.Approved)
            .MaxAsync(s => (DateTimeOffset?)s.SubmittedAt, ct)
        ?? await db.WorkTransactions
            .Where(t => t.WorkId == workId && t.Reason != WorkTransactionReason.EnteredByMistake)
            .MaxAsync(t => (DateTimeOffset?)t.CreatedAt, ct);

    private static void Set(WorkTransaction item, string status, string? reason, DateTimeOffset now)
    {
        item.Status = status;
        item.Reason = reason;
        item.UpdatedAt = now;
    }

    private async Task<WorkTransactionsDto> ToDtoAsync(Work work, CancellationToken ct)
    {
        var items = await db.WorkTransactions.AsNoTracking().Where(w => w.WorkId == work.Id)
            .OrderBy(w => w.CreatedAt).ThenBy(w => w.TransactionCode)
            .Select(w => new WorkTransactionDto(w.Id, w.TransactionCode, w.Status, w.Reason, w.UpdatedAt))
            .ToListAsync(ct);
        var kpi = await WorkKpiStatus.LoadAsync(db.Works, db.WorkTransactions, [work.Id], ct);
        return new WorkTransactionsDto(work.Id, work.Status.ToEnumString(), items, kpi[work.Id]);
    }

    private async Task<Work> LoadWorkAsync(Guid workId, CancellationToken ct) =>
        await db.Works
            .Include(w => w.WorkType).ThenInclude(t => t!.WorkTypeKpis).ThenInclude(k => k.KpiDefinition)
            .FirstOrDefaultAsync(w => w.Id == workId, ct)
        ?? throw new NotFoundException("Work not found.");

    private async Task<Work> LoadOwnWorkAsync(Guid workId, Guid userId, CancellationToken ct)
    {
        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == userId || e.Account!.Id == userId, ct);
        if (employee is null || employee.Status != EmployeeStatus.Active)
        {
            throw new UnauthorizedException("Employee not found or inactive.");
        }

        var work = await LoadWorkAsync(workId, ct);
        return work.AssigneeEmployeeId == employee.Id
            ? work
            : throw new ForbiddenException("Only the assignee can manage the transaction codes of this work.");
    }
}
