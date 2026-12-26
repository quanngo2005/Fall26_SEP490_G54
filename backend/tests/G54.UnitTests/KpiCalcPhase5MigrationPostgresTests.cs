using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Migration <c>KpiCalculationPhase5Evaluation</c> on real PostgreSQL: a negative raw percent is stored and read back
/// (TC-X05), old confirmed risk events are marked LEGACY without inventing a confirmer, and rolling back refuses to lose data.
/// </summary>
public sealed class KpiCalcPhase5MigrationPostgresTests : IAsyncLifetime
{
    private const string PreviousMigration = "20261221133644_KpiCalculationPhase3CustomerAdjustment";

    private readonly Guid _department = Guid.NewGuid();
    private readonly Guid _position = Guid.NewGuid();
    private readonly Guid _employee = Guid.NewGuid();
    private readonly Guid _period = Guid.NewGuid();
    private string _database = null!;
    private string _connectionString = null!;
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_kpip5_{Guid.NewGuid():N}";
        await ExecuteAsync(admin, $"CREATE DATABASE \"{_database}\"");
        _connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString;
        var services = new ServiceCollection();
        services.AddFixtureDataAccess(_connectionString);
        _provider = services.BuildServiceProvider();

        await MigrateAsync(PreviousMigration);
        await ExecuteAsync(_connectionString, $"""
            INSERT INTO department (id, code, name, level_type, status) VALUES ('{_department}', 'P5', 'P5', 'BRANCH', 'ACTIVE');
            INSERT INTO job_position (id, code, title, status) VALUES ('{_position}', 'P5', 'P5', 'ACTIVE');
            INSERT INTO employee (id, employee_code, full_name, email, department_id, job_position_id, status)
            VALUES ('{_employee}', 'P5', 'P5', 'p5@test.local', '{_department}', '{_position}', 'ACTIVE');
            INSERT INTO evaluation_period (id, code, name, period_type, start_date, end_date, status)
            VALUES ('{_period}', 'P5', 'P5', 'YEAR', '2026-01-01', '2026-12-31', 'OPEN');
            """);
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        await ExecuteAsync(TestPostgres.AdminConnectionString!, $"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)");
    }

    [PostgresFact]
    public async Task X05_ANegativeRawPercentIsStoredAndReadBack_ButNeverAnAppliedOne()
    {
        await MigrateAsync();
        var id = Guid.NewGuid();
        await UseAsync(async db =>
        {
            db.PerformanceContributions.Add(Contribution(id, -20m, 0m));
            await db.SaveChangesAsync();
        });

        await UseAsync(async db =>
        {
            var stored = await db.PerformanceContributions.AsNoTracking().SingleAsync(c => c.Id == id);
            Assert.Equal((-200m, -20m, 0m), (stored.ActualValue, stored.AchievementPercentRaw, stored.AchievementPercentCapped));
        });
        await AssertRefusedAsync(Contribution(Guid.NewGuid(), -20m, -1m)); // applied stays at 0 or above
        await AssertRefusedAsync(Contribution(Guid.NewGuid(), 80m, 90m)); // and never above the raw percent
    }

    [PostgresFact]
    public async Task OldConfirmedEventsBecomeLegacyWithTheRecordedPenaltyAndNoConfirmer()
    {
        var (recorded, entered, unknown, open) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await ExecuteAsync(_connectionString, $"""
            INSERT INTO risk_event (id, employee_id, recorded_by, code, event_type, description, occurred_at, severity, status, penalty_points) VALUES
              ('{recorded}', '{_employee}', '{_employee}', 'R1', 'QA', 'x', '2026-10-05', 'HIGH', 'CONFIRMED', NULL),
              ('{entered}', '{_employee}', '{_employee}', 'R2', 'QA', 'x', '2026-10-05', 'HIGH', 'RESOLVED', 3),
              ('{unknown}', '{_employee}', '{_employee}', 'R3', 'QA', 'x', '2026-10-05', 'HIGH', 'CONFIRMED', NULL),
              ('{open}', '{_employee}', '{_employee}', 'R4', 'QA', 'x', '2026-10-05', 'HIGH', 'OPEN', 4);
            INSERT INTO performance_contribution (id, employee_id, evaluation_period_id, risk_event_id, component_score)
            VALUES (gen_random_uuid(), '{_employee}', '{_period}', '{recorded}', -7);
            """);

        await MigrateAsync();

        await UseAsync(async db =>
        {
            var events = await db.RiskEvents.AsNoTracking().ToDictionaryAsync(r => r.Id);
            Assert.All(events.Values, r => Assert.True(r.ConfirmedAt is null && r.ConfirmedBy is null));
            Assert.Equal(("LEGACY", 7m), (events[recorded].PenaltySource, events[recorded].ConfirmedPenalty));
            Assert.Equal(("LEGACY", 3m), (events[entered].PenaltySource, events[entered].ConfirmedPenalty));
            Assert.Equal(("LEGACY", null), (events[unknown].PenaltySource, events[unknown].ConfirmedPenalty));
            Assert.Equal((null, null), (events[open].PenaltySource, events[open].ConfirmedPenalty));
        });

        // LEGACY marks can be rebuilt, so they do not block a rollback; the migration then applies again.
        await MigrateAsync(PreviousMigration);
        await MigrateAsync();
    }

    [PostgresFact]
    public async Task RollingBackRefusesWhileANegativePercentWouldBeLost()
    {
        await MigrateAsync();
        await UseAsync(async db =>
        {
            db.PerformanceContributions.Add(Contribution(Guid.NewGuid(), -20m, 0m));
            await db.SaveChangesAsync();
        });

        var error = await Assert.ThrowsAsync<PostgresException>(() => MigrateAsync(PreviousMigration));

        Assert.Contains("KpiCalculationPhase5Evaluation", error.Message, StringComparison.Ordinal);
        await UseAsync(async db => Assert.Equal(1, await db.PerformanceContributions.CountAsync(c => c.AchievementPercentRaw < 0m)));
    }

    private PerformanceContribution Contribution(Guid id, decimal raw, decimal applied) => new()
    {
        Id = id,
        EmployeeId = _employee,
        EvaluationPeriodId = _period,
        TargetValueSnapshot = 1_000m,
        TargetVersionSnapshot = 1,
        ActualValue = -200m,
        AchievementPercentRaw = raw,
        AchievementPercentCapped = applied,
        ComponentScore = 0m,
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    private Task AssertRefusedAsync(PerformanceContribution row) => UseAsync(async db =>
    {
        db.PerformanceContributions.Add(row);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    });

    private Task MigrateAsync(string? target = null) => UseAsync(db => db.GetService<IMigrator>().MigrateAsync(target));

    private async Task UseAsync(Func<AppDbContext, Task> action)
    {
        await using var scope = _provider!.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
