using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Models;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace G54.BLL.Services;

internal static class BatchSubmitHelper
{
    public const int MaxBatchSize = 100;

    public static List<Guid> NormalizeAndValidateIds(SubmitBatchRequestDto? request)
    {
        if (request?.Ids is null || request.Ids.Count == 0)
        {
            throw new ValidationException("Vui lòng chọn ít nhất một mục để gửi duyệt.");
        }

        if (request.Ids.Any(id => id == Guid.Empty))
        {
            throw new ValidationException("Danh sách gửi duyệt chứa mã định danh không hợp lệ.");
        }

        var uniqueIds = request.Ids.Distinct().ToList();
        if (uniqueIds.Count > MaxBatchSize)
        {
            throw new ValidationException($"Chỉ có thể gửi duyệt tối đa {MaxBatchSize} mục mỗi lần.");
        }

        return uniqueIds;
    }

    public static async Task<IDbContextTransaction?> BeginTransactionAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        // Unit tests run against EF InMemory, which does not support relational transactions.
        return db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;
    }

    public static async Task NotifyBranchManagersAsync(
        AppDbContext db,
        INotifier? notifier,
        Guid? senderEmployeeId,
        Func<IEnumerable<Guid>, List<NotificationDraft>> buildDrafts,
        CancellationToken cancellationToken)
    {
        if (notifier is null)
        {
            return;
        }

        var branchManagers = await NotificationRecipients.ActiveBranchManagersAsync(db, cancellationToken);
        var recipients = branchManagers
            .Where(id => !senderEmployeeId.HasValue || id != senderEmployeeId.Value)
            .Distinct()
            .ToList();
        if (recipients.Count == 0)
        {
            return;
        }

        var drafts = buildDrafts(recipients);
        await notifier.TryPublishAsync(drafts, cancellationToken);
    }
}
