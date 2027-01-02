using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Dtos.Campaign;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Migrations <c>AddCampaignTargetValue</c>, <c>AddCampaignCustomerLost</c> and <c>AllowCampaignCustomerWithoutCif</c> on a database that already holds a campaign,
/// then the campaign figures, the generated code, the unsuccessful customers and the customers without a CIF on real PostgreSQL.
/// </summary>
public sealed class CampaignTargetPostgresTests
{
    private const string PreviousMigration = "20261224210000_RevokeSystemAdminDecisionPermissions";
    private const string TargetValueMigration = "20261226125907_AddCampaignTargetValue";
    private const string LostMigration = "20261226164048_AddCampaignCustomerLost";
    private static readonly Guid Objective = Guid.NewGuid();
    private static readonly Guid Campaign = Guid.NewGuid();
    private static readonly Guid WorkType = Guid.NewGuid();
    private static readonly Guid Employee = Guid.NewGuid();
    private static readonly Guid Account = Guid.NewGuid();

    private static readonly string[][] ImportRows =
    [
        ["Customer CIF", "Tên khách hàng", "Số điện thoại"],
        ["", "Khớp số điện thoại", "+84 900 000 001"],
        ["c1", "Khớp CIF", ""],
    ];

    private static readonly string CampaignSql = $"""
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
        """;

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
            await ExecuteAsync(connection, CampaignSql);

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

                var customers = await new CampaignCustomerService(db, CampaignTestAccess.All(db), TimeProvider.System, Options.Create(new SystemParametersOptions()))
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

    [PostgresFact]
    public async Task AnUnsuccessfulCustomerIsStoredCountedAndKeptByARollback()
    {
        var admin = TestPostgres.AdminConnectionString!;
        var database = $"g54_campaign_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\"");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var provider = new ServiceCollection().AddFixtureDataAccess(connection, audit: false).BuildServiceProvider();
            await MigrateAsync(provider, TargetValueMigration);
            await ExecuteAsync(connection, CampaignSql + $"""
                INSERT INTO participant (id, business_campaign_id, employee_id) VALUES (gen_random_uuid(), '{Campaign}', '{Employee}');
                INSERT INTO campaign_work_type (id, business_campaign_id, work_type_id) VALUES (gen_random_uuid(), '{Campaign}', '{WorkType}');
                INSERT INTO work (id, work_type_id, business_campaign_id, assignee_employee_id, created_by, code, title, status)
                VALUES ('{Campaign}', '{WorkType}', '{Campaign}', '{Employee}', '{Employee}', 'W1', 'W1', 'IN_PROGRESS');
                UPDATE campaign_customer SET work_id = '{Campaign}' WHERE customer_cif = 'C3';
                """);

            await MigrateAsync(provider, null);
            // The upgrade closed the Work nobody had agreed to; this customer keeps one, as a customer whose Work has a code does.
            await ExecuteAsync(connection, $"UPDATE work SET status = 'IN_PROGRESS', outcome = NULL, completed_at = NULL; UPDATE campaign_customer SET work_id = '{Campaign}' WHERE customer_cif = 'C3'; DELETE FROM work_activity");
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(
                () => ExecuteAsync(connection, "UPDATE campaign_customer SET lost_reason = 'BORED' WHERE customer_cif = 'C3'"))).SqlState);

            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var missed = await db.CampaignCustomers.AsNoTracking().SingleAsync(c => c.CustomerCif == "C3");
                var lost = await new MyCampaignService(db, null!).UpdateContactAsync(Campaign, missed.Id, Account,
                    new UpdateCampaignCustomerContactRequestDto("LOST", null, null, null, null, "Gọi 5 lần", "UNREACHABLE"));
                Assert.Equal(("LOST", "CANCELLED", "Gọi 5 lần"), (lost.ContactStatus, lost.WorkStatus, lost.LostNote));
                Assert.Equal(1, await db.WorkActivities.CountAsync(a => a.WorkId == Campaign));

                // Handled 2 -> 3, closed still 1, and LOST sorts after CLOSED.
                var row = Assert.Single((await Service(db).GetCampaignsAsync(null, null, null, 1, 10, Account)).Campaigns.Items);
                Assert.Equal((5, 3, 1, 60m), (row.CustomerTotal, row.CustomerHandled, row.CustomerClosed, row.ProgressPercent));
                Assert.Equal("LOST", (await new MyCampaignService(db, null!).GetMyCustomersAsync(Campaign, Account, null, null, 1, 10)).Items[^1].ContactStatus);

                var manager = new CampaignCustomerService(db, CampaignTestAccess.All(db), TimeProvider.System, Options.Create(new SystemParametersOptions()));
                Assert.Equal(1, (await manager.AllocateAsync(Campaign, "LOAD_BALANCING", null, Account)).AssignedCount);
                var list = await manager.ListAsync(Campaign, null, "LOST", null, false, 1, 10, Account);
                Assert.Equal("UNREACHABLE", Assert.Single(list.Page.Items).LostReason);
                Assert.Equal(1, list.Summary.ByLostReason.Single(r => r.Status == "UNREACHABLE").Count);
                Assert.Equal(1, list.Summary.ByLostReason.Sum(r => r.Count));
            }

            var blocked = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(provider, TargetValueMigration));
            Assert.Contains("LOST", blocked.MessageText, StringComparison.Ordinal);
            await ExecuteAsync(connection, "DELETE FROM campaign_customer WHERE contact_status = 'LOST'");
            await MigrateAsync(provider, TargetValueMigration);
            await MigrateAsync(provider, null); // the label is still there and does not stop the second upgrade
        }
        finally
        {
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    [PostgresFact]
    public async Task ACustomerWithoutACifIsUniqueByPhoneGetsItsCifAtCloseAndBlocksARollback()
    {
        var admin = TestPostgres.AdminConnectionString!;
        var database = $"g54_campaign_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\"");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var provider = new ServiceCollection().AddFixtureDataAccess(connection, audit: false).BuildServiceProvider();
            await MigrateAsync(provider, LostMigration);
            await ExecuteAsync(connection, CampaignSql + $"""
                INSERT INTO participant (id, business_campaign_id, employee_id) VALUES (gen_random_uuid(), '{Campaign}', '{Employee}');
                INSERT INTO campaign_work_type (id, business_campaign_id, work_type_id) VALUES (gen_random_uuid(), '{Campaign}', '{WorkType}');
                """);
            await MigrateAsync(provider, null);

            Task InsertAsync(string cif, string phone) => ExecuteAsync(connection,
                $"INSERT INTO campaign_customer (id, business_campaign_id, customer_cif, customer_name, phone) VALUES (gen_random_uuid(), '{Campaign}', {cif}, 'K', {phone})");
            await InsertAsync("NULL", "'0900000001'");
            await InsertAsync("NULL", "'0900000002'");
            await InsertAsync("'C6'", "'0900000001'"); // a customer with a CIF may share the number
            Assert.Equal("uq_campaign_customer_phone_without_cif",
                (await Assert.ThrowsAsync<PostgresException>(() => InsertAsync("NULL", "'0900000001'"))).ConstraintName);
            Assert.Equal("ck_campaign_customer_cif_or_phone",
                (await Assert.ThrowsAsync<PostgresException>(() => InsertAsync("NULL", "NULL"))).ConstraintName);

            List<Guid> withoutCif;
            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var import = new CampaignCustomerImportService(new UnitOfWork(db), db, new ClosedXmlSheetReader(),
                    Options.Create(new SystemParametersOptions()), CampaignTestAccess.All(db));
                using var book = new XLWorkbook();
                book.AddWorksheet("Data").Cell(1, 1).InsertData(ImportRows);
                using var file = new MemoryStream();
                book.SaveAs(file);
                file.Position = 0;
                var imported = await import.CommitAsync(Campaign, file, Account, default);
                Assert.Equal((0, 1), (imported.Created, imported.Updated)); // C1 is closed, so its row is left alone

                var manager = new CampaignCustomerService(db, CampaignTestAccess.All(db), TimeProvider.System, Options.Create(new SystemParametersOptions()));
                Assert.Equal(4, (await manager.AllocateAsync(Campaign, "ROUND_ROBIN", null, Account)).AssignedCount);
                var list = await manager.ListAsync(Campaign, "0900000001", null, null, false, 1, 10, Account);
                Assert.Equal(["C6", null], list.Page.Items.Select(c => c.CustomerCif));
                withoutCif = await db.CampaignCustomers.Where(c => c.CustomerCif == null).Select(c => c.Id).ToListAsync();
                Assert.Equal(2, withoutCif.Count);
                Assert.Empty(await db.Works.Where(w => w.BusinessCampaignId == Campaign && w.Code.StartsWith("TSK-")).ToListAsync());
            }

            await ExecuteAsync(connection, CustomerCareBackfill.Sql);

            // Two customers are closed with the same new CIF at the same time: one gets it, the other is refused.
            var closed = await Task.WhenAll(withoutCif.Select(async (id, i) =>
            {
                await using var scope = provider.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var request = new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null, [$"TX{i}"], CustomerCif: "NEW1");
                try
                {
                    return (await new MyCampaignService(db, new WorkTransactionService(db, TimeProvider.System))
                        .UpdateContactAsync(Campaign, id, Account, request)).CustomerCif;
                }
                catch (ConflictException ex)
                {
                    return ex.ErrorCode;
                }
            }));
            Assert.Equal([ErrorCodes.CampaignCustomerCifTaken, "NEW1"], closed.Order(StringComparer.Ordinal));
            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var winner = await db.CampaignCustomers.Include(c => c.Work).Include(c => c.Customer).SingleAsync(c => c.CustomerCif == "NEW1");
                Assert.Equal(("NEW1", WorkStatus.Submitted, "NEW1"), (winner.Work!.CustomerCif, winner.Work.Status, winner.Customer!.Cif));
                Assert.Equal(CampaignContactStatus.NotContacted, (await db.CampaignCustomers.SingleAsync(c => c.CustomerCif == null)).ContactStatus);
                Assert.Equal(1, await db.WorkTransactions.CountAsync());
            }

            // Two open works are corrected to the same CIF at the same time: one gets it, the other changes nothing.
            List<(Guid Work, Guid Assignee)> open;
            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var agreeing = await db.CampaignCustomers
                    .Where(c => c.WorkId == null && c.AssigneeEmployeeId == Employee && c.CustomerCif != null && c.ContactStatus == CampaignContactStatus.NotContacted)
                    .OrderBy(c => c.CustomerCif).Select(c => c.Id).Take(2).ToListAsync();
                foreach (var id in agreeing)
                {
                    await new MyCampaignService(db, null!).UpdateContactAsync(Campaign, id, Account, new UpdateCampaignCustomerContactRequestDto("CLOSED", null, null, null));
                }

                var works = await db.CampaignCustomers.Where(c => c.WorkId != null && c.CustomerCif != null && c.CustomerCif != "NEW1")
                    .OrderBy(c => c.CustomerCif).Select(c => new { c.WorkId, c.Work!.AssigneeEmployeeId }).Take(2).ToListAsync();
                open = [.. works.Select(w => (w.WorkId!.Value, w.AssigneeEmployeeId))];
                Assert.Equal(2, open.Count);
            }

            var corrected = await Task.WhenAll(open.Select(async w =>
            {
                await using var scope = provider.CreateAsyncScope();
                var service = new WorkTransactionService(scope.ServiceProvider.GetRequiredService<AppDbContext>(), TimeProvider.System);
                try
                {
                    return (await service.CorrectCustomerCifAsync(w.Work, w.Assignee, new CorrectCustomerCifRequestDto("NEW2", "Gõ nhầm"))).WorkId.ToString();
                }
                catch (ConflictException ex)
                {
                    return ex.ErrorCode;
                }
            }));
            Assert.Single(corrected, ErrorCodes.CampaignCustomerCifTaken);
            await using (var scope = provider.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var changed = await db.CampaignCustomers.Include(c => c.Work).SingleAsync(c => c.CustomerCif == "NEW2");
                Assert.Equal("NEW2", changed.Work!.CustomerCif);
                Assert.Equal(1, await db.Works.CountAsync(w => w.CustomerCif == "NEW2"));
                Assert.Equal(1, await db.WorkActivities.CountAsync(a => a.Action == "CIF_CORRECTED"));
            }

            var blocked = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(provider, LostMigration));
            Assert.Contains("chưa có CIF", blocked.MessageText, StringComparison.Ordinal);
            await ExecuteAsync(connection, "DELETE FROM campaign_customer WHERE customer_cif IS NULL");
            await MigrateAsync(provider, LostMigration);
            Assert.Equal(PostgresErrorCodes.NotNullViolation,
                (await Assert.ThrowsAsync<PostgresException>(() => InsertAsync("NULL", "'0900000009'"))).SqlState);
            await MigrateAsync(provider, null);
        }
        finally
        {
            await ExecuteAsync(admin, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }

    [PostgresFact]
    public async Task ACustomerIsHeldByOneEmployeeWhenRequestsOverlap()
    {
        var admin = TestPostgres.AdminConnectionString!;
        var database = $"g54_campaign_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{database}\"");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            await using var provider = new ServiceCollection().AddFixtureDataAccess(connection, audit: false).BuildServiceProvider();
            await MigrateAsync(provider, null);
            var other = Guid.NewGuid();
            await ExecuteAsync(connection, CampaignSql + $"""
                INSERT INTO employee (id, employee_code, full_name, email, department_id, job_position_id, status)
                VALUES ('{other}', 'E2', 'E2', 'e2@bank.com', '{Objective}', '{Objective}', 'ACTIVE');
                INSERT INTO participant (id, business_campaign_id, employee_id) VALUES
                    (gen_random_uuid(), '{Campaign}', '{Employee}'), (gen_random_uuid(), '{Campaign}', '{other}');
                INSERT INTO campaign_work_type (id, business_campaign_id, work_type_id) VALUES (gen_random_uuid(), '{Campaign}', '{WorkType}');
                """);

            async Task<T> InScopeAsync<T>(Func<AppDbContext, Task<T>> action)
            {
                await using var scope = provider.CreateAsyncScope();
                return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
            }

            await ExecuteAsync(connection, CustomerCareBackfill.Sql);
            var ids = await InScopeAsync(db => db.CampaignCustomers.ToDictionaryAsync(c => c.CustomerCif!, c => c.Id));
            Task<string> UpdateAsync(string cif, string status, string? lostReason = null) => InScopeAsync(async db =>
            {
                try
                {
                    return (await new MyCampaignService(db, null!).UpdateContactAsync(Campaign, ids[cif], Account,
                        new UpdateCampaignCustomerContactRequestDto(status, false, null, null, null, null, lostReason))).ContactStatus;
                }
                catch (AppException ex)
                {
                    return ex.ErrorCode;
                }
            });

            // C2 is being moved to someone else: the update of the employee who held it waits, then no longer finds it.
            await using (var manager = new NpgsqlConnection(connection))
            {
                await manager.OpenAsync();
                await using var moving = await manager.BeginTransactionAsync();
                await using var move = new NpgsqlCommand($"UPDATE campaign_customer SET assignee_employee_id = '{other}' WHERE id = '{ids["C2"]}'", manager, moving);
                await move.ExecuteNonQueryAsync();
                var late = UpdateAsync("C2", "LOST", "REFUSED");
                await Task.Delay(500);
                Assert.False(late.IsCompleted);
                await moving.CommitAsync();
                Assert.Equal(ErrorCodes.NotFound, await late);
            }

            // Every missed call is counted, and only one of two final results is taken.
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => UpdateAsync("C3", "CALLED")));
            var results = await Task.WhenAll(UpdateAsync("C4", "LOST", "REFUSED"), UpdateAsync("C4", "LOST", "NOT_ELIGIBLE"));
            Assert.Equal([ErrorCodes.CampaignCustomerClosed, "LOST"], results.Order(StringComparer.Ordinal));

            // Two managers allocate at once: the customer goes to one employee, once.
            var allocated = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => InScopeAsync(db =>
                new CampaignCustomerService(db, CampaignTestAccess.All(db), TimeProvider.System, Options.Create(new SystemParametersOptions())).AllocateAsync(Campaign, null, null, Account))));
            Assert.Equal([0, 1], allocated.Select(a => a.AssignedCount).Order());

            var rows = await InScopeAsync(db => db.CampaignCustomers.AsNoTracking().ToDictionaryAsync(c => c.CustomerCif!));
            Assert.Equal((other, CampaignContactStatus.Called), (rows["C2"].AssigneeEmployeeId, rows["C2"].ContactStatus));
            Assert.Equal(4, rows["C3"].MissedCallCount);
            Assert.NotNull(rows["C5"].AssigneeEmployeeId);
            Assert.Null(rows["C5"].WorkId);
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
