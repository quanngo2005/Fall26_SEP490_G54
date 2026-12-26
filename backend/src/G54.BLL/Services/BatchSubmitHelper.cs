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

    public static List<Guid> NormalizeAndValidateIds(SubmitBatchRequestDto? request) =>
        NormalizeAndValidateIds(request?.Ids, "gửi duyệt");

    public static List<Guid> NormalizeAndValidateIds(IReadOnlyList<Guid>? ids, string actionLabel)
    {
        if (ids is null || ids.Count == 0)
        {
            throw new ValidationException($"Vui lòng chọn ít nhất một mục để {actionLabel}.");
        }

        if (ids.Any(id => id == Guid.Empty))
        {
            throw new ValidationException($"Danh sách {actionLabel} chứa mã định danh không hợp lệ.");
        }

        var uniqueIds = ids.Distinct().ToList();
        if (uniqueIds.Count > MaxBatchSize)
        {
            throw new ValidationException($"Chỉ có thể {actionLabel} tối đa {MaxBatchSize} mục mỗi lần.");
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
