using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.CustomerCifEvent;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace G54.UnitTests;

// KPI-CALC Phase 4 / EX04B: NEW_CUST must reach the Evaluation from CIF credits. Runs on migrated PostgreSQL because the
// updated_at trigger that drives the stale guard only exists there.
public sealed class KpiCalcPhase4NewCustPostgresTests : IAsyncLifetime
{
    private static readonly DateOnly Start = new(2026, 10, 1);
    private static readonly DateOnly End = new(2026, 10, 31);
    private static readonly DateTimeOffset SimulatedClose = new(2026, 11, 1, 9, 0, 0, TimeSpan.FromHours(7));
    private readonly string _database = $"g54_p4_newcust_{Guid.NewGuid():N}";
    private ServiceProvider _provider = null!;

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private sealed record Setup(Guid EvaluationId, Guid EmployeeId, Guid ActorId, Guid PeriodId, Guid KpiId);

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
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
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

    [PostgresFact]
    public async Task CreditsEqualEvaluationInputAndSharedCalculator_ReplayAndReversalKeepParity()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await CreditAsync(db, setup, "CIF1", Start);
        await CreditAsync(db, setup, "CIF2", Start);
        var last = await CreditAsync(db, setup, "CIF3", End);
        // The same event sent again returns the same credit and adds nothing.
        Assert.Equal(last.CreditId, (await CreditAsync(db, setup, "CIF3", End)).CreditId);
        await AssertParityAsync(db, setup, 3m);

        await Credits(db).ReverseCreditAsync(last.CreditId!.Value, new("Chứng từ sai"), setup.ActorId, default);
        await AssertParityAsync(db, setup, 2m);
    }

    // The reader trusts the ledger: NEW_CUST progress left over from Work is counted, so it must be gone before scoring.
    [PostgresFact]
    public async Task ProgressWithoutCredit_IsStillScored_AndShowsUpAsAParityGap()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await CreditAsync(db, setup, "CIF1", Start);
        var target = await db.TargetAssignments.SingleAsync(t => t.EvaluationPeriodId == setup.PeriodId && t.KpiDefinitionId == setup.KpiId);
        db.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = target.Id,
            ProgressDate = End,
            Value = 5m,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        Assert.Equal(6m, await ScoredActualAsync(db, setup));
        Assert.Equal(1m, await CreditTotalAsync(db, setup));
    }

    // The second credit of an RM on one day UPDATEs the row and the trigger stamps the machine clock, not the seed clock.
    [PostgresFact]
    public async Task SimulatedCalculationTime_IsStaleAfterSameDayCredits_RealTimeRecalculationPublishesAndLocks()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        // 5D item 1: staleness is the scorer's fingerprint, so the same-day credit that changes the Actual comes after
        // the calculation (two credits before it leave the score current).
        await CreditAsync(db, setup, "CIF1", Start);
        await CalculateAsync(db, setup, new FixedClock(SimulatedClose));
        await CreditAsync(db, setup, "CIF2", Start);
        var stale = await Assert.ThrowsAsync<ConflictException>(() => PublishAsync(db, setup));
        Assert.Equal(ErrorCodes.EvaluationStale, stale.ErrorCode);
        db.ChangeTracker.Clear();
        await SetStatusAsync(db, setup, PerformanceEvaluationStatus.Calculated);

        // N21: the recalculation runs inside the October window (a later clock would be refused as overdue).
        await CalculateAsync(db, setup, new FixedClock(SimulatedClose.AddHours(2)));
        Assert.Equal(1, (await PublishAsync(db, setup)).TotalPublishedEvaluations);
        // The system lock (P5Z-01): on the machine clock 2026-10 is past its autoLockAt.
        Assert.Contains(setup.PeriodId, await Evaluations(db, TimeProvider.System).LockDuePeriodsAsync());
        db.ChangeTracker.Clear();

        // After the lock an event is kept as evidence only; the locked Actual does not move.
        var late = await CreditAsync(db, setup, "CIF9", End);
        Assert.Equal(("PENDING_RECONCILIATION", (string?)ErrorCodes.PeriodLocked), (late.Status, late.Reason));
        Assert.Equal(2m, await CreditTotalAsync(db, setup));
        Assert.Equal(2m, await db.PerformanceContributions.Where(c => c.PerformanceEvaluationId == setup.EvaluationId)
            .Select(c => c.ActualValue).SingleAsync());
    }

    // D05 (a): two same-day credits before the calculation make the trigger stamp the machine clock, but the data the
    // score read has not changed, so the fingerprint keeps it current and it publishes.
    [PostgresFact]
    public async Task SameDayCredits_BeforeTheCalculation_AreNotStale()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await CreditAsync(db, setup, "CIF1", Start);
        await CreditAsync(db, setup, "CIF2", Start);

        await CalculateAsync(db, setup, new FixedClock(SimulatedClose));
        Assert.Equal(1, (await PublishAsync(db, setup)).TotalPublishedEvaluations);
    }

    [PostgresFact]
    public async Task OneCreditPerDay_KeepsTheSimulatedTimeAndIsNotStale()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await CreditAsync(db, setup, "CIF1", Start);
        await CreditAsync(db, setup, "CIF2", End);

        await CalculateAsync(db, setup, new FixedClock(SimulatedClose));
        Assert.Equal(1, (await PublishAsync(db, setup)).TotalPublishedEvaluations);
    }

    // N23 (item 5): while the system lock holds the period row, a publication waits for it, then reads LOCKED and is refused.
    [PostgresFact]
    public async Task Publish_WaitsForTheLockHoldingThePeriodRow_ThenIsRefused()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        db.ChangeTracker.Clear();

        await using var holder = await scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await using var lockTx = await holder.BeginTransactionAsync();
        await using (var take = new NpgsqlCommand("SELECT 1 FROM evaluation_period WHERE id = @id FOR UPDATE", holder, lockTx))
        {
            take.Parameters.AddWithValue("id", setup.PeriodId);
            await take.ExecuteNonQueryAsync();
        }

        await using (var mark = new NpgsqlCommand("UPDATE evaluation_period SET status = 'LOCKED' WHERE id = @id", holder, lockTx))
        {
            mark.Parameters.AddWithValue("id", setup.PeriodId);
            await mark.ExecuteNonQueryAsync();
        }

        var publish = Evaluations(db).PublishPeriodResultsAsync(new PublishPeriodRequestDto(setup.PeriodId), setup.ActorId);

        Assert.NotSame(publish, await Task.WhenAny(publish, Task.Delay(TimeSpan.FromSeconds(2))));
        await lockTx.CommitAsync();
        var refused = await Assert.ThrowsAnyAsync<AppException>(() => publish);
        Assert.Equal(409, refused.StatusCode);
    }

    // N23 (other direction): a publication holding the period row makes the real lock sweep wait. The sweep then reads the
    // evaluation again, finds it PUBLISHED and keeps it so: it never rewrites it as UNPUBLISHED_AT_LOCK.
    [PostgresFact]
    public async Task N23_ThePublishHoldingThePeriodRow_IsFrozenAsPublishedByTheLock()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await CreditAsync(db, setup, "CIF1", Start);
        await CalculateAsync(db, setup, new FixedClock(SimulatedClose));
        db.ChangeTracker.Clear();
        var departmentId = await db.Employees.Where(e => e.Id == setup.EmployeeId).Select(e => e.DepartmentId).SingleAsync();
        var employeeCode = await db.Employees.Where(e => e.Id == setup.EmployeeId).Select(e => e.EmployeeCode).SingleAsync();
        await Evaluations(db).ApproveDepartmentCalibrationAsync(departmentId, new ApproveDepartmentRankingRequestDto(setup.PeriodId), setup.ActorId);
        var approved = await db.PerformanceEvaluations.AsNoTracking().SingleAsync(e => e.Id == setup.EvaluationId);
        var source = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        var barrier = new PeriodRowBarrier();
        await using var publishing = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(source).AddInterceptors(barrier).EnableServiceProviderCaching(false).Options);
        await using var locking = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(source).EnableServiceProviderCaching(false).Options);

        var publish = Evaluations(publishing).PublishPeriodResultsAsync(new PublishPeriodRequestDto(setup.PeriodId), setup.ActorId);
        await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var sweep = Evaluations(locking, new FixedClock(new DateTimeOffset(2026, 11, 13, 9, 0, 0, TimeSpan.FromHours(7)))).LockDuePeriodsAsync();
        Assert.NotSame(sweep, await Task.WhenAny(sweep, Task.Delay(TimeSpan.FromSeconds(2))));
        await using (var watcher = await source.OpenConnectionAsync())
        {
            await using var waiting = new NpgsqlCommand(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", watcher);
            Assert.True((long)(await waiting.ExecuteScalarAsync())! > 0);
        }

        barrier.Release.SetResult();
        var published = await publish.WaitAsync(TimeSpan.FromSeconds(30));
        var locked = await sweep.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(1, published.TotalPublishedEvaluations);
        Assert.Contains(setup.PeriodId, locked);
        var stored = await db.PerformanceEvaluations.AsNoTracking().SingleAsync(e => e.Id == setup.EvaluationId);
        Assert.Equal(PerformanceEvaluationStatus.Final, stored.Status);
        // jsonb reformats the text, so the property is compared, not the string.
        Assert.Equal("PUBLISHED", System.Text.Json.JsonDocument.Parse(stored.SnapshotJson!).RootElement.GetProperty("Kind").GetString());
        Assert.DoesNotContain("UNPUBLISHED_AT_LOCK", stored.SnapshotJson, StringComparison.Ordinal);
        Assert.Equal((approved.FinalTier, approved.TotalScore), (stored.FinalTier, stored.TotalScore));
        var period = await db.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == setup.PeriodId);
        Assert.Equal(PeriodStatus.Locked, period.Status);
        Assert.DoesNotContain(employeeCode, period.RankingPolicySnapshotJson ?? string.Empty, StringComparison.Ordinal);
    }

    // Decision of 25/12/2026: a lock by hand against a second one, or against the system sweep, both holding the period row in
    // turn. One locks; the other request gets 409, and the sweep leaves the period to the manager who locked it.
    [PostgresFact]
    public Task LockByHand_AgainstAnotherManualLock_LocksOnce() => AssertLocksOnceAsync(againstSweep: false);

    [PostgresFact]
    public Task LockByHand_AgainstTheSweep_LocksOnce() => AssertLocksOnceAsync(againstSweep: true);

    private async Task AssertLocksOnceAsync(bool againstSweep)
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await CreditAsync(db, setup, "CIF1", Start);
        await CalculateAsync(db, setup, new FixedClock(SimulatedClose));
        Assert.Equal(1, (await PublishAsync(db, setup)).TotalPublishedEvaluations);
        var source = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        var barrier = new PeriodRowBarrier();
        await using var first = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(source).AddInterceptors(barrier).EnableServiceProviderCaching(false).Options);
        await using var second = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(source).EnableServiceProviderCaching(false).Options);
        // The appeal window ended on 06/11, the system locks on 12/11 at 17:00.
        var beforeDeadline = new FixedClock(new DateTimeOffset(2026, 11, 12, 16, 59, 0, TimeSpan.FromHours(7)));
        var afterDeadline = new FixedClock(new DateTimeOffset(2026, 11, 12, 17, 0, 0, TimeSpan.FromHours(7)));

        var winner = Evaluations(first, beforeDeadline).LockPeriodAsync(setup.PeriodId, setup.ActorId);
        await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Task other = againstSweep
            ? Evaluations(second, afterDeadline).LockDuePeriodsAsync()
            : Evaluations(second, beforeDeadline).LockPeriodAsync(setup.PeriodId, setup.ActorId);
        Assert.NotSame(other, await Task.WhenAny(other, Task.Delay(TimeSpan.FromSeconds(2))));
        barrier.Release.SetResult();

        var result = await winner.WaitAsync(TimeSpan.FromSeconds(30));
        if (other is Task<IReadOnlyList<Guid>> sweep)
        {
            Assert.DoesNotContain(setup.PeriodId, await sweep.WaitAsync(TimeSpan.FromSeconds(30)));
        }
        else
        {
            var refused = await Assert.ThrowsAnyAsync<AppException>(() => other.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal((409, ErrorCodes.PeriodLocked), (refused.StatusCode, refused.ErrorCode));
        }

        var stored = await db.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == setup.PeriodId);
        Assert.Equal(PeriodStatus.Locked, stored.Status);
        var block = System.Text.Json.JsonDocument.Parse(stored.RankingPolicySnapshotJson!).RootElement.GetProperty("lock");
        Assert.Equal(result.LockedBy, block.GetProperty("lockedBy").GetString());
        Assert.Equal(result.LockedAt, block.GetProperty("lockedAt").GetDateTimeOffset());
    }

    // Stops the publication right after it takes the period row (SELECT ... FOR UPDATE runs as a non-query) until released.
    private sealed class PeriodRowBarrier : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> NonQueryExecutedAsync(System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM evaluation_period", StringComparison.Ordinal)
                && command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal) && Held.TrySetResult())
            {
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }

            return result;
        }
    }

    // Review 5D 14b: the branch manager's adjusted tier and the refrozen ranks are one transaction. When the refreeze
    // (the second save) fails, the tier saved just before is rolled back with it.
    [PostgresFact]
    public async Task BranchAdjustment_WhenTheRefreezeFails_KeepsTheApprovedTier()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await CreditAsync(db, setup, "CIF1", Start);
        await CalculateAsync(db, setup, new FixedClock(SimulatedClose));
        db.ChangeTracker.Clear();
        var departmentId = await db.Employees.Where(e => e.Id == setup.EmployeeId).Select(e => e.DepartmentId).SingleAsync();
        await Evaluations(db).ApproveDepartmentCalibrationAsync(departmentId, new ApproveDepartmentRankingRequestDto(setup.PeriodId), setup.ActorId);
        db.ChangeTracker.Clear();
        var approved = await db.PerformanceEvaluations.AsNoTracking().Where(e => e.Id == setup.EvaluationId).Select(e => e.FinalTier).SingleAsync();
        var tiers = await db.RankingTierThresholds.AsNoTracking().OrderBy(t => t.RankOrder).Select(t => t.TierCode).ToListAsync();
        var at = tiers.IndexOf(approved!);
        var lower = tiers[at == tiers.Count - 1 ? at - 1 : at + 1];
        Assert.NotEqual(approved, lower);

        await using (var failing = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>())
            .AddInterceptors(new FailOnSecondSave())
            .EnableServiceProviderCaching(false).Options))
        {
            var adjusting = new EvaluationService(failing, NullLogger<EvaluationService>.Instance,
                new FakePermissionService(null,
                    new UserPermissionDto("evaluation", "calibrate", PermissionScopes.All),
                    new UserPermissionDto("evaluation", "finalize", PermissionScopes.All)),
                new PerformanceScoreCalculator(failing, new PerformanceScoreFormula()), new RecordingNotifier(),
                time: new FixedClock(SimulatedClose.AddHours(3)));
            await Assert.ThrowsAnyAsync<Exception>(() => adjusting.SaveBranchCalibrationAdjustmentsAsync(
                new SubmitCalibrationRequestDto(departmentId, setup.PeriodId, [new(setup.EmployeeId, lower, "Hồ sơ chưa đủ")]), setup.ActorId));
        }

        db.ChangeTracker.Clear();
        Assert.Equal(approved, await db.PerformanceEvaluations.AsNoTracking().Where(e => e.Id == setup.EvaluationId).Select(e => e.FinalTier).SingleAsync());
    }

    /// <summary>Lets the first save (the adjusted tiers) through and fails the second (the refreeze).</summary>
    private sealed class FailOnSecondSave : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        private int _saves;

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            ++_saves == 2
                ? throw new InvalidOperationException("Simulated failure while refreezing the ranks.")
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    // Campaign phase 2: the opening of a campaign customer is the campaign's result, once, next to the account Work of the
    // same customer, and it leaves with the reversal. The campaign and the department report give the same number.
    [PostgresFact]
    public async Task CampaignResult_CountsTheCifOpeningOnce_MatchesTheDepartment_AndFollowsTheReversal()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        var accountKpi = await AddAccountTargetsAsync(db, setup);
        var newCustomers = await AddCampaignAsync(db, "C-NEW", await AddNewCustomerTypeAsync(db, setup), Start, End);
        await AddLeadAsync(db, newCustomers, "CIF1", setup.EmployeeId, At(Start, 23));
        await AddLeadAsync(db, newCustomers, "CIF2", setup.EmployeeId, At(Start, 8));
        await OpenAccountAsync(db, newCustomers, "TX-CIF1");

        var first = await CreditAsync(db, setup, "CIF1", Start);
        await CreditAsync(db, setup, "CIF2", End);
        await CreditAsync(db, setup, "WALK-IN", End);

        await AssertParityAsync(db, setup, 3m);
        Assert.Equal(2m, await CampaignActualAsync(db, setup, newCustomers));
        Assert.Equal((3m, 2m), await DepartmentActualAsync(db, setup, setup.KpiId));
        Assert.Equal((1m, 1m), await DepartmentActualAsync(db, setup, accountKpi));

        await Credits(db).ReverseCreditAsync(first.CreditId!.Value, new("Chứng từ sai"), setup.ActorId, default);
        Assert.Equal(1m, await CampaignActualAsync(db, setup, newCustomers));
        Assert.Equal((2m, 1m), await DepartmentActualAsync(db, setup, setup.KpiId));
    }

    [PostgresFact]
    public async Task CampaignResult_NeedsTheSameEmployeeTheAssignmentFirstAndTheCampaignDates()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await AddAccountTargetsAsync(db, setup);
        var other = await db.Employees.Where(e => e.Id != setup.EmployeeId).Select(e => e.Id).FirstAsync();
        var campaign = await AddCampaignAsync(db, "C-RULES", await AddNewCustomerTypeAsync(db, setup), Start.AddDays(5), End.AddDays(-5));
        var opened = Start.AddDays(10);
        await AddLeadAsync(db, campaign, "OTHER-RM", other, At(Start, 8));
        await AddLeadAsync(db, campaign, "UNASSIGNED", null, null);
        await AddLeadAsync(db, campaign, "ASSIGNED-NEXT-DAY", setup.EmployeeId, At(opened.AddDays(1), 0));
        await AddLeadAsync(db, campaign, "BEFORE-START", setup.EmployeeId, At(Start, 8));
        await AddLeadAsync(db, campaign, "AFTER-END", setup.EmployeeId, At(Start, 8));
        foreach (var cif in new[] { "OTHER-RM", "UNASSIGNED", "ASSIGNED-NEXT-DAY" })
        {
            await CreditAsync(db, setup, cif, opened);
        }

        await CreditAsync(db, setup, "BEFORE-START", Start.AddDays(4));
        await CreditAsync(db, setup, "AFTER-END", End.AddDays(-4));

        Assert.Equal(0m, await CampaignActualAsync(db, setup, campaign));
        Assert.Equal((5m, 0m), await DepartmentActualAsync(db, setup, setup.KpiId));
    }

    [PostgresFact]
    public async Task CampaignResult_InTwoCampaigns_GoesToTheLatestAssignmentBeforeTheOpening()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await AddAccountTargetsAsync(db, setup);
        var type = await AddNewCustomerTypeAsync(db, setup);
        var older = await AddCampaignAsync(db, "C-OLD", type, Start, End);
        var newer = await AddCampaignAsync(db, "C-RECENT", type, Start, End);
        var tooLate = await AddCampaignAsync(db, "C-LATE", type, Start, End);
        await AddLeadAsync(db, older, "CIF1", setup.EmployeeId, At(Start, 8));
        await AddLeadAsync(db, newer, "CIF1", setup.EmployeeId, At(Start.AddDays(2), 8));
        await AddLeadAsync(db, tooLate, "CIF1", setup.EmployeeId, At(Start.AddDays(9), 8));
        await CreditAsync(db, setup, "CIF1", Start.AddDays(5));

        Assert.Equal(0m, await CampaignActualAsync(db, setup, older));
        Assert.Equal(1m, await CampaignActualAsync(db, setup, newer));
        Assert.Equal(0m, await CampaignActualAsync(db, setup, tooLate));
        Assert.Equal((1m, 1m), await DepartmentActualAsync(db, setup, setup.KpiId));
    }

    [PostgresFact]
    public async Task CampaignMeasuredByAnotherKpi_KeepsTheResultOfItsWorks()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var setup = await SetupAsync(db);
        await AddAccountTargetsAsync(db, setup);
        var type = await db.WorkTypes.Select(t => t.Id).SingleAsync();
        var accounts = await AddCampaignAsync(db, "C-ACCOUNT", type, Start, End);
        await AddLeadAsync(db, accounts, "CIF1", setup.EmployeeId, At(Start, 8));
        await OpenAccountAsync(db, accounts, "TX-CIF1");
        Assert.Equal(1m, await CampaignActualAsync(db, setup, accounts));

        await CreditAsync(db, setup, "CIF1", Start);
        Assert.Equal(1m, await CampaignActualAsync(db, setup, accounts));
    }

    private static DateTimeOffset At(DateOnly day, int hour) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.FromHours(7)).ToUniversalTime();

    /// <summary>October targets for the account KPI (the RM's) and for both KPIs on the department; returns the account KPI.</summary>
    private static async Task<Guid> AddAccountTargetsAsync(AppDbContext db, Setup setup)
    {
        var now = DateTimeOffset.UtcNow;
        var accountKpi = await db.KpiDefinitions.Where(k => k.Id != setup.KpiId).Select(k => k.Id).SingleAsync();
        var departmentId = await db.Employees.Where(e => e.Id == setup.EmployeeId).Select(e => e.DepartmentId).SingleAsync();
        foreach (var (kpi, employee, department) in new (Guid, Guid?, Guid?)[]
            { (accountKpi, setup.EmployeeId, null), (accountKpi, null, departmentId), (setup.KpiId, null, departmentId) })
        {
            db.TargetAssignments.Add(new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = kpi,
                EmployeeId = employee,
                DepartmentId = department,
                EvaluationPeriodId = setup.PeriodId,
                Version = 1,
                TargetValue = 10m,
                EffectiveFrom = Start,
                Status = TargetAssignmentStatus.Active,
                AssignedAt = now,
                ApprovedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await db.SaveChangesAsync();
        return accountKpi;
    }

    private static async Task<Guid> AddNewCustomerTypeAsync(AppDbContext db, Setup setup)
    {
        var type = new WorkType { Id = Guid.NewGuid(), Code = "WT-NEW", Name = "WT-NEW", Status = RecordStatus.Active, UpdatedAt = DateTimeOffset.UtcNow };
        db.WorkTypes.Add(type);
        db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = type.Id,
            KpiDefinitionId = setup.KpiId,
            IsRequired = true,
            EffectiveFrom = Start,
            Multiplier = 1m,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return type.Id;
    }

    private static async Task<Guid> AddCampaignAsync(AppDbContext db, string code, Guid workTypeId, DateOnly start, DateOnly end)
    {
        var now = DateTimeOffset.UtcNow;
        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            StartDate = start,
            EndDate = end,
            Status = BusinessCampaignStatus.Running,
            UpdatedAt = now,
            BusinessObjective = new BusinessObjective
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = code,
                StartDate = Start,
                EndDate = End,
                Status = BusinessObjectiveStatus.Active,
                UpdatedAt = now,
            },
        };
        campaign.CampaignWorkTypes.Add(new CampaignWorkType { Id = Guid.NewGuid(), WorkTypeId = workTypeId, UpdatedAt = now });
        db.BusinessCampaigns.Add(campaign);
        await db.SaveChangesAsync();
        return campaign.Id;
    }

    private static async Task AddLeadAsync(AppDbContext db, Guid campaignId, string cif, Guid? employeeId, DateTimeOffset? assignedAt)
    {
        db.CampaignCustomers.Add(new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaignId,
            CustomerCif = cif,
            CustomerName = cif,
            AssigneeEmployeeId = employeeId,
            AssignedAt = assignedAt,
            ContactStatus = CampaignContactStatus.NotContacted,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>One account opened by a Work of the campaign: the account KPI gets 1, through the real reconciliation.</summary>
    private static async Task OpenAccountAsync(AppDbContext db, Guid campaignId, string code)
    {
        db.ChangeTracker.Clear();
        await db.Works.Where(w => w.Code == "W2").ExecuteUpdateAsync(w => w.SetProperty(x => x.BusinessCampaignId, campaignId));
        var work = await db.Works.AsNoTracking().SingleAsync(w => w.Code == "W2");
        await KpiCalcPhase3LedgerTests.ImportAsync(db, work, code, 100m, Start);
        db.ChangeTracker.Clear();
        await new WorkTransactionService(db, new FixedClock(SimulatedClose.AddHours(-1)))
            .AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto([code]));
        db.ChangeTracker.Clear();
    }

    /// <summary>The campaign's KPI result; the list and the detail must agree on it.</summary>
    private static async Task<decimal?> CampaignActualAsync(AppDbContext db, Setup setup, Guid campaignId)
    {
        db.ChangeTracker.Clear();
        var service = new CampaignService(db, NullLogger<CampaignService>.Instance, new FixedClock(SimulatedClose.AddDays(-1)), CampaignTestAccess.All(db));
        var detail = (await service.GetCampaignByIdAsync(campaignId, setup.ActorId)).ActualValue;
        var listed = (await service.GetCampaignsAsync(null, null, null, 1, 20, setup.ActorId)).Campaigns.Items.Single(c => c.Id == campaignId);
        Assert.Equal(detail, listed.ActualValue);
        return detail;
    }

    /// <summary>Actual and campaign part of one KPI in the October report of the RM's department.</summary>
    private static async Task<(decimal? Actual, decimal? Campaign)> DepartmentActualAsync(AppDbContext db, Setup setup, Guid kpiId)
    {
        db.ChangeTracker.Clear();
        var departmentId = await db.Employees.Where(e => e.Id == setup.EmployeeId).Select(e => e.DepartmentId).SingleAsync();
        var overview = await new DepartmentService(db,
                new FakePermissionService(null, new UserPermissionDto("organization", "read", PermissionScopes.All, "ORGANIZATION_READ")),
                new FixedClock(SimulatedClose.AddDays(-1)), Options.Create(new SystemParametersOptions()))
            .GetOverviewAsync(setup.ActorId, departmentId, setup.PeriodId);
        var row = overview.Performance.KpiGroups.SelectMany(g => g.Kpis).Single(k => k.KpiDefinitionId == kpiId);
        return (row.ActualValue, row.CampaignActualValue);
    }

    private static CustomerKpiCreditService Credits(AppDbContext db) => new(db, new FixedClock(SimulatedClose.AddHours(-1)),
        new FakePermissionService(null, new UserPermissionDto("verification", "decide", "Dept")));

    private static async Task<CustomerCifEventResultDto> CreditAsync(AppDbContext db, Setup setup, string cif, DateOnly date)
    {
        // One context per event, as PostSeed does.
        db.ChangeTracker.Clear();
        var result = await Credits(db).RecordCifOpeningAsync(
            new RecordCifOpeningRequestDto(cif, cif, date, setup.EmployeeId, "SEED", $"OPEN-{cif}"), setup.ActorId, default);
        db.ChangeTracker.Clear();
        return result;
    }

    private static Task<decimal> CreditTotalAsync(AppDbContext db, Setup setup) => db.CustomerKpiCredits
        .Where(c => c.EmployeeId == setup.EmployeeId && c.Status == CustomerKpiCreditStatus.Recorded
            && c.ProgressDate >= Start && c.ProgressDate <= End)
        .SumAsync(c => c.Value);

    private static async Task<decimal?> ScoredActualAsync(AppDbContext db, Setup setup)
    {
        db.ChangeTracker.Clear();
        var evaluation = await db.PerformanceEvaluations.Include(e => e.Employee).Include(e => e.EvaluationPeriod)
            .Include(e => e.EvaluationProfile).ThenInclude(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition)
            .ThenInclude(k => k!.KpiGroup).SingleAsync(e => e.Id == setup.EvaluationId);
        var scored = await new PerformanceScoreCalculator(db, new PerformanceScoreFormula()).CalculateAsync(
            [new PerformanceScoreSubject(setup.EmployeeId, evaluation.Employee.DepartmentId, evaluation.EvaluationProfile,
                new Dictionary<Guid, QualitativeScoreInputDto>())], evaluation.EvaluationPeriod);
        return Assert.Single(Assert.Single(scored[setup.EmployeeId].Groups).Kpis).ActualValue;
    }

    private static async Task AssertParityAsync(AppDbContext db, Setup setup, decimal expected)
    {
        db.ChangeTracker.Clear();
        var rows = await db.ActualProgresses.Where(a => a.TargetAssignment.EmployeeId == setup.EmployeeId
                && a.TargetAssignment.KpiDefinitionId == setup.KpiId && a.Status == ActualProgressStatus.Valid)
            .Select(a => new KpiActualRow(a.Value, a.Denominator)).ToListAsync();
        Assert.Equal(expected, await CreditTotalAsync(db, setup));
        Assert.Equal(expected, KpiActualCalculator.Aggregate(KpiAggregationType.Sum, "KH", rows).Actual);
        Assert.Equal(expected, await ScoredActualAsync(db, setup));
    }

    private static async Task CalculateAsync(AppDbContext db, Setup setup, TimeProvider clock)
    {
        db.ChangeTracker.Clear();
        await new PerformanceEvaluationService(db,
            new FakePermissionService(null, new UserPermissionDto("evaluation", "calculate", "Dept")),
            new PerformanceScoreCalculator(db, new PerformanceScoreFormula(), time: clock), clock,
            NullLogger<PerformanceEvaluationService>.Instance).CalculateAsync(setup.ActorId, setup.EvaluationId);
        await SetStatusAsync(db, setup, PerformanceEvaluationStatus.Submitted);
    }

    // Stands in for the calibration submission, which is outside this test.
    private static async Task SetStatusAsync(AppDbContext db, Setup setup, PerformanceEvaluationStatus status)
    {
        db.ChangeTracker.Clear();
        await db.PerformanceEvaluations.Where(e => e.Id == setup.EvaluationId)
            .ExecuteUpdateAsync(e => e.SetProperty(x => x.Status, status));
    }

    // N21: publishing runs at the simulated close, inside the October window; the lock passes the machine clock.
    private static EvaluationService Evaluations(AppDbContext db, TimeProvider? clock = null) => new(db, NullLogger<EvaluationService>.Instance,
        new FakePermissionService(null, new UserPermissionDto("evaluation", "finalize", PermissionScopes.All)),
        new PerformanceScoreCalculator(db, new PerformanceScoreFormula()), new RecordingNotifier(),
        time: clock ?? new FixedClock(SimulatedClose.AddHours(3)));

    // P5D-06: only an approved department is published, so the department is approved first (a stale score is refused
    // there with EVALUATION_STALE, the code this test expects).
    private static async Task<PublishPeriodResultDto> PublishAsync(AppDbContext db, Setup setup)
    {
        db.ChangeTracker.Clear();
        var departmentId = await db.Employees.Where(e => e.Id == setup.EmployeeId).Select(e => e.DepartmentId).SingleAsync();
        await Evaluations(db).ApproveDepartmentCalibrationAsync(departmentId, new ApproveDepartmentRankingRequestDto(setup.PeriodId), setup.ActorId);
        db.ChangeTracker.Clear();
        return await Evaluations(db).PublishPeriodResultsAsync(new PublishPeriodRequestDto(setup.PeriodId, null), setup.ActorId);
    }

    private static async Task<Setup> SetupAsync(AppDbContext db)
    {
        var (request, actor, _) = await KpiCalcPhase3CustomerTests.SetupAsync(db);
        var now = DateTimeOffset.UtcNow;
        var employee = await db.Employees.SingleAsync(e => e.Id == request.CreditedEmployeeId);
        await db.EmployeeDepartmentHistories.ExecuteUpdateAsync(h => h.SetProperty(x => x.EffectiveFrom, Start));
        // Same settings as KPI_NEW_CUST in the catalog: 40 points per customer, incentive capped at 110%.
        var kpi = await db.KpiDefinitions.SingleAsync(k => k.CreditedFromCifEvent);
        kpi.PointsPerUnit = 40m;
        kpi.AllowIncentive = true;
        kpi.MaxAchievementPercent = 110m;
        var quarter = await db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Quarter && p.EndDate == new DateOnly(2026, 12, 31));
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-10",
            Name = "2026-10",
            PeriodType = PeriodType.Month,
            ParentPeriodId = quarter.Id,
            StartDate = Start,
            EndDate = End,
            Status = PeriodStatus.Open,
            UpdatedAt = now,
        };
        db.EvaluationPeriods.Add(period);
        // P5D-06: publishing needs everyone in the evaluation ready; the RM is this test's only subject, so the maker and
        // checker of the shared fixture move to a position without a profile.
        var otherPosition = new JobPosition { Id = Guid.NewGuid(), Code = "P4-OTHER", Title = "P4-OTHER", Status = RecordStatus.Active, LastSyncAt = now, UpdatedAt = now };
        db.JobPositions.Add(otherPosition);
        await db.SaveChangesAsync();
        await db.Employees.Where(e => e.Id != employee.Id && e.JobPositionId == employee.JobPositionId)
            .ExecuteUpdateAsync(e => e.SetProperty(x => x.JobPositionId, otherPosition.Id));
        db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = employee.Id,
            EvaluationPeriodId = period.Id,
            Version = 1,
            TargetValue = 10m,
            EffectiveFrom = Start,
            Status = TargetAssignmentStatus.Active,
            AssignedAt = now,
            ApprovedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = employee.JobPositionId,
            Code = "P4",
            Name = "P4",
            Version = 1,
            EffectiveFrom = new(2026, 1, 1),
            Status = EvaluationProfileStatus.Draft,
            UpdatedAt = now,
        };
        var root = new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            Name = "KD",
            WeightPercent = 100m,
            DisplayOrder = 1,
            UpdatedAt = now,
        };
        db.EvaluationProfiles.Add(profile);
        db.EvaluationProfileItems.AddRange(root, new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            ParentItemId = root.Id,
            KpiDefinitionId = kpi.Id,
            WeightPercent = 100m,
            DisplayOrder = 1,
            UpdatedAt = now,
        });
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = profile.Id,
            DepartmentId = employee.DepartmentId,
            Status = PerformanceEvaluationStatus.Draft,
            FinalTier = "B",
            UpdatedAt = now,
        };
        db.PerformanceEvaluations.Add(evaluation);
        await db.SaveChangesAsync();
        profile.Status = EvaluationProfileStatus.Active;
        profile.ApprovedAt = now;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return new Setup(evaluation.Id, employee.Id, actor, period.Id, kpi.Id);
    }
}
