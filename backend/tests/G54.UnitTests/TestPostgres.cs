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

    internal static IServiceCollection AddFixtureDataAccess(this IServiceCollection services, string connectionString, bool audit = true)
    {
        services.AddDataAccess(connectionString);
        services.UseFixtureEfServices(audit);
        return services;
    }

    /// <summary>
    /// Replaces the DbContext options of <c>AddDataAccess</c> so the container owns its EF services: a data source per
    /// database would otherwise add an entry to EF Core's process-wide provider cache, which fails every test after 20.
    /// </summary>
    internal static void UseFixtureEfServices(this IServiceCollection services, bool audit = true)
    {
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
