using G54.DAL;
using G54.DAL.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace G54.UnitTests;

/// <summary>
/// Postgres admin connection shared by every database-backed test. Uses <c>G54_TEST_POSTGRES</c> when set; otherwise starts one
/// <c>postgres:16-alpine</c> container for the whole test run (Testcontainers removes it afterwards). When neither is possible the
/// tests skip locally, but fail when <c>CI=true</c> so a pipeline cannot pass without running them.
/// </summary>
public static class TestPostgres
{
    public const string ConnectionVariable = "G54_TEST_POSTGRES";
    public const string DisableContainerVariable = "G54_TEST_TESTCONTAINERS";

    private static readonly Lazy<string?> Admin = new(Resolve, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Connection string able to create databases, or <c>null</c> when no Postgres is available.</summary>
    public static string? AdminConnectionString => Admin.Value;

    public static string SkipReason =>
        $"Set {ConnectionVariable} to a Postgres admin connection string, or start Docker so Testcontainers can provide one.";

    /// <summary>
    /// KPI-CALC 6B: the Down of 20261221015257_KpiCalculationPhase2HistorySnapshotSignedActual refuses to run while the
    /// database holds data the older schema cannot represent. A test that rolls a seeded fixture database back past it
    /// clears that data first; the rollback drops those columns and tables anyway. Use on a test-owned database only.
    /// </summary>
    internal static Task ClearKpiPhase2DataForRollbackAsync(DbContext db) =>
        db.Database.ExecuteSqlRawAsync("""
            TRUNCATE kpi_balance_snapshot, employee_department_history;
            UPDATE evaluation_profile SET approved_at = NULL WHERE approved_at IS NOT NULL;
            UPDATE work_result_item SET value = 0 WHERE value < 0;
            UPDATE work_result_item SET raw_value = 0 WHERE raw_value < 0;
            UPDATE actual_progress SET value = 0 WHERE value < 0;
            UPDATE actual_progress ap SET denominator = NULL
            FROM target_assignment t JOIN kpi_definition k ON k.id = t.kpi_definition_id
            WHERE t.id = ap.target_assignment_id AND k.aggregation_type <> 'RATIO' AND ap.denominator IS NOT NULL;
            UPDATE kpi_definition SET allows_negative_actual = FALSE
            WHERE allows_negative_actual AND NOT (code = 'KPI_CASA' AND aggregation_type = 'SUM');
            """);

    internal static IServiceCollection AddFixtureDataAccess(this IServiceCollection services, string connectionString, bool audit = true)
    {
        services.AddDataAccess(connectionString);
        // Keep the mapped data source and EF services together for this fixture's database.
        services.AddEntityFrameworkNpgsql();
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider =>
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
                .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
                .UseInternalServiceProvider(provider);
            if (audit)
            {
                options.AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>());
            }

            return options.Options;
        });
        return services;
    }

    private static string? Resolve()
    {
        var configured = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        if (Environment.GetEnvironmentVariable(DisableContainerVariable) != "0")
        {
            try
            {
                var container = new PostgreSqlBuilder("postgres:16-alpine").Build();
                container.StartAsync().GetAwaiter().GetResult();
                // Fixtures seed and migrate their databases in parallel on this one container; opening a connection
                // or running DDL under coverage instrumentation can wait longer than Npgsql's defaults (15s / 30s).
                return new NpgsqlConnectionStringBuilder(container.GetConnectionString())
                {
                    Timeout = 60,
                    CommandTimeout = 120,
                }.ConnectionString;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (IsContinuousIntegration)
                {
                    throw new InvalidOperationException(
                        $"CI requires Postgres for the database tests, but Testcontainers could not start one. {SkipReason}",
                        exception);
                }
            }
        }

        return IsContinuousIntegration
            ? throw new InvalidOperationException($"CI requires Postgres for the database tests. {SkipReason}")
            : null;
    }

    private static bool IsContinuousIntegration =>
        string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);
}
