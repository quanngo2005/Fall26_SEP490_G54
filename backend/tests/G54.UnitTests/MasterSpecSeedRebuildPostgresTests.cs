using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

/// <summary>Master Spec checks that rebuild a whole database; apart from the read checks so both classes run in parallel.</summary>
[Trait("CiPart", "Seed")]
public sealed class MasterSpecSeedRebuildPostgresTests
{
    /// <summary>
    /// T27: the database seeded for this run and one seeded again from the same input hold the same business data. Each table is compared as its
    /// rows sorted as JSON, without these technical fields: row IDs and the links to rows the services create with new
    /// IDs (customer, Actual of a credit, evaluation of a contribution), and machine-clock timestamps (created_at,
    /// updated_at, recorded_at).
    /// </summary>
    [PostgresFact]
    public async Task TwoFreshDatabasesFromTheSameInputHoldTheSameBusinessData()
    {
        const string Fingerprint = """
            SELECT x.name || ' ' || x.n || ' ' || x.hash
            FROM (
                SELECT 'work' AS name, count(*) AS n, md5(string_agg(j, '|' ORDER BY j)) AS hash FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM work t) r
                UNION ALL SELECT 'imported_transaction', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM imported_transaction t) r
                UNION ALL SELECT 'target_assignment', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM target_assignment t) r
                UNION ALL SELECT 'actual_progress', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM actual_progress t) r
                UNION ALL SELECT 'work_result_item', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM work_result_item t) r
                UNION ALL SELECT 'customer', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM customer t) r
                UNION ALL SELECT 'customer_kpi_credit', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM customer_kpi_credit t) r
                UNION ALL SELECT 'performance_evaluation', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM performance_evaluation t) r
                UNION ALL SELECT 'performance_contribution', count(*), md5(string_agg(j, '|' ORDER BY j)) FROM (SELECT (to_jsonb(t) - ARRAY['id', 'customer_id', 'actual_progress_id', 'performance_evaluation_id', 'created_at', 'updated_at', 'recorded_at'])::text AS j FROM performance_contribution t) r
            ) x
            ORDER BY x.name
            """;
        var first = new OperationalSeedDatabaseFixture();
        var second = new OperationalSeedDatabaseFixture { Fresh = true };
        try
        {
            await Task.WhenAll(first.InitializeAsync(), second.InitializeAsync());
            Assert.Equal(await ReadAsync(first.ConnectionString), await ReadAsync(second.ConnectionString));
        }
        finally
        {
            await first.DisposeAsync();
            await second.DisposeAsync();
        }

        static async Task<List<string>> ReadAsync(string connectionString)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(Fingerprint, connection);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync())
            {
                rows.Add(reader.GetString(0));
            }

            return rows;
        }
    }

    [PostgresFact]
    public async Task OperationalReseedAfterAMigrationRollbackRestoresTheMasterSpecRows()
    {
        // Rolling back past CampaignLeadWorks drops business_campaign.created_by and past AddEmployeeTargetAckAndChangeLog
        // turns BALANCE into SUM; the operational reseed (files 05-07) must still run and repair its own rows.
        var rollbackFixture = new OperationalSeedDatabaseFixture();
        try
        {
            await rollbackFixture.InitializeAsync();
            await using var scope = rollbackFixture.Provider!.CreateAsyncScope();
            var migrator = scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>();
            await using var connection = new NpgsqlConnection(rollbackFixture.ConnectionString);
            await connection.OpenAsync();
            await using (var prepare = new NpgsqlCommand("""
                CREATE TEMP TABLE roster_positions AS
                SELECT e.id, p.code FROM employee e JOIN job_position p ON p.id = e.job_position_id;
                """, connection))
            {
                await prepare.ExecuteNonQueryAsync();
            }

            await rollbackFixture.MoveEmployeesToStaffPositionAsync();
            await rollbackFixture.SuspendPhase2RollbackBlockersAsync();
            await migrator.MigrateAsync("20261027120000_SeedOrganizationReadAccess");
            await migrator.MigrateAsync();
            await using (var restore = new NpgsqlCommand("""
                UPDATE employee e SET job_position_id = p.id
                FROM roster_positions roster JOIN job_position p ON p.code = roster.code
                WHERE e.id = roster.id AND e.job_position_id <> p.id;
                """, connection))
            {
                await restore.ExecuteNonQueryAsync();
            }

            await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync("demo-password-hash");
            await rollbackFixture.RestorePhase2RollbackBlockersAsync();

            await using var check = new NpgsqlCommand("""
                SELECT (SELECT count(*) FROM business_campaign WHERE code LIKE 'CMP-HN-%' AND created_by IS NULL) || '/' ||
                       (SELECT aggregation_type::text FROM kpi_definition WHERE code = 'KPI_LOAN_OUTSTANDING') || '/' ||
                       (SELECT count(*) FROM business_campaign WHERE code LIKE 'CMP-HN-%')
                """, connection);
            // 2025-Q1 .. 2027-Q1 = 9 quarters x 4 departments, and the plan of the next quarter
            Assert.Equal("0/BALANCE/37", (string?)await check.ExecuteScalarAsync());
        }
        finally
        {
            await rollbackFixture.DisposeAsync();
        }
    }
}
