using System.Collections.Concurrent;
using G54.DAL;
using G54.DAL.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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

    // One migrated, empty database per target migration and test run ("" = latest); tests work on copies of it.
    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> MigratedTemplates = new();

    /// <summary>Connection string able to create databases, or <c>null</c> when no Postgres is available.</summary>
    public static string? AdminConnectionString => Admin.Value;

    public static string SkipReason =>
        $"Set {ConnectionVariable} to a Postgres admin connection string, or start Docker so Testcontainers can provide one.";

    /// <summary>
    /// Creates <paramref name="database"/> with the real migrations applied up to <paramref name="migration"/> (default: all).
    /// The migrations run once per test run; copying the result takes milliseconds instead of seconds per test.
    /// </summary>
    internal static async Task CreateMigratedDatabaseAsync(string database, string? migration = null)
    {
        var template = await MigratedTemplates.GetOrAdd(
            migration ?? "", _ => new(() => CreateMigratedTemplateAsync(migration))).Value;
        await ExecuteAdminAsync($"CREATE DATABASE \"{database}\" TEMPLATE \"{template}\"");
    }

    /// <summary>
    /// Closes <paramref name="database"/> to connections, because PostgreSQL copies a database only while nobody is
    /// connected to it, and drops it when the test run ends.
    /// </summary>
    internal static async Task SealTemplateAsync(string database)
    {
        await ExecuteAdminAsync($"""
            ALTER DATABASE "{database}" ALLOW_CONNECTIONS false;
            SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{database}';
            """);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DropTemplate(database);
    }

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

    private static async Task<string> CreateMigratedTemplateAsync(string? migration)
    {
        var database = $"g54_migrated_{Guid.NewGuid():N}";
        await ExecuteAdminAsync($"CREATE DATABASE \"{database}\"");
        var services = new ServiceCollection();
        services.AddFixtureDataAccess(
            new NpgsqlConnectionStringBuilder(AdminConnectionString) { Database = database, Pooling = false }.ConnectionString);
        await using (var provider = services.BuildServiceProvider())
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>().MigrateAsync(migration);
        }

        await SealTemplateAsync(database);
        return database;
    }

    private static async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static void DropTemplate(string database)
    {
        try
        {
            using var connection = new NpgsqlConnection(AdminConnectionString);
            connection.Open();
            using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", connection);
            drop.ExecuteNonQuery();
        }
        catch (NpgsqlException)
        {
            // The test container is already gone, and the database with it.
        }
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
