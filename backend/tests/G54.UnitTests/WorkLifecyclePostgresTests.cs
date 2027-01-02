using G54.BLL.Common;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Verification;
using G54.BLL.Dtos.Work;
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
using static G54.UnitTests.KpiCalcPhase3LedgerTests;
using static G54.UnitTests.WorkBaselineLedgerTests;

namespace G54.UnitTests;

public sealed class WorkLifecyclePostgresTests : IAsyncLifetime
{
    private const string BeforePhase3 = "20261228100833_AddTransactionReview";
    private const string BeforeOutcome = "20261229165019_AddVerificationResubmit";
    private const string BeforeCreationSource = "20261229173324_AddWorkOutcome";
    private const string BeforeCustomerContact = "20261229185100_AddWorkCreationSource";

    private readonly string _database = $"g54_lifecycle_{Guid.NewGuid():N}";
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        await TestPostgres.CreateMigratedDatabaseAsync(_database);
        _provider = new ServiceCollection()
            .AddFixtureDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString, audit: false)
            .BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    // §7 · the return keeps its deadline and reason; rows from before the migration keep both empty.
    [PostgresFact]
    public async Task Return_StoresDeadlineAndReason_AndOldRowsStayEmpty()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day);
        var permissions = new FakePermissionService(null, new UserPermissionDto("verification", "decide", "All"));
        await new VerificationService(db, NullLogger<VerificationService>.Instance, Clock, permissions).SubmitDecisionAsync(
            submission,
            await db.Accounts.Select(a => a.Id).SingleAsync(),
            new SubmitVerificationDecisionDto
            {
                Decision = "REVISION_REQUIRED",
                Feedback = "Khách xin bổ sung hợp đồng.",
                ResubmitDeadline = Clock.GetBusinessNow().AddDays(2),
                ReasonCategory = ResubmitReason.CustomerRequest,
            });
        db.ChangeTracker.Clear();

        var stored = await db.Verifications.AsNoTracking().SingleAsync();
        Assert.Equal((new DateOnly(2027, 1, 7), "CUSTOMER_REQUEST"), (stored.ResubmitDeadline, stored.ReasonCategory));
        var invalid = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlAsync($"UPDATE verification SET reason_category = 'OTHER'"));
        Assert.Equal("ck_verification_reason_category", invalid.ConstraintName);

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforePhase3);
        await migrator.MigrateAsync();

        var old = await db.Verifications.AsNoTracking().SingleAsync();
        Assert.Equal((null, null), (old.ResubmitDeadline, old.ReasonCategory));
    }

    // §7 · planned end 03/01, returned until 07/01: the sweep leaves the work alone on 07/01 and marks it on 08/01.
    [PostgresFact]
    public async Task ResubmitDeadline_DrivesTheOverdueSweepAndTheList()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day);
        await db.Works.Where(w => w.Id == work.Id).ExecuteUpdateAsync(s => s
            .SetProperty(w => w.Status, WorkStatus.InProgress)
            .SetProperty(w => w.PlannedStartDate, new DateOnly(2027, 1, 1))
            .SetProperty(w => w.PlannedEndDate, new DateOnly(2027, 1, 3)));
        await db.ResultSubmissions.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, SubmissionStatus.UnderReview));
        db.Verifications.Add(new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission,
            VerifierEmployeeId = work.AssigneeEmployeeId,
            RoundNo = 1,
            Decision = VerificationDecision.NeedMoreInfo,
            VerifiedAt = Clock.GetUtcNow(),
            UpdatedAt = Clock.GetUtcNow(),
            ResubmitDeadline = new DateOnly(2027, 1, 7),
            ReasonCategory = ResubmitReason.EmployeeError,
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = Works(db);

        Assert.Equal(0, await service.MarkOverdueAsync(new DateOnly(2027, 1, 7)));
        Assert.Equal(1, await service.MarkOverdueAsync(new DateOnly(2027, 1, 8)));

        var account = await db.Accounts.Select(a => a.Id).SingleAsync();
        var row = Assert.Single((await service.GetWorksAsync(account, new WorkFilterDto { HideLongOverdue = true })).Items, w => w.Id == work.Id);
        Assert.Equal(
            ("OVERDUE", new DateOnly(2027, 1, 3), new DateOnly(2027, 1, 7)),
            (row.Status, row.PlannedEndDate, row.EffectiveDeadline));
        Assert.Equal(new DateOnly(2027, 1, 7), (await service.GetByIdAsync(work.Id, account))!.EffectiveDeadline);
    }

    // §6 · works closed before the columns existed: only what the data proves is filled, and updated_at is not touched.
    [PostgresFact]
    public async Task OutcomeMigration_BackfillsOnlyWhatIsProven_AndRollsBack()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeOutcome);

        var at = new DateTimeOffset(2026, 12, 9, 3, 0, 0, TimeSpan.Zero);
        async Task<Guid> OldWorkAsync(string status)
        {
            var id = Guid.NewGuid();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO work (id, work_type_id, assignee_employee_id, created_by, code, title, status, priority, updated_at)
                SELECT {id}, work_type_id, assignee_employee_id, created_by, {id.ToString("N")[..12]}, title, 'NEW', priority, {at}
                FROM work WHERE id = {work.Id}
                """);
            await db.Database.ExecuteSqlAsync($"UPDATE work SET status = {status}::work_status WHERE id = {id}");
            return id;
        }

        Task ApprovedAsync(Guid id, int no) => db.Database.ExecuteSqlAsync($"""
            INSERT INTO result_submission (id, work_id, submission_no, submitter_employee_id, submitted_at, status, updated_at)
            SELECT {Guid.NewGuid()}, id, {no}, assignee_employee_id, {at.AddDays(no)}, 'APPROVED', {at} FROM work WHERE id = {id}
            """);
        Task CodeAsync(Guid id, string code, string status) => db.Database.ExecuteSqlAsync($"""
            INSERT INTO work_transaction (id, work_id, transaction_code, status, created_at, updated_at)
            VALUES ({Guid.NewGuid()}, {id}, {code}, {status}, {at}, {at})
            """);

        var approved = await OldWorkAsync("DONE");
        await ApprovedAsync(approved, 1);
        var matched = await OldWorkAsync("DONE");
        await CodeAsync(matched, "OLD1", "MATCHED");
        var partly = await OldWorkAsync("DONE");
        await CodeAsync(partly, "OLD2", "MATCHED");
        await CodeAsync(partly, "OLD3", "NOT_MATCHED");
        var twice = await OldWorkAsync("DONE");
        await ApprovedAsync(twice, 1);
        await ApprovedAsync(twice, 2);
        var verified = await OldWorkAsync("VERIFIED");
        var cancelled = await OldWorkAsync("CANCELLED");
        var updatedAt = await db.Database.SqlQuery<DateTimeOffset>($"SELECT updated_at AS \"Value\" FROM work WHERE id = {approved}").SingleAsync();

        await migrator.MigrateAsync();

        db.ChangeTracker.Clear();
        var works = await db.Works.AsNoTracking().ToDictionaryAsync(w => w.Id);
        Assert.Equal((at.AddDays(1), updatedAt), (works[approved].CompletedAt, works[approved].UpdatedAt));
        Assert.Equal(at, works[matched].CompletedAt);
        Assert.All(new[] { partly, twice, verified, cancelled }, id => Assert.Null(works[id].CompletedAt));
        Assert.All(works.Values, w => Assert.Null(w.Outcome));

        var invalid = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlAsync($"UPDATE work SET outcome = 'WON' WHERE id = {approved}"));
        Assert.Equal("ck_work_outcome", invalid.ConstraintName);
    }

    // §6 · only a campaign work proves where it came from; the employee's own grant comes and goes with the migration.
    [PostgresFact]
    public async Task CreationSourceMigration_BackfillsCampaignWorksOnly_AndRollsBack()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, other) = await SeedAsync(db);
        await WorkReopenTests.AddLeadAsync(db, work);
        db.AddRange(
            new Role { Id = Guid.NewGuid(), Code = "EMPLOYEE", Name = "Sales", Status = RecordStatus.Active },
            new PermissionRecord { Id = Guid.NewGuid(), Code = "WORK_CREATE", Name = "Tạo việc", Resource = "work", Action = "create" });
        await db.SaveChangesAsync();
        Task<List<string?>> GrantsAsync() => db.RolePermissions.AsNoTracking()
            .Where(g => g.Role.Code == "EMPLOYEE" && g.Permission.Code == "WORK_CREATE").Select(g => (string?)g.Scope).ToListAsync();

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeCreationSource);
        await migrator.MigrateAsync();

        Assert.Equal(["Own"], await GrantsAsync());
        db.ChangeTracker.Clear();
        var sources = await db.Works.AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.CreationSource);
        Assert.Equal((WorkCreationSource.Campaign, null), (sources[work.Id], sources[other.Id]));
        var invalid = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlAsync($"UPDATE work SET creation_source = 'OTHER'"));
        Assert.Equal("ck_work_creation_source", invalid.ConstraintName);

        await migrator.MigrateAsync(BeforeCreationSource);
        Assert.Empty(await GrantsAsync());
        await migrator.MigrateAsync();
    }

    // §8 · one work returned to the customer until 20/12, one waiting for Core since 09/12; neither has a known source.
    [PostgresFact]
    public async Task Punctuality_IsReadFromTheDatabase()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, other) = await SeedAsync(db);
        var submission = await SubmitAsync(db, work, Day);
        await AddCodesAsync(db, other, "GN001");
        await db.WorkTransactions.ExecuteUpdateAsync(s => s
            .SetProperty(t => t.CreatedAt, new DateTimeOffset(2026, 12, 9, 3, 0, 0, TimeSpan.Zero)));
        await db.Works.ExecuteUpdateAsync(s => s
            .SetProperty(w => w.PlannedStartDate, new DateOnly(2026, 12, 1))
            .SetProperty(w => w.PlannedEndDate, new DateOnly(2026, 12, 10))
            .SetProperty(w => w.Status, w => w.Id == work.Id ? WorkStatus.InProgress : WorkStatus.Submitted));
        await db.ResultSubmissions.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, SubmissionStatus.UnderReview));
        db.Verifications.Add(new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission,
            VerifierEmployeeId = work.AssigneeEmployeeId,
            RoundNo = 1,
            Decision = VerificationDecision.NeedMoreInfo,
            VerifiedAt = Clock.GetUtcNow(),
            UpdatedAt = Clock.GetUtcNow(),
            ResubmitDeadline = new DateOnly(2026, 12, 20),
            ReasonCategory = ResubmitReason.CustomerRequest,
        });
        await db.SaveChangesAsync();
        var december = new EvaluationPeriod { StartDate = new(2026, 12, 1), EndDate = new(2026, 12, 31) };

        async Task<(int OnTime, int Late, int Pending)> CountAsync(int today)
        {
            var s = (await WorkPunctuality.LoadAsync(db, [work.AssigneeEmployeeId], december, new DateOnly(2026, 12, today), default))[work.AssigneeEmployeeId];
            return (s.OnTimeCompletedCount, s.OverdueCount, s.PendingCount);
        }

        Assert.Equal((0, 0, 1), await CountAsync(20));
        Assert.Equal((0, 1, 1), await CountAsync(21));
    }

    // §6 · a code entered by mistake is free for another work; every other row still blocks a duplicate.
    [PostgresFact]
    public async Task MistakenCode_IsFree_ButOnlyOneWorkMayTakeIt()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, other) = await SeedAsync(db);
        await AddCodesAsync(db, work, "GN001");
        var id = await db.WorkTransactions.Select(t => t.Id).SingleAsync();
        await Works(db).ChangeStatusAsync(work.Id, work.AssigneeEmployeeId, new WorkStatusDto
        {
            Status = "CANCELLED",
            Outcome = WorkOutcome.CreatedByMistake,
            Reason = "Nhập nhầm",
            MistakenTransactionIds = [id],
        });

        await AddCodesAsync(db, other, "GN001");

        Task InsertAsync() => db.Database.ExecuteSqlAsync($"""
            INSERT INTO work_transaction (id, work_id, transaction_code, status, created_at, updated_at)
            VALUES ({Guid.NewGuid()}, {work.Id}, 'GN001', 'IN_REVIEW', now(), now())
            """);
        var duplicate = await Assert.ThrowsAsync<PostgresException>(InsertAsync);
        Assert.Equal("uq_work_transaction_code", duplicate.ConstraintName);

        await db.GetService<IMigrator>().MigrateAsync(BeforeOutcome);
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM work_transaction").SingleAsync());
        await db.GetService<IMigrator>().MigrateAsync();
    }

    // §6 · closing meets another write on the same work: whoever comes second sees the first one's result.
    [PostgresFact]
    public Task Closing_WhileTheResultIsSubmitted_LeavesOneResult() => CloseAgainstAsync("SUBMIT");

    [PostgresFact]
    public Task Closing_WhileTheResultIsApproved_LeavesOneResult() => CloseAgainstAsync("APPROVE");

    [PostgresFact]
    public Task Closing_WhileCoreIsReconciled_LeavesOneResult() => CloseAgainstAsync("CORE");

    private async Task CloseAgainstAsync(string rival)
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        Guid submission = Guid.Empty;
        if (rival == "APPROVE")
        {
            submission = await SubmitAsync(db, work, Day);
            await db.ResultSubmissions.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, SubmissionStatus.UnderReview));
        }
        else if (rival == "CORE")
        {
            await AddCodesAsync(db, work, "GN001");
            await ImportAsync(db, work, "GN001", 50 * Million, Day);
        }

        var errors = await Task.WhenAll(
            InOwnScopeAsync(d => Works(d).ChangeStatusAsync(
                work.Id, work.AssigneeEmployeeId, new WorkStatusDto { Status = "DONE", Outcome = WorkOutcome.Refused })),
            InOwnScopeAsync(d => rival switch
            {
                "SUBMIT" => SubmitAsync(d, work, Day),
                "APPROVE" => ApproveAsync(d, submission),
                _ => ReconcileFileAsync(d),
            }));

        Assert.All(errors, e => Assert.True(e is null or AppException, e?.ToString()));
        db.ChangeTracker.Clear();
        var stored = await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id);
        var submissions = await db.ResultSubmissions.AsNoTracking().Where(s => s.WorkId == work.Id).Select(s => s.Status).ToListAsync();
        var credited = await db.ActualProgresses.AnyAsync(p => p.Value > 0);
        if (stored.Outcome == WorkOutcome.Refused)
        {
            Assert.Equal(WorkStatus.Done, stored.Status);
            Assert.All(submissions, s => Assert.Equal(SubmissionStatus.Withdrawn, s));
            Assert.False(credited);
        }
        else
        {
            Assert.NotNull(errors[0]);
        }
    }

    // WORK_CONTRACT §3.7 · old works get their customer, phone and appointment; a CIF nobody has on record
    // gets its customer from the later AddCustomerCare migration.
    [PostgresFact]
    public async Task CustomerContactMigration_LinksCustomers_AndRollsBack()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, other) = await SeedAsync(db);
        var lead = await WorkReopenTests.AddLeadAsync(db, work, CampaignContactStatus.AppointmentSet, WorkStatus.InProgress);
        var appointment = new DateTimeOffset(2027, 1, 6, 2, 0, 0, TimeSpan.Zero);
        await db.CampaignCustomers.Where(c => c.Id == lead.Id).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Phone, "0901234567").SetProperty(c => c.AppointmentAt, appointment));
        await db.Works.Where(w => w.Id == other.Id).ExecuteUpdateAsync(s => s.SetProperty(w => w.CustomerCif, "CIF-UNKNOWN"));
        var known = await db.Customers.SingleOrDefaultAsync(c => c.Cif == "CIF1");
        if (known is null)
        {
            known = new Customer { Id = Guid.NewGuid(), Cif = "CIF1", FullName = "Khách 1", CreatedAt = Clock.GetUtcNow() };
            db.Add(known);
            await db.SaveChangesAsync();
        }

        var customers = await db.Customers.CountAsync();
        var updatedAt = await db.Works.AsNoTracking().Where(w => w.Id == work.Id).Select(w => w.UpdatedAt).SingleAsync();

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeCustomerContact);
        await migrator.MigrateAsync("20270102024305_AddCustomerCare"); // the next one closes Works nobody agreed to

        db.ChangeTracker.Clear();
        var linked = await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id);
        Assert.Equal((known.Id, "0901234567", ContactNextStep.Appointment), (linked.CustomerId, linked.CustomerPhone, linked.NextStepType));
        Assert.Equal((appointment, updatedAt), (linked.NextStepAt, linked.UpdatedAt));
        var unlinked = await db.Works.AsNoTracking().SingleAsync(w => w.Id == other.Id);
        Assert.Equal((null, null), (unlinked.CustomerPhone, unlinked.NextStepType));
        Assert.Equal("CIF-UNKNOWN", await db.Customers.Where(c => c.Id == unlinked.CustomerId).Select(c => c.Cif).SingleAsync());
        Assert.Equal(customers + 1, await db.Customers.CountAsync());

        var noTime = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlAsync($"UPDATE work SET next_step_type = 'APPOINTMENT', next_step_at = NULL WHERE id = {work.Id}"));
        Assert.Equal("ck_work_next_step", noTime.ConstraintName);
    }

    // §3.7 · two missed calls saved at the same moment: neither is lost.
    [PostgresFact]
    public async Task ContactsRecordedAtTheSameTime_AreBothCounted()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var customer = await WorkReopenTests.AddLeadAsync(db, work);

        var errors = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => InOwnScopeAsync(d => ContactAsync(d, work, ContactResult.NoAnswer))));

        Assert.All(errors, Assert.Null);
        db.ChangeTracker.Clear();
        Assert.Equal(4, (await db.CampaignCustomers.AsNoTracking().SingleAsync(c => c.Id == customer.Id)).MissedCallCount);
        Assert.Equal(4, await db.WorkActivities.CountAsync(a => a.WorkId == work.Id && a.ContactResult == ContactResult.NoAnswer));
    }

    // §3.7 · the customer agreed without a code; the first code and "not successful" arrive together: one wins.
    [PostgresFact]
    public async Task FirstCode_WhileTheCustomerIsLost_LeavesOneResult()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var customer = await WorkReopenTests.AddLeadAsync(db, work);
        await ContactAsync(db, work, ContactResult.Agreed);

        var errors = await Task.WhenAll(
            InOwnScopeAsync(d => AddCodesAsync(d, work, "GN001")),
            InOwnScopeAsync(d => ContactAsync(d, work, ContactResult.Lost)));

        Assert.IsAssignableFrom<AppException>(Assert.Single(errors, e => e is not null));
        db.ChangeTracker.Clear();
        var lost = (await db.CampaignCustomers.AsNoTracking().SingleAsync(c => c.Id == customer.Id)).ContactStatus == CampaignContactStatus.Lost;
        Assert.Equal(lost ? 0 : 1, await db.WorkTransactions.CountAsync(t => t.WorkId == work.Id));
        Assert.Equal(errors[0] is not null, lost);
    }

    private static Task<WorkContactDto> ContactAsync(AppDbContext db, Work work, string result) =>
        new WorkContactService(db, new WorkTransactionService(db, Clock), Clock).RecordAsync(work.Id, work.AssigneeEmployeeId, new()
        {
            Channel = ContactChannel.Call,
            Result = result,
            LostReason = result == ContactResult.Lost ? "REFUSED" : null,
        });

    // CAMPAIGN_CONTRACT §5 · two requests reopen the same lost customer: one wins, the other is told it is no longer lost.
    [PostgresFact]
    public async Task ReopeningALostCustomerTwice_SucceedsOnce()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var customer = await WorkReopenTests.AddLeadAsync(db, work);
        await WorkReopenTests.Leads(db).UpdateContactAsync(
            customer.BusinessCampaignId, customer.Id, work.AssigneeEmployeeId, new("LOST", null, null, null, LostReason: "REFUSED"));

        Task ReopenAsync(AppDbContext d) => WorkReopenTests.Leads(d).ReopenAsync(
            customer.BusinessCampaignId, customer.Id, work.AssigneeEmployeeId, new("MORE_WORK", "Khách gọi lại"));
        var errors = await Task.WhenAll(InOwnScopeAsync(ReopenAsync), InOwnScopeAsync(ReopenAsync));

        Assert.Single(errors, e => e is null);
        var refused = Assert.IsType<BusinessRuleException>(errors.Single(e => e is not null));
        Assert.Equal(("CAMPAIGN_CUSTOMER_NOT_LOST", 409), (refused.ErrorCode, refused.StatusCode));
        Assert.Equal(1, await db.WorkActivities.CountAsync(a => a.WorkId == work.Id && a.Action == "REOPENED"));

        var metrics = await new CampaignService(db, NullLogger<CampaignService>.Instance, Clock, CampaignTestAccess.All(db))
            .GetCampaignByIdAsync(customer.BusinessCampaignId, Guid.NewGuid());
        Assert.Equal((0, 0), (metrics.Metrics.CustomerLost, metrics.Metrics.CustomerVerified));
    }

    private async Task<Exception?> InOwnScopeAsync(Func<AppDbContext, Task> action)
    {
        await using var own = _provider!.CreateAsyncScope();
        return await Record.ExceptionAsync(() => action(own.ServiceProvider.GetRequiredService<AppDbContext>()));
    }

    private static WorkService Works(AppDbContext db) => new(
        db,
        new UnitOfWork(db),
        NullLogger<WorkService>.Instance,
        Clock,
        new FakePermissionService("All"),
        new RecordingNotifier(),
        Options.Create(new SystemParametersOptions()));
}
