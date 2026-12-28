using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class WorkTransactionService
{
    /// <inheritdoc/>
    public async Task CreditReviewedAsync(
        WorkTransaction item, ImportedTransaction imported, Guid beneficiaryId, CancellationToken ct = default)
    {
        var work = await LoadWorkAsync(item.WorkId, ct);
        if (!IsSameProduct(work, imported) || IsCustomerMismatch(work, imported))
        {
            throw new BusinessRuleException(ErrorCodes.WorkInvalidState, "Sản phẩm hoặc CIF của công việc không còn khớp với giao dịch Core.",
                StatusCodes.Status409Conflict);
        }

        // The manager names who is credited, so a referral that does not fit (sold before the handover) is dropped.
        var (_, referral) = await CheckReferralAsync(work, imported, ct);
        if (referral?.ReferrerEmployeeId == beneficiaryId)
        {
            referral = null;
        }

        if (await HasFinalEvaluationAsync(imported.TransactionDate, beneficiaryId, referral, ct))
        {
            throw new BusinessRuleException(ErrorCodes.PeriodLocked, "Đánh giá của kỳ này đã chốt (FINAL) nên không thể ghi thêm KPI.",
                StatusCodes.Status409Conflict);
        }

        var now = time.GetUtcNow();
        var referrerCredited = await VerifiedResultRecorder.RecordImportedAsync(
            db, item, work, imported, referral, now, time, ct, beneficiaryId);
        item.ImportedTransactionId = imported.Id;
        Set(item, WorkTransactionStatus.Matched, referrerCredited ? null : ReasonReferrerNotCredited, now);
        await db.SaveChangesAsync(ct);
        await CompleteIfAllMatchedAsync(work, ct);
    }
}
