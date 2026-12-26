using G54.DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

public sealed class KpiCalcHistoricalAttributionPostgresTests : IAsyncLifetime
{
    private readonly string _database = $"g54_hist_{Guid.NewGuid():N}";
    private string? _admin;
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        var admin = TestPostgres.AdminConnectionString;
        Assert.False(string.IsNullOrWhiteSpace(admin), TestPostgres.SkipReason);
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        _admin = admin;
        var connectionString = new NpgsqlConnectionStringBuilder(admin)
        {
            Database = _database,
            Pooling = false,
        }.ConnectionString;
        _provider = new ServiceCollection().AddFixtureDataAccess(connectionString).BuildServiceProvider();
        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    [Fact]
    public async Task H01_AdjacentHistoryRollsUpOneTime()
    {
        await using var scope = _provider!.CreateAsyncScope();
        using var data = new KpiCalcHistoricalAttributionTests.Scenario(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        await data.Db.SaveChangesAsync();
        await KpiCalcHistoricalAttributionTests.VerifyRelationalTransferAsync(data);
    }

    [Fact]
    public async Task H06_GapIsExcludedAndReported()
    {
        await using var scope = _provider!.CreateAsyncScope();
        using var data = new KpiCalcHistoricalAttributionTests.Scenario(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        await data.Db.SaveChangesAsync();
        await KpiCalcHistoricalAttributionTests.VerifyMissingHistoryAsync(data);
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        if (_admin is not null)
        {
            await using var connection = new NpgsqlConnection(_admin);
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{_database}\" WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }
}
