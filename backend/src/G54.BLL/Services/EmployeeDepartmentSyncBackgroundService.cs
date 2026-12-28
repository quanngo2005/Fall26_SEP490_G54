using G54.BLL.Common;
using G54.BLL.Common.Extensions;
using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed class EmployeeDepartmentSyncBackgroundService(
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<EmployeeDepartmentSyncBackgroundService> logger,
    IOptions<SystemParametersOptions> parameters) : BackgroundService
{
    private static readonly Action<ILogger, Exception?> LogFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, "EmployeeDepartmentSyncFailed"), "Employee department sync failed");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var today = time.GetBusinessToday();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE employee AS e
                    SET department_id = h.department_id
                    FROM employee_department_history AS h
                    WHERE h.employee_id = e.id AND h.effective_from <= {today}
                      AND (h.effective_to IS NULL OR h.effective_to > {today})
                      AND e.department_id <> h.department_id
                    """, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogFailed(logger, ex);
            }

            var minutes = parameters.Value.WorkOverdueSweepMinutes;
            await Task.Delay(TimeSpan.FromMinutes(minutes > 0 ? minutes : 60), time, stoppingToken);
        }
    }
}
