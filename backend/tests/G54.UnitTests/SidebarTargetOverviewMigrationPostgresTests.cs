using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Runs <c>ReplaceTargetOverviewSidebarItem</c> on PostgreSQL against saved sidebar configurations: the department
/// manager's old target overview becomes the employee targets, every other role loses it, and Down gives the department
/// manager the old id back. Skips when no Postgres is available (see <see cref="TestPostgres"/>).
/// </summary>
public sealed class SidebarTargetOverviewMigrationPostgresTests : IAsyncLifetime
{
    private const string Migration = "20261215010000_ReplaceTargetOverviewSidebarItem";
    private const string PreviousMigration = "20261213162400_AddTargetPlanVersionDepartment";

    private string _database = null!;
    private string _connectionString = null!;
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_sidebar_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        _connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString;
        var services = new ServiceCollection();
        services.AddDataAccess(_connectionString);
        _provider = services.BuildServiceProvider();
        await MigrateAsync(PreviousMigration);
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    [PostgresFact]
    public async Task TheDepartmentManagerGetsTheEmployeeTargets_OthersLoseTheOldOverview_AndDownRestoresIt()
    {
        await ExecuteAsync("""
            DELETE FROM sidebar_configurations;
            INSERT INTO sidebar_configurations (id, role, item_ids, routes, version, created_at, is_deleted) VALUES
                (gen_random_uuid(), 'departmentManager', ARRAY['overview','targetOverview','appeals'], '{"targetOverview":"/x"}', 1, now(), false),
                (gen_random_uuid(), 'branchManager', ARRAY['overview','targetPlan','targetOverview','appeals'], '{}', 1, now(), false),
                (gen_random_uuid(), 'employee', ARRAY['overview','myTargets'], '{}', 1, now(), false);
            """);

        await MigrateAsync(Migration);

        Assert.Equal(
            ["branchManager=overview,targetPlan,appeals|{}|2", "departmentManager=overview,targetAllocation,appeals|{}|2", "employee=overview,myTargets|{}|1"],
            await QueryAsync("SELECT role || '=' || array_to_string(item_ids, ',') || '|' || routes::text || '|' || version FROM sidebar_configurations ORDER BY role"));

        await MigrateAsync(PreviousMigration);

        Assert.Equal(
            ["overview,targetOverview,appeals"],
            await QueryAsync("SELECT array_to_string(item_ids, ',') FROM sidebar_configurations WHERE role = 'departmentManager'"));
    }

    private async Task MigrateAsync(string target)
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(target);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<List<string>> QueryAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }
}
