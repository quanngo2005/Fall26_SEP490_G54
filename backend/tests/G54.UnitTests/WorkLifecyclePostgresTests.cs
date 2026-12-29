using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Verification;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
}
