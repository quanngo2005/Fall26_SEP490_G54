using G54.BLL.Dtos.CustomerCifEvent;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using static G54.UnitTests.KpiCalcPhase3CustomerTests;

namespace G54.UnitTests;

// KPI-CALC P3D-07: isolate each race and rollback on a fresh migrated PostgreSQL database.
public sealed class KpiCalcPhase3CustomerPostgresTests : IAsyncLifetime
{
    private readonly string _database = $"g54_customer_{Guid.NewGuid():N}";
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var services = new ServiceCollection();
        services.AddDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString);
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false).Options);
        _provider = services.BuildServiceProvider();

        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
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
    public async Task CA_PG_T01_TwoConcurrentImportsSameCifOneCustomer()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (first, second) = await CampaignsAsync(db);
        await RaceAsync(a => CommitAsync(a, first, " abc "), b => CommitAsync(b, second, "ABC"));

        var customer = await db.Customers.SingleAsync();
        Assert.Equal("ABC", customer.Cif);
        Assert.Equal(CustomerEventStatus.Pending, customer.EventStatus);
        Assert.Equal(2, await db.CampaignCustomers.CountAsync(c => c.CustomerId == customer.Id));
        Assert.Empty(db.CustomerKpiCredits);
    }

    [PostgresFact]
    public async Task P3D06_PG_T01_ConcurrentSameEventOneCredit()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (request, actor, _) = await SetupAsync(db);
        Guid? first = null;
        Guid? second = null;
        await RaceAsync(
            async a => { first = (await RecordAsync(a, request, actor)).CreditId; },
            async b => { second = (await RecordAsync(b, request, actor)).CreditId; });

        var customer = await db.Customers.SingleAsync();
        var credit = await db.CustomerKpiCredits.SingleAsync();
        var progress = await db.ActualProgresses.SingleAsync();
        Assert.Equal(CustomerEventStatus.Verified, customer.EventStatus);
        Assert.Equal(customer.Id, credit.CustomerId);
        Assert.Equal(credit.Id, first);
        Assert.Equal(credit.Id, second);
        Assert.Equal(progress.Id, credit.ActualProgressId);
        Assert.Equal(1m, progress.Value);
    }

    // TC-R08: a failure in the middle of recording a credit (the customer row already written in the same transaction)
    // saves nothing; the retry credits once and a third call returns the same credit. A failed reversal changes nothing,
    // a good one reverses once and a second one is refused.
    [PostgresFact]
    public async Task R08_AFailureWhileSavingTheCredit_SavesNothing_AndTheRetryCreditsOnce()
    {
        Guid kpiId;
        RecordCifOpeningRequestDto request;
        Guid actor;
        await using (var scope = _provider.CreateAsyncScope())
        {
            var setupDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (request, actor, _) = await SetupAsync(setupDb);
            kpiId = await setupDb.KpiDefinitions.Where(k => k.CreditedFromCifEvent).Select(k => k.Id).SingleAsync();
        }

        await using (var failing = Context(new FailOnCommand("INSERT INTO customer_kpi_credit")))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => RecordAsync(failing, request, actor));
        }

        await using (var read = Context())
        {
            Assert.Equal((0, 0, 0m), await StateAsync(read, kpiId));
        }

        CustomerCifEventResultDto first;
        await using (var clean = Context())
        {
            first = await RecordAsync(clean, request, actor);
        }

        await using (var read = Context())
        {
            Assert.Equal((1, 1, 1m), await StateAsync(read, kpiId));
            Assert.Equal(CustomerEventStatus.Verified, (await read.Customers.SingleAsync()).EventStatus);
            Assert.Equal(CustomerKpiCreditStatus.Recorded, (await read.CustomerKpiCredits.SingleAsync()).Status);
        }

        await using (var again = Context())
        {
            Assert.Equal(first.CreditId, (await RecordAsync(again, request, actor)).CreditId);
            Assert.Equal((1, 1, 1m), await StateAsync(again, kpiId));
        }

        await using (var failing = Context(new FailOnCommand("UPDATE customer_kpi_credit")))
        {
            await Assert.ThrowsAnyAsync<Exception>(() => Reverse(failing).ReverseCreditAsync(first.CreditId!.Value, new("Chứng từ sai"), actor, default));
        }

        await using (var read = Context())
        {
            Assert.Equal(CustomerKpiCreditStatus.Recorded, (await read.CustomerKpiCredits.SingleAsync()).Status);
            Assert.Equal(1m, (await StateAsync(read, kpiId)).Actual);
        }

        await using (var clean = Context())
        {
            await Reverse(clean).ReverseCreditAsync(first.CreditId!.Value, new("Chứng từ sai"), actor, default);
        }

        await using (var read = Context())
        {
            Assert.Equal(CustomerKpiCreditStatus.Reversed, (await read.CustomerKpiCredits.SingleAsync()).Status);
            Assert.Equal(0m, (await StateAsync(read, kpiId)).Actual);
            var twice = await Assert.ThrowsAsync<G54.BLL.Common.Exceptions.ConflictException>(() =>
                Reverse(read).ReverseCreditAsync(first.CreditId!.Value, new("Chứng từ sai"), actor, default));
            Assert.Equal(G54.BLL.Common.Constants.ErrorCodes.CustomerCreditAlreadyReversed, twice.ErrorCode);
            Assert.Equal(0m, (await StateAsync(read, kpiId)).Actual);
        }
    }

    private AppDbContext Context(Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false);
        if (interceptor is not null)
        {
            builder.AddInterceptors(interceptor);
        }

        return new AppDbContext(builder.Options);
    }

    private static G54.BLL.Services.CustomerKpiCreditService Reverse(AppDbContext db) =>
        new(db, new G54.BLL.Common.Extensions.BusinessClockTimeProvider(new DateOnly(2027, 1, 5)),
            new FakePermissionService(null, new G54.BLL.Dtos.Permission.UserPermissionDto("verification", "decide", "Dept")));

    private static async Task<(int Customers, int Credits, decimal Actual)> StateAsync(AppDbContext db, Guid kpiId) => (
        await db.Customers.CountAsync(),
        await db.CustomerKpiCredits.CountAsync(),
        await db.ActualProgresses.Where(a => a.TargetAssignment.KpiDefinitionId == kpiId && a.Status == ActualProgressStatus.Valid)
            .SumAsync(a => (decimal?)a.Value) ?? 0m);

    // Throws on the first command whose text contains the fragment; EF may batch several statements in one command.
    private sealed class FailOnCommand(string fragment) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        private bool _failed;

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Check(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Check(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void Check(System.Data.Common.DbCommand command)
        {
            if (!_failed && command.CommandText.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                _failed = true;
                throw new InvalidOperationException($"Simulated failure on: {fragment}");
            }
        }
    }

    [PostgresFact]
    public async Task CA_PG_T02_MigrationDownIsGuardedWhileCustomersExist()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var customer = new Customer { Id = Guid.NewGuid(), Cif = "0001", CreatedAt = DateTimeOffset.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var migrator = db.GetService<IMigrator>();
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            migrator.MigrateAsync("20261221133214_KpiCalculationPhase3TransactionIdentityCreditApproval"));
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        Assert.Contains(" customer;", error.MessageText, StringComparison.Ordinal);
        Assert.True(await db.Customers.AnyAsync(c => c.Id == customer.Id));
    }
}
