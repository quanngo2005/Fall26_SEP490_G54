using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Appeal;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace G54.UnitTests;

/// <summary>Checks two-level appeal workflow against real PostgreSQL enums, constraints, and transactions.</summary>
public sealed class AppealDecisionPostgresTests : IAsyncLifetime
{
    private string _database = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_appeal_{Guid.NewGuid():N}";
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
        await using var terminate = new NpgsqlCommand(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid()",
            connection);
        terminate.Parameters.AddWithValue("db", _database);
        await terminate.ExecuteNonQueryAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\"", connection);
        await drop.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task TwoLevelWorkAndRiskEventFlows_PersistOnRealPostgres()
    {
        if (_provider is null)
        {
            return;
        }

        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        var branch = new Department { Id = Guid.NewGuid(), Code = "BR-PG", Name = "CN PG", LevelType = DepartmentLevelType.Branch, Status = RecordStatus.Active, UpdatedAt = now };
        var dept = new Department { Id = Guid.NewGuid(), Code = "D-PG", Name = "Phòng PG", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch.Id, Status = RecordStatus.Active, UpdatedAt = now };
        var job = new JobPosition { Id = Guid.NewGuid(), Code = "SO-PG", Title = "Sales PG", Status = RecordStatus.Active, UpdatedAt = now };
        db.Departments.AddRange(branch, dept);
        db.JobPositions.Add(job);

        var maker = Employee("MK1", dept.Id, job.Id, now);
        var checker = Employee("CK1", branch.Id, job.Id, now);
        db.Employees.AddRange(maker, checker);

        var makerAcc = new Account { Id = Guid.NewGuid(), EmployeeId = maker.Id, Username = "mk1", PasswordHash = "x", UpdatedAt = now };
        var checkerAcc = new Account { Id = Guid.NewGuid(), EmployeeId = checker.Id, Username = "ck1", PasswordHash = "x", UpdatedAt = now };
        db.Accounts.AddRange(makerAcc, checkerAcc);

        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "PG-2026",
            Name = "PG Year 2026",
            PeriodType = PeriodType.Year,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = PeriodStatus.Open,
            UpdatedAt = now,
        };
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = job.Id,
            Code = "PROF-PG",
            Name = "Profile PG",
            Version = 1,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            Status = EvaluationProfileStatus.Draft,
            UpdatedAt = now,
        };
        db.EvaluationProfiles.Add(profile);
        db.EvaluationProfileItems.Add(new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            Name = "Root Group",
            WeightPercent = 100m,
            DisplayOrder = 1,
            UpdatedAt = now,
        });
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = maker.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = profile.Id,
            DepartmentId = dept.Id,
            Status = PerformanceEvaluationStatus.Calculated,
            TotalScore = 82m,
            NumbersPublishedAt = now,
            CalculatedAt = now,
            UpdatedAt = now,
        };
        db.EvaluationPeriods.Add(period);
        db.PerformanceEvaluations.Add(evaluation);

        var wt = new WorkType { Id = Guid.NewGuid(), Code = "WT-PG", Name = "CASA", ProductCode = "CASA", Status = RecordStatus.Active, UpdatedAt = now };
        db.WorkTypes.Add(wt);
        var work = new Work
        {
            Id = Guid.NewGuid(),
            WorkTypeId = wt.Id,
            AssigneeEmployeeId = maker.Id,
            CreatedBy = checker.Id,
            Code = "TSK-PG-1",
            Title = "Work PG",
            CustomerCif = "CIF-PG-1",
            TargetValue = 10m,
            Status = WorkStatus.Submitted,
            Priority = WorkPriority.Medium,
            AssignedAt = now,
            UpdatedAt = now,
        };
        db.Works.Add(work);

        var risk = new RiskEvent
        {
            Id = Guid.NewGuid(),
            CodeNo = 9001,
            Code = "RSK-PG-9001",
            EmployeeId = maker.Id,
            RecordedBy = checker.Id,
            EventType = "COMPLIANCE",
            Description = "PG Risk",
            Severity = RiskEventSeverity.High,
            PenaltyPoints = 10m,
            Status = RiskEventStatus.Confirmed,
            OccurredAt = now,
            RecordedAt = now,
            UpdatedAt = now,
        };
        db.RiskEvents.Add(risk);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new AppealService(
            db,
            new AllPermissions(),
            new StorageService(new ConfigurationBuilder().Build(), NullLogger<StorageService>.Instance),
            NullLogger<AppealService>.Instance,
            TimeProvider.System,
            Options.Create(new SystemParametersOptions()));

        var workAppeal = await service.CreateEvaluationAppealAsync(
            evaluation.Id,
            makerAcc.Id,
            new CreateEvaluationAppealRequestDto { AppealType = AppealTypes.Work, WorkId = work.Id, Reason = "Lệch Core Banking" });
        await service.DmReviewAppealAsync(workAppeal.Id, checkerAcc.Id, new DmReviewAppealRequestDto { Action = DmAppealActions.Forward, Note = "Chuyển BM" });
        var sync = await service.SubmitWorkAppealsToHeadOfficeAsync(checkerAcc.Id, new SubmitWorkAppealsToHeadOfficeRequestDto { PeriodId = period.Id });
        Assert.Equal(1, sync.ProcessedCount);
        Assert.Equal("ACCEPTED", sync.Appeals[0].Status);

        var riskAppeal = await service.CreateEvaluationAppealAsync(
            evaluation.Id,
            makerAcc.Id,
            new CreateEvaluationAppealRequestDto { AppealType = AppealTypes.RiskEvent, RiskEventId = risk.Id, Reason = "Sai sót ghi nhận rủi ro" });
        await service.DmReviewAppealAsync(riskAppeal.Id, checkerAcc.Id, new DmReviewAppealRequestDto { Action = DmAppealActions.Forward, Note = "Chuyển QA" });
        var qaAccepted = await service.QaDecideAppealAsync(riskAppeal.Id, checkerAcc.Id, new QaDecideAppealRequestDto { Decision = QaAppealDecisions.Accept, Note = "Rút sự kiện rủi ro" });
        Assert.Equal("ACCEPTED", qaAccepted.Status);

        db.ChangeTracker.Clear();
        Assert.Equal(RiskEventStatus.Dismissed, (await db.RiskEvents.SingleAsync(r => r.Id == risk.Id)).Status);
        Assert.Equal(WorkTransactionStatus.Matched, (await db.WorkTransactions.SingleAsync(t => t.WorkId == work.Id)).Status);
    }

    private static Employee Employee(string code, Guid departmentId, Guid jobId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code}@example.test",
        DepartmentId = departmentId,
        JobPositionId = jobId,
        Status = EmployeeStatus.Active,
        LastSyncAt = now,
        UpdatedAt = now,
    };

    private sealed class AllPermissions : IPermissionService
    {
        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([new("*", "*", "All")]);

        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<bool> HasPermissionAsync(Guid accountId, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task InvalidateUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
