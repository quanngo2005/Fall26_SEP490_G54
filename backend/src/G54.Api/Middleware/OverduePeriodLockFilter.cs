using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc.Filters;

namespace G54.Api.Middleware;

/// <summary>
/// N21: before any write request, locks the evaluation periods already past their autoLockAt that the background sweep has
/// not reached yet, so the write sees the period LOCKED and every existing status check refuses it (409 PERIOD_LOCKED).
/// It runs in its own scope as the system, never as the caller. If the lock itself fails, the error is logged and the
/// request goes on against the period as it is; the next write or sweep tries again. <c>PeriodAutoLock:Enabled=false</c>
/// turns it off together with the background sweep.
/// </summary>
public sealed class OverduePeriodLockFilter(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<OverduePeriodLockFilter> logger) : IAsyncActionFilter
{
    private static readonly Action<ILogger, Exception?> LogFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, "OverduePeriodLockFailed"), "Locking overdue periods before a write failed");

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!HttpMethods.IsGet(context.HttpContext.Request.Method)
            && !HttpMethods.IsHead(context.HttpContext.Request.Method)
            && !HttpMethods.IsOptions(context.HttpContext.Request.Method)
            && configuration.GetValue("PeriodAutoLock:Enabled", true))
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IEvaluationService>()
                    .LockDuePeriodsAsync(context.HttpContext.RequestAborted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }

        await next();
    }
}
