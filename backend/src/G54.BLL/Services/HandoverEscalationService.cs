using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class HandoverEscalationService(
    AppDbContext db,
    TimeProvider time,
    INotifier? notifier = null) : IHandoverEscalationService
{
    public async Task<int> EscalateOverdueAsync(TimeSpan sla, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var cutoff = now - sla;

        var overdue = await db.TaskHandovers
            .Include(h => h.Work)
            .Include(h => h.FromEmployee)
            .Include(h => h.ToEmployee)
            .Where(h => h.Status == HandoverStatus.Pending
                && h.EscalatedAt == null
                && h.HandoverAt <= cutoff
                && h.ToEmployee.ManagerId != null)
            .ToListAsync(cancellationToken);

        foreach (var handover in overdue)
        {
            handover.EscalatedAt = now;
            handover.EscalatedToEmployeeId = handover.ToEmployee.ManagerId;
            handover.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);

        if (overdue.Count > 0 && notifier is not null)
        {
            var drafts = overdue
                .Where(h => h.EscalatedToEmployeeId.HasValue && h.Work is not null && h.FromEmployee is not null && h.ToEmployee is not null)
                .Select(h => AutomaticNotifications.HandoverOverdueReminder(
                    h,
                    h.Work,
                    h.FromEmployee,
                    h.ToEmployee,
                    h.EscalatedToEmployeeId!.Value))
                .ToList();
            if (drafts.Count > 0)
            {
                await notifier.TryPublishAsync(drafts, cancellationToken);
            }
        }

        return overdue.Count;
    }
}
