using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

/// <summary>P6-N10, TC-S02: migration <c>ImportBatchDataCoverage</c> up, down and up again on real PostgreSQL with rows in place.</summary>
public sealed class ImportBatchCoveragePostgresTests
{
    private const string PreviousMigration = "20261222112214_KpiCalculationPhase5Evaluation";
    private const string CoverageMigration = "20261223114226_ImportBatchDataCoverage";

    [PostgresFact]
    public async Task OldBatchesStayUnconfirmedAndOnlyImportBatchChanges()
    {
        var admin = TestPostgres.AdminConnectionString!;
        var database = $"g54_s2_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\"");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await MigrateAsync(connection, PreviousMigration);
            var (department, batch) = (Guid.NewGuid(), Guid.NewGuid());
            await ExecuteAsync(connection, $"""
                INSERT INTO department (id, code, name, level_type, status) VALUES ('{department}', 'S2', 'S2', 'BRANCH', 'ACTIVE');
                INSERT INTO import_batch (id, file_name, total_rows, imported_rows, duplicate_rows, error_rows, imported_by, imported_at)
                VALUES ('{batch}', 'old.xlsx', 3, 3, 0, 0, '{Guid.NewGuid()}', now());
                """);
            var before = await SchemaAsync(connection);

            await MigrateAsync(connection, CoverageMigration);
            Assert.Equal(
                ["import_batch.covered_department_id", "import_batch.data_complete_through"],
                (await SchemaAsync(connection)).Except(before).Order(StringComparer.Ordinal));
            Assert.Equal(1L, await ScalarAsync(connection, "SELECT count(*) FROM import_batch WHERE data_complete_through IS NULL AND covered_department_id IS NULL AND total_rows = 3"));

            // The day and the unit only make sense together, and the unit must exist.
            await RefusedAsync(connection, "UPDATE import_batch SET data_complete_through = '2027-01-15'", PostgresErrorCodes.CheckViolation);
            await RefusedAsync(connection, $"UPDATE import_batch SET covered_department_id = '{department}'", PostgresErrorCodes.CheckViolation);
            await RefusedAsync(connection, $"UPDATE import_batch SET data_complete_through = '2027-01-15', covered_department_id = '{Guid.NewGuid()}'", PostgresErrorCodes.ForeignKeyViolation);
            await ExecuteAsync(connection, $"UPDATE import_batch SET data_complete_through = '2027-01-15', covered_department_id = '{department}'");

            await MigrateAsync(connection, PreviousMigration);
            Assert.Equal(before, await SchemaAsync(connection));
            await MigrateAsync(connection, CoverageMigration);
            Assert.Equal(1L, await ScalarAsync(connection, "SELECT count(*) FROM import_batch WHERE total_rows = 3 AND data_complete_through IS NULL"));
        }
        finally
        {
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    private static async Task MigrateAsync(string connection, string target)
    {
        await using var provider = new ServiceCollection().AddFixtureDataAccess(connection).BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task RefusedAsync(string connection, string sql, string state) =>
        Assert.Equal(state, (await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql))).SqlState);

    private static async Task<string[]> SchemaAsync(string connection) =>
        (string[])(await ScalarAsync(connection, "SELECT array_agg(table_name || '.' || column_name ORDER BY table_name || '.' || column_name) FROM information_schema.columns WHERE table_schema = 'public'"))!;

    private static async Task<object?> ScalarAsync(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, db);
        return await command.ExecuteScalarAsync();
    }

    private static async Task ExecuteAsync(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, db);
        await command.ExecuteNonQueryAsync();
    }
}
