using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Handover;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace G54.UnitTests;

/// <summary>
/// A work handed over against the real schema, where the triggers (children sum to the parent) and the unique indexes
/// live: a sent year of two employees with 100 a month. This month waits for the branch manager, the next one changes with
/// its quarter and year.
/// </summary>
public sealed class HandoverTransferPostgresTests : IAsyncLifetime
{
    /// <summary>20 Jan 2026, 15:00 in Vietnam: January is the handover month and February the next one.</summary>
    private static readonly DateTimeOffset Now = new(2026, 1, 20, 8, 0, 0, TimeSpan.Zero);

    private string _database = null!;
    private ServiceProvider _provider = null!;
    private Guid _managerId;
    private Guid _giverId;
    private Guid _recipientId;
    private Guid _workId;
    private Guid _deptId;
    private Guid _deptYearId;
    private Guid _branchManagerAccount;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_handoverq_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var services = new ServiceCollection();
        services.AddDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString);
        // Each test owns a unique data source; do not retain its EF provider in the process-wide cache.
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false).Options);
        _provider = services.BuildServiceProvider();

        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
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
        var branch = Department("HQ-B", DepartmentLevelType.Branch, null);
        var dept = Department("HQ-D", DepartmentLevelType.Department, branch.Id);
        db.Departments.AddRange(branch, dept);
        var job = new JobPosition { Id = Guid.NewGuid(), Code = "HQ-J", Title = "Job", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        db.JobPositions.Add(job);
        var branchJob = await db.JobPositions.FirstOrDefaultAsync(j => j.Code == JobPositionCodes.BranchManager);
        if (branchJob is null)
        {
            branchJob = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionCodes.BranchManager, Title = "BM", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            db.JobPositions.Add(branchJob);
        }

        await db.SaveChangesAsync();

        var branchManager = Employee("HQ-BM", branch.Id, branchJob.Id, null);
        var manager = Employee("HQ-MGR", dept.Id, job.Id, null);
        db.Employees.AddRange(branchManager, manager);
        await db.SaveChangesAsync();
        var giver = Employee("HQ-A", dept.Id, job.Id, manager.Id);
        var recipient = Employee("HQ-B2", dept.Id, job.Id, manager.Id);
        db.Employees.AddRange(giver, recipient);
        db.Accounts.AddRange(Account(manager, "hq-mgr"), Account(branchManager, "hq-bm"));

        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "HQ-G", Name = "G", Status = KpiStatus.Active, UpdatedAt = Now };
        db.KpiGroups.Add(group);
        await db.SaveChangesAsync();
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "HQ-SUM",
            Name = "Sum",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = Now,
        };
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "HQ-WT", Name = "WT", Status = RecordStatus.Active, UpdatedAt = Now };
        db.KpiDefinitions.Add(kpi);
        db.WorkTypes.Add(workType);
        await db.SaveChangesAsync();
        db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = workType.Id,
            KpiDefinitionId = kpi.Id,
            IsRequired = true,
            EffectiveFrom = new DateOnly(2025, 1, 1),
            UpdatedAt = Now,
        });

        var year = Period("2026", PeriodType.Year, null, new(2026, 1, 1), new(2026, 12, 31));
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        var quarters = Enumerable.Range(0, 4)
            .Select(q => Period($"2026-Q{q + 1}", PeriodType.Quarter, year.Id, new(2026, (q * 3) + 1, 1), new DateOnly(2026, (q * 3) + 1, 1).AddMonths(3).AddDays(-1))).ToList();
        db.EvaluationPeriods.AddRange(quarters);
        await db.SaveChangesAsync();
        var months = Enumerable.Range(0, 12)
            .Select(m => Period($"2026-{m + 1:00}", PeriodType.Month, quarters[m / 3].Id, new(2026, m + 1, 1), new DateOnly(2026, m + 1, 1).AddMonths(1).AddDays(-1))).ToList();
        db.EvaluationPeriods.AddRange(months);

        // the sums are checked when the save commits, so the whole year goes in together
        var branchYear = Target(kpi.Id, year.Id, null, branch.Id, null, null, 2400m, year.StartDate);
        var deptYear = Target(kpi.Id, year.Id, branchYear.Id, dept.Id, null, TargetSplitDimension.Org, 2400m, year.StartDate);
        db.TargetAssignments.AddRange(branchYear, deptYear);
        foreach (var employee in new[] { giver, recipient })
        {
            var own = Target(kpi.Id, year.Id, deptYear.Id, null, employee.Id, TargetSplitDimension.Org, 1200m, year.StartDate);
            db.TargetAssignments.Add(own);
            for (var q = 0; q < 4; q++)
            {
                var quarter = Target(kpi.Id, quarters[q].Id, own.Id, null, employee.Id, TargetSplitDimension.Period, 300m, quarters[q].StartDate);
                db.TargetAssignments.Add(quarter);
                db.TargetAssignments.AddRange(months.Skip(q * 3).Take(3)
                    .Select(m => Target(kpi.Id, m.Id, quarter.Id, null, employee.Id, TargetSplitDimension.Period, 100m, m.StartDate)));
            }
        }

        await db.SaveChangesAsync();
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = "HQ-W1",
            Title = "A1",
            WorkTypeId = workType.Id,
            AssigneeEmployeeId = giver.Id,
            CreatedBy = manager.Id,
            TargetValue = 30m,
            Status = WorkStatus.InProgress,
            Priority = WorkPriority.Medium,
            AssignedAt = Now,
            UpdatedAt = Now,
        };
        db.Works.Add(work);
        await db.SaveChangesAsync();

        (_managerId, _giverId, _recipientId, _workId, _deptId, _deptYearId) = (manager.Id, giver.Id, recipient.Id, work.Id, dept.Id, deptYear.Id);
        _branchManagerAccount = (await db.Accounts.SingleAsync(a => a.EmployeeId == branchManager.Id)).Id;
    }

    private static Account Account(Employee employee, string name) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeId = employee.Id,
        Username = name,
        PasswordHash = "h",
        LastSyncAt = Now,
        UpdatedAt = Now,
    };

    private static Department Department(string code, DepartmentLevelType level, Guid? parent) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        LevelType = level,
        ParentDepartmentId = parent,
        Status = RecordStatus.Active,
        LastSyncAt = Now,
        UpdatedAt = Now,
    };

    private static Employee Employee(string code, Guid departmentId, Guid jobId, Guid? managerId) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code.ToLowerInvariant()}@x.local",
        DepartmentId = departmentId,
        JobPositionId = jobId,
        ManagerId = managerId,
        Status = EmployeeStatus.Active,
        LastSyncAt = Now,
        UpdatedAt = Now,
    };

    private static EvaluationPeriod Period(string code, PeriodType type, Guid? parent, DateOnly start, DateOnly end) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        PeriodType = type,
        ParentPeriodId = parent,
        StartDate = start,
        EndDate = end,
        Status = PeriodStatus.Open,
        UpdatedAt = Now,
    };

    private static TargetAssignment Target(
        Guid kpiId, Guid periodId, Guid? parentId, Guid? departmentId, Guid? employeeId, TargetSplitDimension? split, decimal value, DateOnly from) => new()
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpiId,
            EvaluationPeriodId = periodId,
            ParentAssignmentId = parentId,
            DepartmentId = departmentId,
            EmployeeId = employeeId,
            SplitDimension = split,
            Version = 1,
            TargetValue = value,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = Now,
            AssignedAt = Now,
            ApprovedAt = Now,
            UpdatedAt = Now,
            EffectiveFrom = from,
        };

    private static EmployeePeriodService Periods(AppDbContext db) => new(
        new UnitOfWork(db), new ManagerPermission(), new TargetChangeLogService(db, new FixedTime()), new RecordingNotifier(),
        new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new FixedTime());

    private async Task<HandoverDetailDto> HandOverAsync(AppDbContext db) =>
        await new HandoverService(
            db,
            new ManagerPermission(),
            new RecordingNotifier(),
            Periods(db),
            Options.Create(new SystemParametersOptions()),
            NullLogger<HandoverService>.Instance,
            new FixedTime())
            .CreateHandoverAsync(
                _workId,
                _managerId,
                new CreateHandoverRequestDto { ToEmployeeId = _recipientId, Reason = "Giu tien do KPI", Amount = 1_000m });

    private static readonly string[] Shown = ["2026-01", "2026-02", "2026-Q1", "2026"];

    /// <summary>January, February, the first quarter and the year of an employee.</summary>
    private static async Task<string> ActiveAsync(AppDbContext db, Guid employeeId)
    {
        var rows = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.EmployeeId == employeeId && t.Status == TargetAssignmentStatus.Active)
            .Select(t => new { t.EvaluationPeriod.Code, t.TargetValue })
            .ToDictionaryAsync(t => t.Code, t => t.TargetValue);
        return string.Join(" ", Shown.Select(c => $"{rows[c]:0}"));
    }

    [PostgresFact]
    public async Task ThisMonthWaitsForTheBranch_TheNextChangesAtOnce_AndTheSumsHold()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var result = await HandOverAsync(db);

        Assert.Equal("ACCEPTED", result.Status);
        Assert.Equal(("HQ-SUM", "HQ-SUM"), (Assert.Single(result.Targets!.Applied), Assert.Single(result.Targets.Requested)));
        Assert.Equal("100 70 270 1170", await ActiveAsync(db, _giverId));
        Assert.Equal("100 130 330 1230", await ActiveAsync(db, _recipientId));

        db.ChangeTracker.Clear();
        var request = await db.TargetChangeRequests.AsNoTracking().SingleAsync();
        Assert.Equal((_deptId, "PENDING"), (request.DepartmentId, request.Status));
        await Periods(db).DecideRequestAsync(request.Id, true, null, _branchManagerAccount, CancellationToken.None);

        Assert.Equal("70 70 240 1140", await ActiveAsync(db, _giverId));
        Assert.Equal("130 130 360 1260", await ActiveAsync(db, _recipientId));
        var given = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.ParentAssignmentId == _deptYearId && t.Status == TargetAssignmentStatus.Active).SumAsync(t => t.TargetValue);
        Assert.Equal(2400m, given);
    }

    [PostgresFact]
    public async Task HandedOverByTheBranchManager_BothMonthsChangeAtOnce()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _managerId = (await db.Accounts.AsNoTracking().SingleAsync(a => a.Id == _branchManagerAccount)).EmployeeId;
        await db.Employees.Where(e => e.Id == _giverId).ExecuteUpdateAsync(e => e.SetProperty(x => x.ManagerId, _managerId));

        var result = await HandOverAsync(db);

        Assert.Empty(result.Targets!.Requested);
        Assert.Equal("70 70 240 1140", await ActiveAsync(db, _giverId));
        Assert.Equal("130 130 360 1260", await ActiveAsync(db, _recipientId));
        Assert.Equal(_recipientId, (await db.Works.AsNoTracking().SingleAsync(w => w.Id == _workId)).AssigneeEmployeeId);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ManagerPermission : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid accountId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([]);

        public Task<bool> HasPermissionAsync(Guid accountId, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult((resource == "handover" && action == "set_share") || (resource == "target" && action == "manage" && requiredScope == "All"));

        public Task InvalidateUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
