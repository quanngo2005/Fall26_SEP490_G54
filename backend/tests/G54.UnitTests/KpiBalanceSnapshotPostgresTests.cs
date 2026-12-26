using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

public sealed class KpiBalanceSnapshotPostgresTests : IAsyncLifetime
{
    private static readonly DateOnly ClosingDate = new(2027, 3, 31);
    private static readonly decimal[] CorrectedValues = [860m, 858.9m];
    private static readonly int[] ExpectedRevisions = [1, 2];
    private readonly string _database = $"g54_balance_{Guid.NewGuid():N}";
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly Guid _kpiId = Guid.NewGuid();
    private ServiceProvider _provider = null!;
    private string _admin = null!;

    public async Task InitializeAsync()
    {
        _admin = TestPostgres.AdminConnectionString ?? throw new InvalidOperationException(TestPostgres.SkipReason);
        await using (var connection = new NpgsqlConnection(_admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var services = new ServiceCollection();
        services.AddFixtureDataAccess(new NpgsqlConnectionStringBuilder(_admin) { Database = _database, Pooling = false }.ConnectionString,
            audit: false);
        _provider = services.BuildServiceProvider();
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        var department = new Department { Id = Guid.NewGuid(), Code = "BAL", Name = "Balance", LevelType = DepartmentLevelType.Branch };
        var position = new JobPosition { Id = Guid.NewGuid(), Code = "BAL", Title = "Balance" };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "BAL", Name = "Balance", Status = KpiStatus.Active };
        db.AddRange(department, position, group);
        db.Add(new Employee
        {
            Id = _employeeId,
            EmployeeCode = "BAL-01",
            FullName = "Balance Test",
            Email = "balance@example.test",
            DepartmentId = department.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active
        });
        db.Add(new KpiDefinition
        {
            Id = _kpiId,
            KpiGroupId = group.Id,
            Code = "BAL",
            Name = "Balance",
            Unit = "VND",
            Status = KpiStatus.Active,
            AggregationType = KpiAggregationType.Balance,
            Direction = KpiDirection.HigherBetter,
            ConversionBasis = KpiValueSource.Amount
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task B05_PostgresRejectsDuplicateRevision()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Add(Snapshot());
        await db.SaveChangesAsync();
        db.Add(Snapshot());

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
        Assert.Equal(1, await db.KpiBalanceSnapshots.CountAsync());
    }

    [Fact]
    public async Task B02_B11_B13_RecordsRevisionsPerEmployeeWithoutAnyTarget()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var writer = new KpiBalanceSnapshotService(db, new ClosingClock());
        Assert.Equal(1, await writer.RecordAsync(_employeeId, _kpiId, ClosingDate, 860m, "source A"));
        await Assert.ThrowsAsync<ValidationException>(() =>
            writer.RecordAsync(_employeeId, _kpiId, ClosingDate, 858.9m, "source B", " "));
        Assert.Equal(2, await writer.RecordAsync(_employeeId, _kpiId, ClosingDate, 858.9m, "source B", "Reconciled", _employeeId));
        Assert.Empty(await db.TargetAssignments.ToListAsync());

        var history = await db.KpiBalanceSnapshots.OrderBy(s => s.Revision).ToListAsync();
        Assert.Equal(CorrectedValues, history.Select(s => s.BalanceValue));
        Assert.Equal("Reconciled", history[1].ChangeReason);
        Assert.Equal(_employeeId, history[1].CreatedByEmployeeId);
        var balance = await KpiBalanceSnapshotReader.UnitBalanceAsync(db, [_employeeId], [Guid.Empty], _kpiId, ClosingDate,
            (_, _) => Guid.Empty);
        Assert.Equal(858.9m, balance.Value);
        Assert.Equal("COMPLETE", balance.Status);

        var employee = await db.Employees.SingleAsync(e => e.Id == _employeeId);
        var otherId = Guid.NewGuid();
        db.Add(new Employee
        {
            Id = otherId,
            EmployeeCode = "BAL-02",
            FullName = "Second RM",
            Email = "balance2@example.test",
            DepartmentId = employee.DepartmentId,
            JobPositionId = employee.JobPositionId,
            Status = EmployeeStatus.Active
        });
        await db.SaveChangesAsync();
        Assert.Equal(1, await writer.RecordAsync(otherId, _kpiId, ClosingDate, 20m, "source C"));
        var unit = await KpiBalanceSnapshotReader.UnitBalanceAsync(db, [_employeeId, otherId], [employee.DepartmentId],
            _kpiId, ClosingDate, (_, _) => employee.DepartmentId);
        Assert.Equal(878.9m, unit.Value);
        Assert.Equal("COMPLETE", unit.Status);
    }

    [Fact]
    public async Task B07_PeriodAndMonthLocksBlockRevisions()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var writer = new KpiBalanceSnapshotService(db, new ClosingClock());
        await writer.RecordAsync(_employeeId, _kpiId, ClosingDate, 860m, "source A");
        var year = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2027",
            Name = "Year 2027",
            PeriodType = PeriodType.Year,
            StartDate = new(2027, 1, 1),
            EndDate = new(2027, 12, 31),
            Status = PeriodStatus.Open
        };
        db.Add(year);
        var quarter = new EvaluationPeriod
        {
            Code = "2027-Q1",
            Name = "Quarter 1",
            PeriodType = PeriodType.Quarter,
            StartDate = new(2027, 1, 1),
            EndDate = ClosingDate,
            Status = PeriodStatus.Locked,
            ParentPeriodId = year.Id
        };
        db.Add(quarter);
        await AssertRejectedAsync(ErrorCodes.PeriodLocked);

        quarter.Status = PeriodStatus.Closed;
        await AssertRejectedAsync(ErrorCodes.PeriodLocked);

        quarter.Status = PeriodStatus.Open;
        quarter.HardLockedThrough = ClosingDate;
        await AssertRejectedAsync(ErrorCodes.MonthHardLocked);

        async Task AssertRejectedAsync(string errorCode)
        {
            await db.SaveChangesAsync();
            var conflict = await Assert.ThrowsAsync<ConflictException>(() =>
                writer.RecordAsync(_employeeId, _kpiId, ClosingDate, 858.9m, "source B", "Reconciled"));
            Assert.Equal(errorCode, conflict.ErrorCode);
            Assert.Equal(409, conflict.StatusCode);
            Assert.Equal(860m, (await db.KpiBalanceSnapshots.SingleAsync()).BalanceValue);
        }
    }

    [Fact]
    public async Task B03_WriterRejectsFutureDateAndNonBalanceKpi()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var writer = new KpiBalanceSnapshotService(db, new ClosingClock());
        await Assert.ThrowsAsync<ValidationException>(() =>
            writer.RecordAsync(_employeeId, _kpiId, ClosingDate.AddDays(2), 860m, "future"));
        var kpi = await db.KpiDefinitions.SingleAsync(k => k.Id == _kpiId);
        kpi.AggregationType = KpiAggregationType.Sum;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() =>
            writer.RecordAsync(_employeeId, _kpiId, ClosingDate, 860m, "non balance"));
        Assert.Empty(await db.KpiBalanceSnapshots.ToListAsync());
    }

    [Fact]
    public async Task B10_B15_ConcurrentWritersTryTheSameRevisionAndOneGetsConflict()
    {
        await using var scope = _provider.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var db = provider.GetRequiredService<AppDbContext>();
        var clock = new ClosingClock();
        await new KpiBalanceSnapshotService(db, clock).RecordAsync(_employeeId, _kpiId, ClosingDate, 860m, "source A");
        var barrier = new ConcurrentSaveBarrier();
        var options = new DbContextOptionsBuilder<AppDbContext>(provider.GetRequiredService<DbContextOptions<AppDbContext>>())
            .AddInterceptors(barrier).Options;
        await using var left = new AppDbContext(options);
        await using var right = new AppDbContext(options);
        var outcomes = await Task.WhenAll(TryRecordAsync(left, 858.9m), TryRecordAsync(right, 861m));
        Assert.Equal(2, Assert.Single(outcomes, outcome => outcome.Revision.HasValue).Revision);
        var conflict = Assert.IsType<ConflictException>(Assert.Single(outcomes, outcome => outcome.Error is not null).Error);
        Assert.Equal(ErrorCodes.VersionConflict, conflict.ErrorCode);
        Assert.Equal(409, conflict.StatusCode);
        Assert.Equal(ExpectedRevisions, await db.KpiBalanceSnapshots.OrderBy(s => s.Revision).Select(s => s.Revision).ToArrayAsync());

        async Task<(int? Revision, ConflictException? Error)> TryRecordAsync(AppDbContext context, decimal value)
        {
            try
            {
                var writer = new KpiBalanceSnapshotService(context, clock);
                return (await writer.RecordAsync(_employeeId, _kpiId, ClosingDate, value, "source B", "Reconciled"), null);
            }
            catch (ConflictException conflict)
            {
                return (null, conflict);
            }
        }
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        await using var connection = new NpgsqlConnection(_admin);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    private KpiBalanceSnapshot Snapshot() => new()
    {
        Id = Guid.NewGuid(),
        EmployeeId = _employeeId,
        KpiDefinitionId = _kpiId,
        BusinessDate = ClosingDate,
        BalanceValue = 860m,
        Revision = 1,
        SourceReference = "pg fixture"
    };

    private sealed class ClosingClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 4, 1, 2, 0, 0, TimeSpan.Zero);
    }

    private sealed class ConcurrentSaveBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _bothSaving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _waiting;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _waiting) == 2)
            {
                _bothSaving.SetResult();
            }

            await _bothSaving.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            return result;
        }
    }
}
