using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Migration <c>RenameBranchesAndRemoveUnusedTeams</c> on its own database: the bootstrap department becomes the head office and back,
/// and the branches, transaction offices and teams of the seed keep their names (decision of 25/12/2026).
/// </summary>
public sealed class HeadOfficeMigrationPostgresTests
{
    [PostgresFact]
    public async Task TheBootstrapDepartmentBecomesTheHeadOffice_AndTheOtherUnitsAreKept()
    {
        var admin = TestPostgres.AdminConnectionString!;
        var database = $"g54_hq_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\"");
        var connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var provider = new ServiceCollection().AddFixtureDataAccess(connectionString).BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var migrator = scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>();
            const string previous = "20261221015257_KpiCalculationPhase2HistorySnapshotSignedActual";
            await migrator.MigrateAsync(previous);
            await ExecuteAsync(connectionString, """
                DELETE FROM department;
                INSERT INTO department (code, name, level_type, status) VALUES
                  ('DEV_ADMIN', 'Development Administration', 'DEPARTMENT', 'ACTIVE'),
                  ('CN-HN', 'Chi nhánh Phố Cổ', 'BRANCH', 'ACTIVE'),
                  ('CN-HN-PGD-CB', 'PGD Cửa Bắc', 'DEPARTMENT', 'ACTIVE'),
                  ('CN-HN-TS-T1', 'Team 1', 'TEAM', 'ACTIVE');
                """);
            string[] kept =
            [
                "CN-HN=Chi nhánh Phố Cổ/BRANCH",
                "CN-HN-PGD-CB=PGD Cửa Bắc/DEPARTMENT",
                "CN-HN-TS-T1=Team 1/TEAM",
            ];

            await migrator.MigrateAsync("20261221141636_RenameBranchesAndRemoveUnusedTeams");
            Assert.Equal([.. kept, "HQ=Hội sở/BRANCH"], await UnitsAsync(connectionString));

            await migrator.MigrateAsync(previous);
            Assert.Equal([.. kept, "DEV_ADMIN=Development Administration/DEPARTMENT"], await UnitsAsync(connectionString));
        }
        finally
        {
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> UnitsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT code || '=' || name || '/' || level_type FROM department ORDER BY code COLLATE \"C\"", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}
