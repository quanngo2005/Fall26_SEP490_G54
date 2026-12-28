using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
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

        var referral = await ReviewedReferralAsync(work, imported, beneficiaryId, ct);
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

    /// <inheritdoc/>
    public async Task<bool> CanCreditReviewedAsync(Guid workId, ImportedTransaction imported, CancellationToken ct = default)
    {
        try
        {
            await VerifiedResultRecorder.EnsureProgressDateWritableAsync(db, imported.TransactionDate, time.GetBusinessNow(), ct);
        }
        catch (ConflictException)
        {
            return false;
        }

        var work = await db.Works.AsNoTracking().Include(w => w.WorkType).SingleAsync(w => w.Id == workId, ct);
        if (!IsSameProduct(work, imported) || IsCustomerMismatch(work, imported))
        {
            return false;
        }

        foreach (var beneficiaryId in new[] { imported.EmployeeId, work.AssigneeEmployeeId }.Distinct())
        {
            var referral = await ReviewedReferralAsync(work, imported, beneficiaryId, ct);
            if (!await HasFinalEvaluationAsync(imported.TransactionDate, beneficiaryId, referral, ct))
            {
                return true;
            }
        }

        return false;
    }

    // The manager names who is credited, so a referral that does not fit (sold before the handover) is dropped.
    private async Task<VerifiedResultRecorder.ImportedReferral?> ReviewedReferralAsync(
        Work work, ImportedTransaction imported, Guid beneficiaryId, CancellationToken ct)
    {
        var (_, referral) = await CheckReferralAsync(work, imported, ct);
        return referral?.ReferrerEmployeeId == beneficiaryId ? null : referral;
    }
}
