using G54.DAL;
using G54.DAL.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Migrates and seeds one template database per test run, the way DbMigrator does in Development, and copies it for each
/// fixture that needs the seeded data. Seeding takes about half a minute; a copy takes about a second.
/// </summary>
public static class TestSeedTemplate
{
    private static readonly string Template = $"g54_seed_tpl_{Guid.NewGuid():N}";
    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static bool _created;

    /// <summary>Creates <paramref name="database"/> as a copy of the migrated and seeded template.</summary>
    public static async Task CloneAsync(string database)
    {
        var admin = TestPostgres.AdminConnectionString
            ?? throw new InvalidOperationException(TestPostgres.SkipReason);

        // Postgres refuses to copy a database while another session is connected to it, so copies run one at a time.
        await Lock.WaitAsync();
        try
        {
            if (!_created)
            {
                await ExecuteAsync(admin, $"CREATE DATABASE \"{Template}\"");
                try
                {
                    await MigrateAndSeedAsync(admin);
                }
                catch
                {
                    // The next fixture then retries and reports the seed error itself, not "database already exists".
                    await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{Template}\" WITH (FORCE)");
                    throw;
                }

                AppDomain.CurrentDomain.ProcessExit += (_, _) => DropTemplate(admin);
                _created = true;
            }

            // FILE_COPY copies the files instead of writing every page to the WAL (PG 15+ default), which would leave the
            // copied pages dirty and slow down the checkpoints that every other test's CREATE/DROP DATABASE waits for.
            await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\" TEMPLATE \"{Template}\" STRATEGY FILE_COPY");
        }
        finally
        {
            Lock.Release();
        }
    }

    private static async Task MigrateAndSeedAsync(string admin)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = Template, Pooling = false }.ConnectionString;
        var services = new ServiceCollection();
        services.AddDataAccess(connectionString);
        services.AddEntityFrameworkNpgsql();
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>())
            .UseInternalServiceProvider(provider)
            .Options);

        // Disposing the provider disposes its data source, which closes every connection to the template.
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
    }

    private static void DropTemplate(string admin)
    {
        try
        {
            ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{Template}\" WITH (FORCE)").GetAwaiter().GetResult();
        }
        catch (NpgsqlException)
        {
            // Testcontainers may already have stopped its container; it removes the template with it.
        }
    }

    private static async Task ExecuteAsync(string admin, string sql)
    {
        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
