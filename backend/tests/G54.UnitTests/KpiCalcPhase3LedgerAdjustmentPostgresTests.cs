using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.LedgerAdjustment;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace G54.UnitTests;

// KPI-CALC F5: exercise the subtraction trigger and replacement writes against a fresh database per case.
public sealed class KpiCalcPhase3LedgerAdjustmentPostgresTests : IAsyncLifetime, IDisposable
{
    private const decimal Billion = 1_000_000_000m;
    private readonly string _database = $"g54_adjust_{Guid.NewGuid():N}";
    private string? _admin;
    private ServiceProvider? _provider;
    private AsyncServiceScope _scope;
    private AppDbContext _db = null!;
    private KpiCalcHistoricalAttributionTests.Scenario _data = null!;
    private readonly DateOnly _date = new(2026, 9, 15);
    private Guid _workTypeId;
    private Guid _resultId;
    private Guid _transactionId;

    public async Task InitializeAsync()
    {
        var admin = TestPostgres.AdminConnectionString;
        Assert.False(string.IsNullOrWhiteSpace(admin), TestPostgres.SkipReason);
        await TestPostgres.CreateMigratedDatabaseAsync(_database);

        _admin = admin;
        var connectionString = new NpgsqlConnectionStringBuilder(admin)
        {
            Database = _database,
            Pooling = false,
        }.ConnectionString;
        _provider = new ServiceCollection().AddFixtureDataAccess(connectionString).BuildServiceProvider();
        _scope = _provider.CreateAsyncScope();
        _db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _data = new KpiCalcHistoricalAttributionTests.Scenario(_db);
        _workTypeId = Guid.NewGuid();
        _db.WorkTypes.Add(new WorkType
        {
            Id = _workTypeId,
            Code = "AD01",
            Name = "Điều chỉnh",
            Status = RecordStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        _db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = _workTypeId,
            KpiDefinitionId = _data.EmployeeTarget.KpiDefinitionId,
            EffectiveFrom = _data.Quarter.StartDate,
            IsRequired = true,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await _db.SaveChangesAsync();
    }

    // The provider is disposed in DisposeAsync; this only satisfies CA1001 for the disposable field.
    public void Dispose() => _provider?.Dispose();

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _scope.DisposeAsync();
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

    private VerifiedWorkResult Contribution(ActualProgress progress, Guid employee, decimal raw)
    {
        var now = DateTimeOffset.UtcNow;
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = Guid.NewGuid().ToString("N"),
            Title = "Ghi nhận kết quả",
            CreatedBy = _data.SourceManager.EmployeeId,
            AssigneeEmployeeId = employee,
            WorkTypeId = _workTypeId,
            AssignedAt = now,
            UpdatedAt = now,
            Status = WorkStatus.Done,
            Priority = WorkPriority.Medium,
        };
        var transaction = new WorkTransaction
        {
            Id = Guid.NewGuid(),
            Work = work,
            TransactionCode = work.Code,
            Status = WorkTransactionStatus.Matched,
            CreatedAt = now,
            UpdatedAt = now,
        };
        var result = new VerifiedWorkResult
        {
            Id = Guid.NewGuid(),
            WorkTransaction = transaction,
            Status = VerifiedResultStatus.Valid,
            VerifiedAt = now,
            UpdatedAt = now,
        };
        _db.WorkResultItems.Add(new WorkResultItem
        {
            Id = Guid.NewGuid(),
            VerifiedWorkResult = result,
            EmployeeId = employee,
            ActualProgress = progress,
            RawValue = raw,
            MultiplierApplied = 2m,
            Value = 2m * raw,
            UpdatedAt = now,
        });
        return result;
    }

    private async Task PrepareAsync(bool transfer = false, bool missingTarget = false, bool locked = false)
    {
        var b = _data.Record(_data.EmployeeTarget, _date, transfer ? 6 * Billion : Billion);
        var original = Contribution(b, _data.Employee.Id, transfer ? 2 * Billion : Billion);
        _resultId = original.Id;
        _transactionId = original.WorkTransaction!.Id;
        if (transfer)
        {
            Contribution(b, _data.Employee.Id, 4 * Billion);
            var a = _data.Target(_data.Quarter, employee: _data.HlEmployee, parent: _data.HlTarget);
            if (missingTarget)
            {
                a.EffectiveFrom = _date.AddDays(1);
            }
            Contribution(_data.Record(a, missingTarget ? a.EffectiveFrom : _date, 3 * Billion), _data.HlEmployee.Id, 3 * Billion);
        }
        await _db.SaveChangesAsync();
        if (locked)
        {
            _data.Quarter.Status = PeriodStatus.Locked;
            await _db.SaveChangesAsync();
        }
        _db.ChangeTracker.Clear();
    }

    private async Task<LedgerAdjustmentDto> AdjustAsync(
        string kind, decimal? amount = null, string confirmer = "BM-HN", string scope = PermissionScopes.All)
    {
        var permissions = new FakePermissionService(null,
            new UserPermissionDto("verification", "decide", scope, "VERIFICATION_DECIDE"));
        var confirmedBy = await _db.Employees.Where(e => e.EmployeeCode == confirmer).Select(e => e.Id).SingleAsync();
        var service = new LedgerAdjustmentService(_db, TimeProvider.System, permissions);
        var request = new LedgerAdjustmentRequestDto(kind, _data.EmployeeTarget.KpiDefinitionId, amount,
            kind == LedgerAdjustmentKind.EmployeeTransfer ? _data.HlEmployee.Id : null, "Đối soát", confirmedBy);
        return await service.AdjustAsync(_resultId, request, _data.SourceManager.Id, CancellationToken.None);
    }

    private Task<decimal> BalanceAsync(Guid employee) =>
        _db.ActualProgresses.AsNoTracking().Where(p => p.TargetAssignment.EmployeeId == employee
            && p.TargetAssignment.KpiDefinitionId == _data.EmployeeTarget.KpiDefinitionId && p.Status == ActualProgressStatus.Valid)
            .SumAsync(p => p.Value);

    private async Task AssertUnchangedAsync()
    {
        _db.ChangeTracker.Clear();
        var original = await _db.VerifiedWorkResults.SingleAsync(r => r.Id == _resultId);
        Assert.Equal(VerifiedResultStatus.Valid, original.Status);
        Assert.Equal(_transactionId, original.WorkTransactionId);
        Assert.Null(original.InvalidatedAt);
        Assert.Empty(await _db.LedgerAdjustments.ToListAsync());
    }

    [PostgresFact]
    public async Task AD01_1_CorrectionFrom1TyTo800TrieuNetsOnce()
    {
        await PrepareAsync();
        var result = await AdjustAsync(LedgerAdjustmentKind.AmountCorrection, 800_000_000m);
        var conflict = await Assert.ThrowsAsync<BusinessRuleException>(
            () => AdjustAsync(LedgerAdjustmentKind.AmountCorrection, 800_000_000m));
        Assert.Equal(409, conflict.StatusCode);
        Assert.Equal(ErrorCodes.LedgerAdjustmentAlreadyApplied, conflict.ErrorCode);
        _db.ChangeTracker.Clear();
        Assert.Equal(800_000_000m, await BalanceAsync(_data.Employee.Id));
        var audit = await _db.LedgerAdjustments.SingleAsync();
        Assert.Equal(result.Id, audit.Id);
        Assert.Equal(_resultId, audit.OriginalResultId);
        Assert.Equal(Billion, audit.ValueBefore);
        Assert.Equal(800_000_000m, audit.ValueAfter);
        Assert.Equal(_data.SourceManager.EmployeeId, audit.RequestedBy);
        Assert.Equal("BM-HN", (await _db.Employees.SingleAsync(e => e.Id == audit.ConfirmedBy)).EmployeeCode);
        var replacement = await _db.VerifiedWorkResults.Include(r => r.WorkResultItems)
            .SingleAsync(r => r.Id == audit.ReplacementResultId);
        Assert.Equal(_transactionId, replacement.WorkTransactionId);
        Assert.Equal(VerifiedResultStatus.Valid, replacement.Status);
        var item = Assert.Single(replacement.WorkResultItems);
        Assert.Equal(800_000_000m, item.RawValue);
        Assert.Equal(1_600_000_000m, item.Value);
        Assert.Equal(_date, (await _db.ActualProgresses.SingleAsync()).ProgressDate);
    }

    // P2-5 · RM-HN has no account, DM-P1 is the requester, DM-P2 manages another department.
    [PostgresFact]
    public async Task ConfirmerWhoCouldNotDecide_IsRefused()
    {
        await PrepareAsync();
        foreach (var confirmer in new[] { "RM-HN", "DM-P1", "DM-P2" })
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(
                () => AdjustAsync(LedgerAdjustmentKind.Cancellation, confirmer: confirmer, scope: PermissionScopes.Dept));
            Assert.Equal((400, ErrorCodes.LedgerAdjustmentInvalid), (error.StatusCode, error.ErrorCode));
        }

        await AssertUnchangedAsync();
    }

    [PostgresFact]
    public async Task ConfirmerWhoseBranchCoversTheEmployee_IsAccepted()
    {
        await PrepareAsync();
        await AdjustAsync(LedgerAdjustmentKind.Cancellation, scope: PermissionScopes.Dept);
        Assert.Equal(0m, await BalanceAsync(_data.Employee.Id));
    }

    [PostgresFact]
    public async Task AD01_2_CancellationRemovesTheWrongContribution()
    {
        await PrepareAsync();
        var result = await AdjustAsync(LedgerAdjustmentKind.Cancellation);
        Assert.Null(result.ReplacementResultId);
        Assert.Equal(0m, result.ValueAfter);
        _db.ChangeTracker.Clear();
        Assert.Equal(0m, await BalanceAsync(_data.Employee.Id));
        Assert.Equal(VerifiedResultStatus.Invalid, (await _db.VerifiedWorkResults.SingleAsync()).Status);
        Assert.Null((await _db.LedgerAdjustments.SingleAsync()).ReplacementResultId);
    }

    [PostgresFact]
    public async Task AD01_3_TransferTwoTyFromBToAKeepsTotal()
    {
        await PrepareAsync(transfer: true);
        Assert.Equal(3 * Billion, await BalanceAsync(_data.HlEmployee.Id));
        Assert.Equal(6 * Billion, await BalanceAsync(_data.Employee.Id));
        var result = await AdjustAsync(LedgerAdjustmentKind.EmployeeTransfer);
        _db.ChangeTracker.Clear();
        var a = await BalanceAsync(_data.HlEmployee.Id);
        var b = await BalanceAsync(_data.Employee.Id);
        Assert.Equal(5 * Billion, a);
        Assert.Equal(4 * Billion, b);
        Assert.Equal(9 * Billion, a + b);
        Assert.Equal(_data.HlEmployee.Id, result.ToEmployeeId);
        Assert.Equal(_data.Employee.Id, result.FromEmployeeId);
        Assert.Equal(2 * Billion, result.ValueAfter);
    }

    [PostgresFact]
    public async Task AD01_3b_FailureBetweenTheTwoSidesRollsBackBoth()
    {
        await PrepareAsync(transfer: true, missingTarget: true);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => AdjustAsync(LedgerAdjustmentKind.EmployeeTransfer));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.KpiTargetNotAssigned, error.ErrorCode);
        await AssertUnchangedAsync();
        Assert.Equal(3 * Billion, await BalanceAsync(_data.HlEmployee.Id));
        Assert.Equal(6 * Billion, await BalanceAsync(_data.Employee.Id));
    }

    [PostgresFact]
    public async Task AD01_4_LockedPeriodChangesNothing()
    {
        await PrepareAsync(locked: true);
        var error = await Assert.ThrowsAsync<ConflictException>(() => AdjustAsync(LedgerAdjustmentKind.Cancellation));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.PeriodLocked, error.ErrorCode);
        await AssertUnchangedAsync();
        Assert.Equal(Billion, await BalanceAsync(_data.Employee.Id));
    }
}
