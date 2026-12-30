using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Dtos.TargetAssignment;
using G54.BLL.Dtos.Verification;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// Period lock against the real schema: the guard must reject a locked period before anything is written, and the database
/// triggers, foreign keys and the serializable verification transaction must stay consistent afterwards.
/// </summary>
public sealed class PeriodLockPostgresTests : IAsyncLifetime
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    private string _database = null!;
    private ServiceProvider _provider = null!;
    private Guid _adminAccount;
    private Guid _checkerAccount;
    private Guid _branchId;
    private Guid _deptId;
    private Guid _makerId;
    private Guid _kpiId;
    private Guid _yearId;
    private Guid _q1Id;
    private Guid _monthPeriodId;
    private Guid _workTypeId;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_lock_{Guid.NewGuid():N}";
        await TestPostgres.CreateMigratedDatabaseAsync(_database);

        var services = new ServiceCollection();
        services.AddDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString);
        // Each test owns a unique data source; do not retain its EF provider in the process-wide cache.
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false).Options);
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IPermissionService, AllPermissions>();
        services.AddScoped<IWorkingDayCalendar, WeekdayWorkingDayCalendar>();
        services.AddScoped<INotifier, RecordingNotifier>();
        services.AddScoped<ITargetAssignmentService, TargetAssignmentService>();
        services.AddScoped<ITargetChangeLogService, NoOpTargetChangeLogService>();
        services.AddScoped<IDepartmentService, NoOpDepartmentService>();
        services.AddScoped<ITargetPlanDraftService, NoOpTargetPlanDraftService>();
        services.AddScoped<ITargetSetupService, TargetSetupService>();
        services.AddScoped(provider => new VerificationService(
            provider.GetRequiredService<AppDbContext>(),
            NullLogger<VerificationService>.Instance,
            TimeProvider.System,
            provider.GetRequiredService<IPermissionService>()));
        _provider = services.BuildServiceProvider();

        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SeedAsync(db);
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    private async Task SeedAsync(AppDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var branch = Department("LK-B", DepartmentLevelType.Branch, null, now);
        var dept = Department("LK-D", DepartmentLevelType.Department, branch.Id, now);
        db.Departments.AddRange(branch, dept);
        var job = new JobPosition { Id = Guid.NewGuid(), Code = "LK-J", Title = "Job", Status = RecordStatus.Active, LastSyncAt = now, UpdatedAt = now };
        db.JobPositions.Add(job);
        await db.SaveChangesAsync();

        var admin = Employee("LK-ADM", branch.Id, job.Id, now);
        var maker = Employee("LK-MAKER", dept.Id, job.Id, now);
        var checker = Employee("LK-CHECKER", dept.Id, job.Id, now);
        db.Employees.AddRange(admin, maker, checker);
        await db.SaveChangesAsync();
        var adminAccount = Account(admin, "lk-adm", now);
        var checkerAccount = Account(checker, "lk-checker", now);
        db.Accounts.AddRange(adminAccount, checkerAccount);

        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "LK-G", Name = "G", Status = KpiStatus.Active, UpdatedAt = now };
        db.KpiGroups.Add(group);
        await db.SaveChangesAsync();
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "LK-SUM",
            Name = "Sum",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "LK-WT", Name = "WT", ProductCode = "TX", Status = RecordStatus.Active, UpdatedAt = now };
        db.KpiDefinitions.Add(kpi);
        db.WorkTypes.Add(workType);
        await db.SaveChangesAsync();
        db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = workType.Id,
            KpiDefinitionId = kpi.Id,
            IsRequired = true,
            EffectiveFrom = Today.AddDays(-365),
            UpdatedAt = now,
        });

        // The schema enforces YEAR > QUARTER > MONTH. All periods start OPEN; the tests flip individual ones.
        var year = Period("2026", PeriodType.Year, null, new(2026, 1, 1), new(2026, 12, 31), now);
        var q1 = Period("2026-Q1", PeriodType.Quarter, year.Id, new(2026, 1, 1), new(2026, 3, 31), now);
        var jan = Period("2026-01", PeriodType.Month, q1.Id, new(2026, 1, 1), new(2026, 1, 31), now);
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.Add(q1);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.Add(jan);
        await db.SaveChangesAsync();

        (_adminAccount, _checkerAccount, _branchId, _deptId, _makerId, _kpiId, _yearId, _q1Id, _monthPeriodId, _workTypeId) =
            (adminAccount.Id, checkerAccount.Id, branch.Id, dept.Id, maker.Id, kpi.Id, year.Id, q1.Id, jan.Id, workType.Id);
    }

    private static Department Department(string code, DepartmentLevelType level, Guid? parent, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        LevelType = level,
        ParentDepartmentId = parent,
        Status = RecordStatus.Active,
        LastSyncAt = now,
        UpdatedAt = now,
    };

    private static Employee Employee(string code, Guid departmentId, Guid jobId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code.ToLowerInvariant()}@x.local",
        DepartmentId = departmentId,
        JobPositionId = jobId,
        Status = EmployeeStatus.Active,
        LastSyncAt = now,
        UpdatedAt = now,
    };

    private static Account Account(Employee employee, string username, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeId = employee.Id,
        Username = username,
        PasswordHash = "h",
        LastSyncAt = now,
        UpdatedAt = now,
    };

    private static EvaluationPeriod Period(string code, PeriodType type, Guid? parent, DateOnly start, DateOnly end, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        PeriodType = type,
        ParentPeriodId = parent,
        StartDate = start,
        EndDate = end,
        Status = PeriodStatus.Open,
        UpdatedAt = now,
    };

    private async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private async Task<int> CountAsync(Func<AppDbContext, IQueryable<object>> query)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>()).CountAsync();
    }

    // ----- target-assignments: create / allocations / period-allocations ------------------------------------

    // ----- confirm ---------------------------------------------------------------------------------------

    // ----- verification: approved result into a locked period ----------------------------------------------

    private async Task<Guid> SeedSubmittedWorkAsync(PeriodStatus periodStatus)
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        // A month that covers today, under its own YEAR > QUARTER chain (the schema rejects orphan periods).
        // The parents stay OPEN so only the month's status decides the outcome.
        var tag = Guid.NewGuid().ToString("N")[..8];
        var parentStart = Today.AddDays(-30);
        var parentEnd = Today.AddDays(30);
        var yearOfToday = Period($"LKY-{tag}", PeriodType.Year, null, parentStart, parentEnd, now);
        db.EvaluationPeriods.Add(yearOfToday);
        await db.SaveChangesAsync();
        var quarter = Period($"LKQ-{tag}", PeriodType.Quarter, yearOfToday.Id, parentStart, parentEnd, now);
        db.EvaluationPeriods.Add(quarter);
        await db.SaveChangesAsync();
        var period = Period($"LKM-{tag}", PeriodType.Month, quarter.Id, Today.AddDays(-5), Today.AddDays(5), now);
        period.Status = periodStatus;
        db.EvaluationPeriods.Add(period);
        await db.SaveChangesAsync();
        db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = _kpiId,
            EmployeeId = _makerId,
            EvaluationPeriodId = period.Id,
            Version = 1,
            TargetValue = 100,
            Status = TargetAssignmentStatus.Active,
            AssignedAt = now,
            ApprovedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = $"LK-W-{Guid.NewGuid():N}"[..14],
            Title = "Work",
            WorkTypeId = _workTypeId,
            AssigneeEmployeeId = _makerId,
            CreatedBy = _makerId,
            Status = WorkStatus.Submitted,
            Priority = WorkPriority.Medium,
            UpdatedAt = now,
        };
        db.Works.Add(work);
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmitterEmployeeId = _makerId,
            SubmissionNo = 1,
            Status = SubmissionStatus.Submitted,
            SubmittedAt = now,
            UpdatedAt = now,
        };
        db.ResultSubmissions.Add(submission);
        await db.SaveChangesAsync();
        return submission.Id;
    }

    private Task<VerificationDecisionResultDto> ApproveAsync(Guid submissionId) =>
        RunAsync(sp => sp.GetRequiredService<VerificationService>().SubmitDecisionAsync(
            submissionId,
            _checkerAccount,
            new SubmitVerificationDecisionDto { Decision = "APPROVED" }));

    /// <summary>Sends a code of the submission's work whose Core Banking row (dated today, COUNT KPI) is already imported.</summary>
    private Task<WorkTransactionDto> ImportAsync(Guid submissionId) => RunAsync(async sp =>
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var workId = await db.ResultSubmissions.Where(s => s.Id == submissionId).Select(s => s.WorkId).SingleAsync();
        var code = $"LK-{Guid.NewGuid():N}".ToUpperInvariant();
        db.ImportedTransactions.Add(new ImportedTransaction
        {
            Id = Guid.NewGuid(),
            ImportBatch = new ImportBatch { Id = Guid.NewGuid(), FileName = "tx.xlsx", ImportedBy = _makerId, ImportedAt = DateTimeOffset.UtcNow, TotalRows = 1, ImportedRows = 1 },
            TransactionCode = code,
            EmployeeId = _makerId,
            ProductCode = "TX",
            TransactionDate = Today,
            Amount = 10m,
        });
        await db.SaveChangesAsync();
        var result = await new WorkTransactionService(db, TimeProvider.System).AddAsync(workId, _makerId, new AddWorkTransactionsRequestDto([code]));
        return result.Items.Single(i => i.TransactionCode == code);
    });

    // W01: approval confirms the dossier, so a locked period neither blocks it nor receives anything.
    [PostgresFact]
    public async Task Approve_InALockedPeriod_ConfirmsTheDossierAndWritesNoProgress()
    {
        var submissionId = await SeedSubmittedWorkAsync(PeriodStatus.Locked);

        var approved = await ApproveAsync(submissionId);

        Assert.Equal("APPROVED", approved.SubmissionStatus);
        Assert.Equal(1, await CountAsync(db => db.VerifiedWorkResults));
        Assert.Equal(0, await CountAsync(db => db.WorkResultItems));
        Assert.Equal(0, await CountAsync(db => db.ActualProgresses));
    }

    // Refactor 1.4: a write refused because the period is overdue gives its row lock back at once, not when the context goes.
    [PostgresFact]
    public async Task EvaluationWrite_RefusedAsOverdue_ReleasesThePeriodRow()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var service = new EvaluationService(
            db,
            NullLogger<EvaluationService>.Instance,
            scope.ServiceProvider.GetRequiredService<IPermissionService>(),
            new PerformanceScoreCalculator(db, new PerformanceScoreFormula()),
            new RecordingNotifier());

        var refused = await Assert.ThrowsAsync<ConflictException>(() =>
            service.PublishPeriodResultsAsync(new PublishPeriodRequestDto(_monthPeriodId, null), _adminAccount));

        Assert.Equal(ErrorCodes.PeriodLocked, refused.ErrorCode);
        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(TestPostgres.AdminConnectionString) { Database = _database, Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var take = new NpgsqlCommand("SELECT 1 FROM evaluation_period WHERE id = $1 FOR UPDATE NOWAIT", connection, transaction)
        {
            Parameters = { new NpgsqlParameter { Value = _monthPeriodId } },
        };
        Assert.Equal(1, await take.ExecuteScalarAsync());
        Assert.Null(db.Database.CurrentTransaction);
    }

    [PostgresFact]
    public async Task Import_IntoAnOpenOrInReviewPeriod_WritesProgress()
    {
        Assert.Equal(WorkTransactionStatus.Matched, (await ImportAsync(await SeedSubmittedWorkAsync(PeriodStatus.Open))).Status);
        Assert.Equal(WorkTransactionStatus.Matched, (await ImportAsync(await SeedSubmittedWorkAsync(PeriodStatus.InReview))).Status);

        // Two different periods cover today; the one ending first wins, so both credits land on the same open target row set.
        Assert.Equal(2, await CountAsync(db => db.WorkResultItems));
    }

    [Theory]
    [InlineData(PeriodType.Month, PeriodStatus.Locked, false)]
    [InlineData(PeriodType.Month, PeriodStatus.Closed, false)]
    [InlineData(PeriodType.Quarter, PeriodStatus.Locked, false)]
    [InlineData(PeriodType.Year, PeriodStatus.Open, true)]
    public async Task Import_BlockedByBusinessMonthOrParent_WritesNothing(
        PeriodType type, PeriodStatus status, bool hardLocked)
    {
        var submissionId = await SeedSubmittedWorkAsync(PeriodStatus.Open);
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var period = await db.EvaluationPeriods.SingleAsync(p => p.PeriodType == type && p.Code.StartsWith("LK"));
        period.Status = status;
        period.HardLockedThrough = hardLocked ? new DateOnly(Today.Year, Today.Month, 1) : null;
        await db.SaveChangesAsync();

        var code = await ImportAsync(submissionId);

        Assert.Equal(WorkTransactionStatus.InReview, code.Status);
        Assert.Equal(hardLocked ? ErrorCodes.MonthHardLocked : ErrorCodes.PeriodLocked, code.Reason);
        Assert.Equal(0, await CountAsync(x => x.VerifiedWorkResults));
        Assert.Equal(0, await CountAsync(x => x.WorkResultItems));
        Assert.Equal(0, await CountAsync(x => x.ActualProgresses));
        Assert.Equal(SubmissionStatus.Submitted, await db.ResultSubmissions.Select(s => s.Status).SingleAsync());
    }

    // ----- carried_over_to_period_id: migration / FK sanity against the real schema ------------------------

    [PostgresFact]
    public async Task ResultSubmission_CarriedOverToPeriodId_PersistsAndRestrictsDeleteOfTheTargetPeriod()
    {
        var submission = await RunAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var work = new Work
            {
                Id = Guid.NewGuid(),
                Code = $"LK-CO-{Guid.NewGuid():N}"[..14],
                Title = "Carry-over work",
                AssigneeEmployeeId = _makerId,
                CreatedBy = _makerId,
                Status = WorkStatus.Submitted,
                Priority = WorkPriority.Medium,
                UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Works.Add(work);
            var row = new ResultSubmission
            {
                Id = Guid.NewGuid(),
                WorkId = work.Id,
                SubmitterEmployeeId = _makerId,
                SubmissionNo = 1,
                Status = SubmissionStatus.Submitted,
                SubmittedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
                CarriedOverToPeriodId = _monthPeriodId,
            };
            db.ResultSubmissions.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        });

        // The column round-trips through the real schema and the FK resolves against evaluation_period.
        var storedPeriodId = await RunAsync(async sp =>
            (await sp.GetRequiredService<AppDbContext>().ResultSubmissions.AsNoTracking().SingleAsync(r => r.Id == submission))
                .CarriedOverToPeriodId);
        Assert.Equal(_monthPeriodId, storedPeriodId);

        // fk_result_submission_carried_over_period is Restrict: the referenced period cannot be deleted while
        // a result submission still points to it.
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.EvaluationPeriods.Remove(await db.EvaluationPeriods.SingleAsync(p => p.Id == _monthPeriodId));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private sealed class AllPermissions : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([new("verification", "decide", "All")]);

        public Task<bool> HasPermissionAsync(Guid id, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task InvalidateUserPermissionsAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
