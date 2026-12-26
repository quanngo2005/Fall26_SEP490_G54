using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace G54.BLL.Services;

/// <summary>
/// Locks every evaluation period past its autoLockAt through <see cref="IEvaluationService.LockDuePeriodsAsync"/> (P5Z-01).
/// <c>PeriodAutoLock:Enabled=false</c> turns it off (HTTP tests); <c>PeriodAutoLock:IntervalMinutes</c> sets the sweep interval.
/// </summary>
public sealed class PeriodAutoLockBackgroundService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<PeriodAutoLockBackgroundService> logger) : BackgroundService
{
    private const int DefaultIntervalMinutes = 5;

    private static readonly Action<ILogger, int, Exception?> LogLocked =
        LoggerMessage.Define<int>(LogLevel.Information, new EventId(1, "PeriodsAutoLocked"), "Locked {Count} evaluation period(s) past their deadline");

    private static readonly Action<ILogger, Exception?> LogFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(2, "PeriodAutoLockFailed"), "Period auto-lock sweep failed");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("PeriodAutoLock:Enabled", true))
        {
            return;
        }

        var minutes = configuration.GetValue("PeriodAutoLock:IntervalMinutes", DefaultIntervalMinutes);
        var interval = TimeSpan.FromMinutes(minutes > 0 ? minutes : DefaultIntervalMinutes);
        while (!stoppingToken.IsCancellationRequested)
        {
            await SweepAsync(stoppingToken);
            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal async Task SweepAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var evaluations = scope.ServiceProvider.GetRequiredService<IEvaluationService>();
            var locked = await evaluations.LockDuePeriodsAsync(cancellationToken);
            if (locked.Count > 0)
            {
                LogLocked(logger, locked.Count, null);
            }

            // 5D item 10: periods locking within preCloseCheckDays remind BM, DM and QA once.
            await evaluations.SendPreCloseRemindersAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down.
        }
#pragma warning disable CA1031
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailed(logger, ex);
        }
    }
}
