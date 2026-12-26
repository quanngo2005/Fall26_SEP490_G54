using G54.BLL.Dtos.Campaign;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Migration <c>AddCampaignTargetValue</c> on a database that already holds a campaign, then the campaign figures and the
/// generated code on real PostgreSQL.
/// </summary>
public sealed class CampaignTargetPostgresTests
{
    private const string PreviousMigration = "20261224210000_RevokeSystemAdminDecisionPermissions";
    private static readonly Guid Objective = Guid.NewGuid();
    private static readonly Guid Campaign = Guid.NewGuid();
    private static readonly Guid WorkType = Guid.NewGuid();
    private static readonly Guid Employee = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();

    [PostgresFact]
    public async Task AnUpgradedDatabaseKeepsItsCampaignsAndServesTheNewFigures()
    {
        var admin = TestPostgres.AdminConnectionString!;
        var database = $"g54_campaign_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\"");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var provider = new ServiceCollection().AddFixtureDataAccess(connection, audit: false).BuildServiceProvider();
            await MigrateAsync(provider, PreviousMigration);
            await ExecuteAsync(connection, $"""
                INSERT INTO department (id, code, name, level_type, status) VALUES ('{Objective}', 'D', 'D', 'BRANCH', 'ACTIVE');
                INSERT INTO job_position (id, code, title, status) VALUES ('{Objective}', 'P', 'P', 'ACTIVE');
                INSERT INTO employee (id, employee_code, full_name, email, department_id, job_position_id, status)
                VALUES ('{Employee}', 'E1', 'E1', 'e1@bank.com', '{Objective}', '{Objective}', 'ACTIVE');
                INSERT INTO account (id, employee_id, username, password_hash) VALUES ('{Account}', '{Employee}', 'e1', 'x');
                INSERT INTO work_type (id, code, name, status) VALUES ('{WorkType}', 'WT', 'WT', 'ACTIVE');
                INSERT INTO business_objective (id, code, name, start_date, end_date, status)
                VALUES ('{Objective}', 'O', 'O', '2027-01-01', '2027-12-31', 'ACTIVE');
                INSERT INTO business_campaign (id, business_objective_id, code, name, start_date, end_date, status)
                VALUES ('{Campaign}', '{Objective}', 'CMP-OLD', 'Old', '2027-01-01', '2027-03-31', 'RUNNING');
                INSERT INTO campaign_customer (id, business_campaign_id, customer_cif, customer_name, assignee_employee_id, contact_status, call_answered)
                SELECT gen_random_uuid(), '{Campaign}', 'C' || n, 'C' || n, CASE WHEN n < 5 THEN '{Employee}'::uuid END, s::campaign_contact_status, a
                FROM (VALUES (1, 'CLOSED', NULL::boolean), (2, 'CALLED', TRUE), (3, 'CALLED', FALSE), (4, 'CALLED', NULL), (5, 'NOT_CONTACTED', NULL)) v(n, s, a);
                """);

            await MigrateAsync(provider, null);
            foreach (var refused in new[] { "0", "-5" })
            {
                Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(
                    () => ExecuteAsync(connection, $"UPDATE business_campaign SET target_value = {refused}"))).SqlState);
            }

            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var list = await Service(db).GetCampaignsAsync(null, null, null, 1, 10, Account);
                var row = Assert.Single(list.Campaigns.Items);
                Assert.Equal((5, 2, 1, 40m), (row.CustomerTotal, row.CustomerHandled, row.CustomerClosed, row.ProgressPercent));
                Assert.Null(row.TargetValue);
                var detail = await Service(db).GetCampaignByIdAsync(Campaign, Account);
                Assert.Equal((40m, 2, 0), (detail.Metrics.ProgressPercent, detail.Metrics.CustomerHandled, detail.Metrics.CustomerVerified));

                var customers = await new CampaignCustomerService(db, TimeProvider.System, CampaignTestAccess.All(db))
                    .ListAsync(Campaign, null, null, null, false, 1, 10, Account);
                var assignee = Assert.Single(customers.Summary.ByAssignee);
                Assert.Equal((4, 2, 1), (assignee.Assigned, assignee.Handled, assignee.Closed));
                Assert.Equal(2, Assert.Single(await new MyCampaignService(db, null!).GetMyCampaignsAsync(Account)).Handled);
            }

            // Three requests race for the same first number: each one gets its own.
            var codes = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
            {
                await using var scope = provider.CreateAsyncScope();
                var created = await Service(scope.ServiceProvider.GetRequiredService<AppDbContext>()).CreateCampaignAsync(
                    new CreateCampaignRequestDto(Objective, "New", null, new DateOnly(2027, 2, 1), new DateOnly(2027, 2, 28), [WorkType], [Employee], 12.5m),
                    Account);
                Assert.Equal(12.5m, created.TargetValue);
                return created.Code;
            }));
            Assert.Equal(["CMP-2027-001", "CMP-2027-002", "CMP-2027-003"], codes.Order(StringComparer.Ordinal));
        }
        finally
        {
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    private static CampaignService Service(AppDbContext db) =>
        new(db, NullLogger<CampaignService>.Instance, TimeProvider.System, CampaignTestAccess.All(db));

    private static async Task MigrateAsync(ServiceProvider provider, string? target)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>().MigrateAsync(target);
    }

    private static async Task ExecuteAsync(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, db);
        await command.ExecuteNonQueryAsync();
    }
}
