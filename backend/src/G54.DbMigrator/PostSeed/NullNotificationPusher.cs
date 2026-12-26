using G54.BLL.Dtos.Notification;
using G54.BLL.Services;

namespace G54.DbMigrator.PostSeed;

/// <summary>No live clients during seeding: notifications are still stored by <see cref="Notifier"/>, only the push is dropped.</summary>
public sealed class NullNotificationPusher : INotificationPusher
{
    public Task PushAsync(Guid employeeId, NotificationDto notification, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
