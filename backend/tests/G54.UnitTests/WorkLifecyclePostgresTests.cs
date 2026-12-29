using G54.BLL.Common;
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

    private static WorkService Works(AppDbContext db) => new(
        db,
        new UnitOfWork(db),
        NullLogger<WorkService>.Instance,
        Clock,
        new FakePermissionService("All"),
        new RecordingNotifier(),
        Options.Create(new SystemParametersOptions()));
}
