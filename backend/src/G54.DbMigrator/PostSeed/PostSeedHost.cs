using G54.BLL;
using G54.BLL.Common;
using G54.BLL.Services;
using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace G54.DbMigrator.PostSeed;

/// <summary>
/// The business-logic container the post-seed step runs in: the API's BLL/DAL registrations, with the simulated
/// <see cref="SeedClock"/> in place of the system clock, no live notification push and a reproducible QA sample.
/// </summary>
public static class PostSeedHost
{
    /// <param name="configure">Last word on the registrations; the seed tests replace the DbContext options with it.</param>
    public static ServiceProvider Build(string connectionString, SeedDataOptions seedOptions, Action<IServiceCollection>? configure = null)
    {
        var clock = new SeedClock(seedOptions.EffectiveBusinessDate);
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging();
        services.AddDistributedMemoryCache();
        services.AddBusinessLogic();
        services.AddOptions<SystemParametersOptions>();
        services.AddLiveSystemParameters();
        services.AddDataAccess(connectionString);
        services.AddSingleton(seedOptions);
        services.AddSingleton<INotificationPusher, NullNotificationPusher>();
        services.AddSingleton<IQaSamplingPolicy>(sp => new SeededQaSamplingPolicy(
            seedOptions.RandomSeed,
            sp.GetRequiredService<IOptions<SystemParametersOptions>>()));
        services.AddSingleton<PostSeedRunner>();
        services.AddSingleton<PostSeedEvaluationRunner>();
        services.AddSingleton<DemoMonthReadings>();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>
    /// Loads the system parameters (the API does this in a hosted service), records the 2026 CIF events, evaluates and locks
    /// the 2026 periods from the Actual that now includes the customer credits, then runs the plans (January 2027)
    /// and the January readings that count them.
    /// </summary>
    public static async Task RunAsync(
        ServiceProvider provider,
        Func<AppDbContext, SeedClock, SeedDataOptions, Task<IReadOnlyList<PostSeedRunner.Plan>>> planner)
    {
        IReadOnlyList<PostSeedRunner.Plan> plans;
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemParameterService>().RefreshAsync();
            plans = await planner(
                scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                provider.GetRequiredService<SeedClock>(),
                provider.GetRequiredService<SeedDataOptions>());
        }

        await provider.GetRequiredService<PostSeedRunner>().ApproveProfileBAsync();
        await provider.GetRequiredService<PostSeedRunner>().RecordCifOpeningsAsync();
        await EvaluateAndLock2026Async(provider);
        await provider.GetRequiredService<PostSeedRunner>().RunAsync(plans);
        await provider.GetRequiredService<DemoMonthReadings>().RunAsync();
    }

    /// <summary>
    /// The 2026 steps without the demo-month Work: the CIF events, then the evaluations and the period locks. Both skip
    /// what an earlier run already wrote.
    /// </summary>
    public static async Task RunCifEventsAndEvaluation2026Async(ServiceProvider provider)
    {
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemParameterService>().RefreshAsync();
        }

        await provider.GetRequiredService<PostSeedRunner>().ApproveProfileBAsync();
        await provider.GetRequiredService<PostSeedRunner>().RecordCifOpeningsAsync();
        await EvaluateAndLock2026Async(provider);
    }

    /// <summary>
    /// The 2026 evaluation lifecycle and period locks (<see cref="PostSeedEvaluationRunner"/>). Without demo accounts nobody
    /// can act, so the periods are only locked, with no evaluation.
    /// </summary>
    public static async Task EvaluateAndLock2026Async(ServiceProvider provider)
    {
        await using (var scope = provider.CreateAsyncScope())
        {
            // sql-reviewed: executes compile-time constant SQL without any input value
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync(WorkOutcomeBackfill.Sql);
            // sql-reviewed: executes compile-time constant SQL without any input value
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync(WorkCustomerBackfill.Sql);
            // sql-reviewed: executes compile-time constant SQL without any input value
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlRawAsync(CustomerCareBackfill.Sql);
            await scope.ServiceProvider.GetRequiredService<ISystemParameterService>().RefreshAsync();
        }

        await provider.GetRequiredService<PostSeedEvaluationRunner>().EvaluateAndLock2026Async();
    }

    /// <summary>
    /// Benchmark probe (opt-in): one December 2026 term deposit per roster RM (an ACTIVE KPI_TERM_DEP target in both
    /// 2026-12 and 2027-01), created and completed on a weekday between 07/12 and 18/12.
    /// </summary>
    public static async Task<IReadOnlyList<PostSeedRunner.Plan>> ProbePlansAsync(AppDbContext db, SeedClock clock, SeedDataOptions options)
    {
        var codes = await db.Database.SqlQueryRaw<string>("""
            SELECT e.employee_code AS "Value"
            FROM employee e
            WHERE EXISTS (SELECT 1 FROM target_assignment t JOIN kpi_definition k ON k.id = t.kpi_definition_id
                          JOIN evaluation_period p ON p.id = t.evaluation_period_id
                          WHERE t.employee_id = e.id AND t.status = 'ACTIVE' AND k.code = 'KPI_TERM_DEP' AND p.code = '2026-12')
              AND EXISTS (SELECT 1 FROM target_assignment t JOIN kpi_definition k ON k.id = t.kpi_definition_id
                          JOIN evaluation_period p ON p.id = t.evaluation_period_id
                          WHERE t.employee_id = e.id AND t.status = 'ACTIVE' AND k.code = 'KPI_TERM_DEP' AND p.code = '2027-01')
            ORDER BY e.employee_code
            """).ToListAsync();
        var weekdays = Enumerable.Range(0, 12)
            .Select(i => new DateOnly(2026, 12, 7).AddDays(i))
            .Where(d => d.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
            .ToList();
        return codes
            .Select((code, i) =>
            {
                var day = weekdays[i % weekdays.Count];
                DateTimeOffset At(int h, int m) => new(day.ToDateTime(new TimeOnly(h, m)), SeedClock.VietnamOffset);
                return new PostSeedRunner.Plan(
                    $"probe-2026-12:{code}",
                    code,
                    "WT_TERM_DEPOSIT",
                    [new PostSeedRunner.Metric("KPI_TERM_DEP", 300_000_000m + (i * 10_000_000m))],
                    "Mở tiền gửi có kỳ hạn cho khách hàng",
                    At(8, 15), At(8, 45), At(15, 30), At(16, 30), At(16, 45));
            })
            .ToList();
    }
}
