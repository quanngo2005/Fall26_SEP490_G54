using System.Data.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;

namespace G54.UnitTests;

public sealed class KpiCalcPhase3ConcurrencyPostgresTests : IAsyncLifetime
{
    private string _database = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_ledger_{Guid.NewGuid():N}";
        await TestPostgres.CreateMigratedDatabaseAsync(_database);

        var services = new ServiceCollection();
        services.AddDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString);
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false).Options);
        _provider = services.BuildServiceProvider();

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

    // KPI-CALC F7: release both writers together after each has its own open connection.
    private async Task RaceAsync(Func<AppDbContext, Task> first, Func<AppDbContext, Task> second)
    {
        await using var left = _provider.CreateAsyncScope();
        await using var right = _provider.CreateAsyncScope();
        var a = left.ServiceProvider.GetRequiredService<AppDbContext>();
        var b = right.ServiceProvider.GetRequiredService<AppDbContext>();
        await Task.WhenAll(a.Database.OpenConnectionAsync(), b.Database.OpenConnectionAsync());
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task RunAsync(AppDbContext db, Func<AppDbContext, Task> writer)
        {
            await start.Task;
            await writer(db);
        }

        var writers = Task.WhenAll(RunAsync(a, first), RunAsync(b, second));
        start.SetResult();
        await writers;
    }

    [PostgresFact]
    public async Task F7_X07_TwoWritersSameDayBothCredited()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (first, second) = await SeedAsync(db);
        await ImportAsync(db, first, "GN001", 1000 * Million, Day);
        await ImportAsync(db, second, "GN002", 800 * Million, Day);

        await RaceAsync(a => AddAsync(a, first, "GN001"), b => AddAsync(b, second, "GN002"));

        var progress = await db.ActualProgresses.SingleAsync();
        Assert.Equal(Day, progress.ProgressDate);
        Assert.Equal(1800 * Million, progress.Value);
        Assert.Equal(2, await db.WorkTransactions.CountAsync(t => t.Status == "MATCHED"));
        Assert.Equal(2, await db.TransactionEvents.CountAsync());
        Assert.Equal(2, await db.WorkResultItems.CountAsync());
    }

    // KPI-CALC F1: the second writer must see the first tranche committed under the dossier lock.
    [PostgresFact]
    public async Task AD02_3_TwoConcurrentTranchesCannotExceedRemaining()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, work) = await SeedAsync(db, credit: true);
        await ImportAsync(db, work, "GN001", 1800 * Million, Day);
        Assert.Equal("DONE", (await AddAsync(db, work, "GN001")).WorkStatus);
        Assert.Equal(1800 * Million, (await db.ActualProgresses.SingleAsync()).Value);
        await ImportAsync(db, work, "GN002", 800 * Million, Day);
        await ImportAsync(db, work, "GN003", 800 * Million, Day);
        db.ChangeTracker.Clear();

        await RaceAsync(a => AddAsync(a, work, "GN002"), b => AddAsync(b, work, "GN003"));

        var tranches = await db.WorkTransactions.Where(t => t.TransactionCode != "GN001").ToListAsync();
        Assert.Collection(tranches.OrderBy(t => t.Status, StringComparer.Ordinal),
            rejected =>
            {
                Assert.Equal("IN_REVIEW", rejected.Status);
                Assert.Equal("CREDIT_LIMIT_EXCEEDED", rejected.Reason);
            },
            matched => Assert.Equal("MATCHED", matched.Status));
        Assert.Equal(WorkStatus.Done, (await db.Works.SingleAsync(w => w.Id == work.Id)).Status);
        Assert.Equal(2600 * Million, (await db.ActualProgresses.SingleAsync()).Value);
        Assert.Equal(2, await db.TransactionEvents.CountAsync());
    }

    // KPI-CALC F4: a serializable approval may lose the race, but it cannot leave a second credit.
    [PostgresFact]
    public async Task P3D04_T03_ConcurrentManualAndImportSameCodeCountsOnce()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (manual, import) = await SeedAsync(db);
        var id = await SubmitAsync(db, manual, Day, "gn001");
        await ImportAsync(db, import, "GN001", 800 * Million, Day);
        db.ChangeTracker.Clear();

        async Task ApproveOrRollbackAsync(AppDbContext writer)
        {
            try
            {
                await ApproveAsync(writer, id);
            }
            catch (ConflictException ex) when (ex.ErrorCode == ErrorCodes.VerificationInvalidState)
            {
                Assert.False(await db.Verifications.AnyAsync());
                Assert.Equal(SubmissionStatus.Submitted, (await db.ResultSubmissions.SingleAsync()).Status);
            }
        }

        await RaceAsync(ApproveOrRollbackAsync, writer => AddAsync(writer, import, "GN001"));

        var recorded = await db.TransactionEvents.SingleAsync();
        Assert.Equal("GN001", recorded.TransactionCode);
        Assert.Equal(800 * Million, recorded.Amount);
        Assert.Equal(recorded.VerifiedWorkResultId, (await db.WorkResultItems.SingleAsync()).VerifiedWorkResultId);
        Assert.Equal(800 * Million, (await db.ActualProgresses.SingleAsync()).Value);
        Assert.False(await db.TransactionConflicts.AnyAsync());
    }

    // P0-10b, W03 (T20) · one call reconciles 50 then 20; another writer commits 30 on the same target and day in between.
    [PostgresFact]
    public Task WorkBaseline_T20_WriterBetweenTwoCodesOfOneRequest_IsCounted() => WriterBetweenTwoCodesAsync(fromImport: false);

    [PostgresFact]
    public Task WorkBaseline_T20_WriterBetweenTwoCodesOfOneImport_IsCounted() => WriterBetweenTwoCodesAsync(fromImport: true);

    private async Task WriterBetweenTwoCodesAsync(bool fromImport)
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, other) = await SeedAsync(db);
        var clock = new BusinessClockTimeProvider(new(2027, 1, 5));
        if (fromImport)
        {
            await new WorkTransactionService(db, clock).AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto(["GN050"]));
            await new WorkTransactionService(db, clock).AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto(["GN020"]));
        }

        await ImportAsync(db, work, "GN050", 50 * Million, Day);
        await ImportAsync(db, work, "GN020", 20 * Million, Day);
        await ImportAsync(db, other, "GN030", 30 * Million, Day);
        db.ChangeTracker.Clear();

        var between = new AfterFirstCredit(_provider, writer => AddAsync(writer, other, "GN030"));
        await using var caller = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>(
            scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>()).AddInterceptors(between).Options);
        var service = new WorkTransactionService(caller, clock);
        if (fromImport)
        {
            await service.ReconcileBatchAsync(Guid.NewGuid());
        }
        else
        {
            await service.AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto(["GN050", "GN020"]));
        }

        Assert.True(between.Ran);
        Assert.Equal(3, await db.WorkTransactions.CountAsync(t => t.Status == "MATCHED"));
        Assert.Equal(100 * Million, await db.WorkResultItems.SumAsync(i => i.RawValue));
        Assert.Equal(100 * Million, (await db.ActualProgresses.AsNoTracking().SingleAsync()).Value);
    }

    // P2-4 · both works are loaded at the start of the import; the CIF of the second one is corrected before its turn.
    [PostgresFact]
    public async Task CifCorrectedWhileTheImportRuns_IsTheOneCompared()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (first, second) = await SeedTwoPendingCodesAsync(db);
        await db.ImportedTransactions.ExecuteUpdateAsync(s => s.SetProperty(t => t.CustomerCode, "CIF001"));

        var between = new AfterFirstCredit(_provider, writer => writer.Works.Where(w => w.Id == second.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(w => w.CustomerCif, "CIF999")));
        await ReconcileWithAsync(scope, between);

        Assert.True(between.Ran);
        Assert.Equal("MATCHED", (await CodeAsync(db, first)).Status);
        var refused = await CodeAsync(db, second);
        Assert.Equal(("NOT_MATCHED", "CUSTOMER_MISMATCH"), (refused.Status, refused.Reason));
        Assert.Equal(50 * Million, (await db.ActualProgresses.AsNoTracking().SingleAsync()).Value);
    }

    // P0-10c · a code the database refuses leaves nothing behind and the code after it is still credited.
    [PostgresFact]
    public async Task OneCodeRefusedByTheDatabase_DoesNotStopTheNext()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (first, second) = await SeedTwoPendingCodesAsync(db);

        await ReconcileWithAsync(scope, new FailFirstCredit());

        Assert.Equal("IN_REVIEW", (await CodeAsync(db, first)).Status);
        Assert.Equal("MATCHED", (await CodeAsync(db, second)).Status);
        Assert.Equal(20 * Million, (await db.ActualProgresses.AsNoTracking().SingleAsync()).Value);

        await new WorkTransactionService(db, new BusinessClockTimeProvider(new(2027, 1, 5))).ReconcileBatchAsync(Guid.NewGuid());
        Assert.Equal(70 * Million, (await db.ActualProgresses.AsNoTracking().SingleAsync()).Value);
    }

    private static async Task<(Work First, Work Second)> SeedTwoPendingCodesAsync(AppDbContext db)
    {
        var (first, second) = await SeedAsync(db);
        await AddAsync(db, first, "GN050");
        await AddAsync(db, second, "GN020");
        await ImportAsync(db, first, "GN050", 50 * Million, Day);
        await ImportAsync(db, second, "GN020", 20 * Million, Day);
        db.ChangeTracker.Clear();
        return (first, second);
    }

    private static async Task ReconcileWithAsync(AsyncServiceScope scope, IInterceptor interceptor)
    {
        await using var caller = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>(
            scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>()).AddInterceptors(interceptor).Options);
        await new WorkTransactionService(caller, new BusinessClockTimeProvider(new(2027, 1, 5))).ReconcileBatchAsync(Guid.NewGuid());
    }

    private static Task<WorkTransaction> CodeAsync(AppDbContext db, Work work) =>
        db.WorkTransactions.AsNoTracking().SingleAsync(t => t.WorkId == work.Id);

    private sealed class FailFirstCredit : SaveChangesInterceptor
    {
        private bool _failed;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_failed && eventData.Context!.ChangeTracker.Entries<WorkResultItem>().Any(e => e.State == EntityState.Added))
            {
                _failed = true;
                throw new DbUpdateException("refused");
            }

            return ValueTask.FromResult(result);
        }
    }

    // Runs the other writer once, right after the first credit of the intercepted context is committed.
    private sealed class AfterFirstCredit(ServiceProvider provider, Func<AppDbContext, Task> writer) : DbTransactionInterceptor
    {
        public bool Ran { get; private set; }

        public override async Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Ran)
            {
                return;
            }

            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await db.ActualProgresses.AnyAsync(cancellationToken))
            {
                Ran = true;
                await writer(db);
            }
        }
    }

    // KPI-CALC F7: exercise the ledger migration guard with two live references in an isolated database.
    [PostgresFact]
    public async Task F7_Migration_UpDownGuardAndReapply()
    {
        const string previous = "20261221132905_KpiCalculationPhase3ManualEvidenceDate";
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, work) = await SeedAsync(db, credit: true);
        await ImportAsync(db, work, "GN001", 800 * Million, Day);
        Assert.Equal("DONE", (await AddAsync(db, work, "GN001")).WorkStatus);
        var eventId = (await db.TransactionEvents.SingleAsync()).Id;
        var approvalId = (await db.CreditApprovals.SingleAsync()).Id;
        db.ChangeTracker.Clear();

        var migrator = db.GetService<IMigrator>();
        var error = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(previous));
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        Assert.Contains("KpiCalculationPhase3TransactionIdentityCreditApproval", error.MessageText);
        Assert.Contains("transaction_event", error.MessageText);
        Assert.Contains("credit_approval", error.MessageText);
        var recorded = await db.TransactionEvents.SingleAsync();
        var approval = await db.CreditApprovals.SingleAsync();
        Assert.Equal(eventId, recorded.Id);
        Assert.Equal(approvalId, approval.Id);

        db.TransactionEvents.Remove(recorded);
        db.CreditApprovals.Remove(approval);
        await db.SaveChangesAsync();
        await migrator.MigrateAsync(previous);
        Assert.Equal(previous, (await db.Database.GetAppliedMigrationsAsync()).Last());

        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(await db.TransactionEvents.AnyAsync());
        Assert.False(await db.CreditApprovals.AnyAsync());
    }
}
