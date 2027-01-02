using G54.DAL;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Migration <c>RevokeSystemAdminDecisionPermissions</c> on real PostgreSQL: an upgraded database loses exactly the decision
/// grants of the administrator, without the development seed, and a rollback gives them back.
/// </summary>
public sealed class RevokeSystemAdminDecisionPostgresTests(OrganizationAccessDatabaseFixture fixture) : IClassFixture<OrganizationAccessDatabaseFixture>
{
    private const string PreviousMigration = "20261223114226_ImportBatchDataCoverage";
    private static readonly string[] Decisions =
        [.. DatabaseSeeder.SystemAdminExcludedPermissions.Except(["FULL_ACCESS", "DEPARTMENT_MANAGE", "EMPLOYEE_MANAGE", "JOB_POSITION_MANAGE", "WORK_TYPE_APPROVE", "CUSTOMER_CONTACT"])];

    [PostgresFact]
    public async Task AnUpgradeTakesOnlyTheDecisionsFromTheAdministrator()
    {
        await MigrateAsync(PreviousMigration);
        await using (var connection = await OpenAsync())
        {
            await using var grant = new NpgsqlCommand("""
                INSERT INTO permission (id, code, name, resource, action)
                SELECT gen_random_uuid(), c, c, lower(c), 'test' FROM unnest(@codes || ARRAY['VERIFICATION_READ']) c ON CONFLICT (code) DO NOTHING;
                INSERT INTO role_permission (role_id, permission_id, scope)
                SELECT r.id, p.id, 'All' FROM role r CROSS JOIN permission p
                WHERE r.code IN ('SYSTEM_ADMIN', 'BRANCH_MANAGER') AND p.code = ANY(@codes || ARRAY['VERIFICATION_READ'])
                ON CONFLICT DO NOTHING;
                """, connection);
            grant.Parameters.AddWithValue("codes", Decisions);
            await grant.ExecuteNonQueryAsync();
        }

        Assert.Equal(14, Decisions.Length);
        Assert.Equal((14L, 1L, 14L), await CountAsync());

        await MigrateAsync();
        Assert.Equal((0L, 1L, 14L), await CountAsync());

        await MigrateAsync(PreviousMigration);
        Assert.Equal((14L, 1L, 14L), await CountAsync());
    }

    /// <summary>Decisions of the administrator, its read grant, decisions of the branch manager.</summary>
    private async Task<(long, long, long)> CountAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FILTER (WHERE r.code = 'SYSTEM_ADMIN' AND p.code = ANY(@codes)),
                   count(*) FILTER (WHERE r.code = 'SYSTEM_ADMIN' AND p.code = 'VERIFICATION_READ'),
                   count(*) FILTER (WHERE r.code = 'BRANCH_MANAGER' AND p.code = ANY(@codes))
            FROM role_permission rp JOIN role r ON r.id = rp.role_id JOIN permission p ON p.id = rp.permission_id
            """, connection);
        command.Parameters.AddWithValue("codes", Decisions);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    private async Task MigrateAsync(string? target = null)
    {
        await using var scope = fixture.Provider!.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>().MigrateAsync(target);
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }
}
