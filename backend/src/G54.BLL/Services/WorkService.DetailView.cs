using System.Globalization;
using System.Text.Json;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Work;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// What the work panel shows besides the work itself (WORK_CONTRACT §4): read only, for everyone who may open the work.
public sealed partial class WorkService
{
    private const string ProductMismatch = "PRODUCT_MISMATCH";

    private sealed record DetailView(
        WorkClosingDto? Closing,
        DateOnly? CoreDataThrough,
        IReadOnlyList<WorkDetailTransactionDto> Transactions,
        IReadOnlyList<WorkRiskEventDto>? RiskEvents);

    private async Task<DetailView> LoadDetailViewAsync(
        Work work, Employee? assignee, Guid accountId, Guid viewerDepartmentId, CancellationToken cancellationToken)
    {
        var hierarchy = await DepartmentHierarchy.LoadAsync(unitOfWork.Departments.Query(), cancellationToken);
        var coreThrough = assignee is null
            ? null
            : (await KpiSourceMarks.LoadAsync(db.ImportBatches, hierarchy, [assignee.DepartmentId], cancellationToken)).CoreBanking;
        return new DetailView(
            await LoadClosingAsync(work, cancellationToken),
            coreThrough,
            await LoadDetailTransactionsAsync(work.Id, cancellationToken),
            assignee is null ? null : await LoadRiskEventsAsync(work.Id, assignee, accountId, viewerDepartmentId, hierarchy, cancellationToken));
    }

    private async Task<WorkClosingDto?> LoadClosingAsync(Work work, CancellationToken cancellationToken)
    {
        if (WorkStatusGroups.Open.Contains(work.Status))
        {
            return null;
        }

        var ended = await db.WorkActivities.AsNoTracking()
            .Where(a => a.WorkId == work.Id && (a.Action == "CLOSED" || a.Action == "STOPPED"))
            .OrderByDescending(a => a.CreatedAt)
            .Select(a => new { a.CreatedAt, ByName = a.ActorEmployee != null ? a.ActorEmployee.FullName : null, a.Detail })
            .FirstOrDefaultAsync(cancellationToken);
        return ended is null ? null : new WorkClosingDto(ended.ByName, ended.CreatedAt, ReasonIn(ended.Detail));
    }

    private static string? ReasonIn(string? detail)
    {
        if (detail is null)
        {
            return null;
        }

        using var json = JsonDocument.Parse(detail);
        return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("reason", out var reason)
            ? reason.GetString()
            : null;
    }

    private async Task<List<WorkDetailTransactionDto>> LoadDetailTransactionsAsync(Guid workId, CancellationToken cancellationToken)
    {
        var rows = await db.WorkTransactions.AsNoTracking()
            .Where(t => t.WorkId == workId)
            .OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionCode)
            .Select(t => new
            {
                t.Id,
                t.TransactionCode,
                t.Status,
                t.Reason,
                Core = db.ImportedTransactions
                    .Where(i => i.Id == t.ImportedTransactionId)
                    .Select(i => new { i.TransactionDate, i.Amount })
                    .FirstOrDefault(),
                CoreWorkTypeName = t.Reason == ProductMismatch
                    ? db.ImportedTransactions
                        .Where(i => i.TransactionCode == t.TransactionCode)
                        .SelectMany(i => db.WorkTypes.Where(w => w.ProductCode == i.ProductCode))
                        .Select(w => w.Name)
                        .FirstOrDefault()
                    : null,
            })
            .ToListAsync(cancellationToken);
        return rows
            .Select(t => new WorkDetailTransactionDto(
                t.Id,
                t.TransactionCode,
                t.Status,
                t.Reason,
                t.Status == WorkTransactionStatus.Matched ? t.Core?.TransactionDate : null,
                t.Status == WorkTransactionStatus.Matched ? t.Core?.Amount : null,
                t.CoreWorkTypeName))
            .ToList();
    }

    /// <summary>Null when the viewer's <c>risk_event:read</c> scope does not cover the assignee.</summary>
    private async Task<List<WorkRiskEventDto>?> LoadRiskEventsAsync(
        Guid workId, Employee assignee, Guid accountId, Guid viewerDepartmentId, DepartmentHierarchy hierarchy, CancellationToken cancellationToken)
    {
        var level = AccessScope.LevelFor(await permissions.GetEffectivePermissionsAsync(accountId, cancellationToken), "risk_event", "read");
        if (level < AccessScope.AllLevel
            && AccessScope.DepartmentsInScope(level, viewerDepartmentId, hierarchy)?.Contains(assignee.DepartmentId) != true)
        {
            return null;
        }

        var events = await db.RiskEvents.AsNoTracking()
            .Where(r => r.WorkId == workId && r.Status != RiskEventStatus.Dismissed && r.ReversedAt == null)
            .OrderByDescending(r => r.OccurredAt)
            .Select(r => new { r.Id, r.CodeNo, r.EventType, r.Description, r.Severity, r.Status, r.OccurredAt, r.ConfirmedPenalty })
            .ToListAsync(cancellationToken);
        return events
            .Select(r => new WorkRiskEventDto(
                r.Id,
                $"RSK-{r.CodeNo.ToString("D4", CultureInfo.InvariantCulture)}",
                r.EventType,
                r.Description,
                r.Severity.ToEnumString(),
                r.Status.ToEnumString(),
                r.OccurredAt,
                r.ConfirmedPenalty))
            .ToList();
    }
}
