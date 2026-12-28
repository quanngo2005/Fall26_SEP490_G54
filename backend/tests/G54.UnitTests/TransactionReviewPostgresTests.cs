using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TransactionReview;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;
using static G54.UnitTests.WorkBaselineLedgerTests;

namespace G54.UnitTests;

public sealed class TransactionReviewPostgresTests : IAsyncLifetime
{
    private readonly string _database = $"g54_review_{Guid.NewGuid():N}";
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

    // §4 · two managers press Credit together: one is told it is resolved, and the KPI counts once.
    [PostgresFact]
    public async Task TwoManagersResolvingOneRow_CreditItOnce()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var second = await AddSecondSalesAsync(db, work);
        await ImportAsync(db, second, "GN001", 50 * Million, Day);
        await AddCodesAsync(db, work, "GN001");
        db.ChangeTracker.Clear();
        var account = await db.Accounts.Select(a => a.Id).SingleAsync();
        var review = Assert.Single((await TransactionReviewTests.Service(db).ListAsync(account, new TransactionReviewFilterDto())).Items);
        Assert.Equal(("EMPLOYEE_MISMATCH", "Month-2026"), (review.ReviewReason, review.OriginalPeriod!.Name));

        async Task<string?> CreditAsync(Guid employeeId)
        {
            await using var other = _provider!.CreateAsyncScope();
            var writer = other.ServiceProvider.GetRequiredService<AppDbContext>();
            try
            {
                await TransactionReviewTests.Service(writer).ResolveAsync(
                    review.ImportedTransactionId, account, TransactionReviewTests.Credit(employeeId));
                return null;
            }
            catch (AppException ex)
            {
                return ex.ErrorCode;
            }
        }

        var outcomes = await Task.WhenAll(CreditAsync(work.AssigneeEmployeeId), CreditAsync(second.AssigneeEmployeeId));

        Assert.Equal([null, ErrorCodes.TransactionReviewResolved], outcomes.Order(StringComparer.Ordinal));
        Assert.Equal(50 * Million, (await db.ActualProgresses.AsNoTracking().SingleAsync()).Value);
        Assert.Equal("CREDITED", (await db.ImportedTransactions.AsNoTracking().SingleAsync()).ReviewStatus);
    }

    [PostgresFact]
    public async Task ReviewColumns_RefuseAHalfFilledReview()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        await ImportAsync(db, work, "GN001", 50 * Million, Day);

        foreach (var set in new[]
        {
            "review_status = 'WAITING'",
            "review_reason = 'OTHER', review_status = 'WAITING'",
            "review_reason = 'WORK_CLOSED', review_status = 'CREDITED'",
            "review_reason = 'WORK_CLOSED', review_status = 'WAITING', resolved_at = now()",
        })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE imported_transaction SET " + set));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        }
    }
}
