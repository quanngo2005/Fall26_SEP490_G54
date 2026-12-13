using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Dtos.TargetAssignment;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>Skips when no Postgres is available (see <see cref="TestPostgres"/>); under <c>CI=true</c> a missing Postgres fails instead.</summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (TestPostgres.AdminConnectionString is null)
        {
            Skip = TestPostgres.SkipReason;
        }
    }
}

/// <summary>Runs the allocation against the real schema, where the hierarchy, sum and uniqueness rules live (the in-memory provider has none).</summary>
public sealed class TargetAssignmentPostgresTests : IAsyncLifetime
{
    private string _database = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;
    private Guid _adminAccount;
    private Guid _branchId;
    private Guid _deptA;
    private Guid _deptB;
    private Guid _teamId;
    private Guid _memberId;
    private Guid _kpiId;
    private Guid _periodId;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        _database = $"g54_target_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        _connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString;
        var services = new ServiceCollection();
        services.AddDataAccess(_connectionString);
        // Each test owns a unique data source; do not retain its EF provider in the process-wide cache.
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false).Options);
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IPermissionService, AdminPermissions>();
        services.AddScoped<IWorkingDayCalendar, WeekdayWorkingDayCalendar>();
        services.AddScoped<INotifier, RecordingNotifier>();
        services.AddScoped<ITargetAssignmentService, TargetAssignmentService>();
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
        var now = DateTimeOffset.UtcNow;
        var branch = Department("PG-B", DepartmentLevelType.Branch, null, now);
        var deptA = Department("PG-DA", DepartmentLevelType.Department, branch.Id, now);
        var deptB = Department("PG-DB", DepartmentLevelType.Department, branch.Id, now);
        var team = Department("PG-T", DepartmentLevelType.Team, deptA.Id, now);
        db.Departments.AddRange(branch, deptA, deptB, team);

        var job = new JobPosition { Id = Guid.NewGuid(), Code = "PG-JOB", Title = "Job", Status = RecordStatus.Active, LastSyncAt = now, UpdatedAt = now };
        db.JobPositions.Add(job);
        await db.SaveChangesAsync();

        var admin = Employee("PG-ADM", branch.Id, job.Id, now);
        var member = Employee("PG-MEM", deptA.Id, job.Id, now);
        db.Employees.AddRange(admin, member);
        await db.SaveChangesAsync();

        var account = new Account { Id = Guid.NewGuid(), EmployeeId = admin.Id, Username = "pg-adm", PasswordHash = "h", LastSyncAt = now, UpdatedAt = now };
        db.Accounts.Add(account);

        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "PG-G", Name = "G", Status = KpiStatus.Active, UpdatedAt = now };
        db.KpiGroups.Add(group);
        await db.SaveChangesAsync();

        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = "PG-SUM",
            Name = "Sum",
            Unit = "VND",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "PG-2026",
            Name = "2026",
            PeriodType = PeriodType.Year,
            Status = PeriodStatus.Open,
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            UpdatedAt = now,
        };
        db.KpiDefinitions.Add(kpi);
        db.EvaluationPeriods.Add(period);
        await db.SaveChangesAsync();

        (_adminAccount, _branchId, _deptA, _deptB, _teamId, _memberId, _kpiId, _periodId) =
            (account.Id, branch.Id, deptA.Id, deptB.Id, team.Id, member.Id, kpi.Id, period.Id);
    }

    /// <summary>G11: a branch-year with both PERIOD (branch quarters) and ORG (department years) children, published
    /// through <see cref="TargetSetupService.PublishAsync"/>, must pass <c>validate_target_children_sum</c>, which
    /// sums the ACTIVE children of each split dimension separately.</summary>
    [PostgresFact]
    public async Task Publish_BranchQuartersAndDepartmentSplits_ArePassedByTheChildrenSumTrigger()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        // GetYearAsync finds the year by its real code, and quarters sit directly under the year as in the seed.
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026", Name = "2026", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2026, 1, 1), EndDate = new(2026, 12, 31), UpdatedAt = now };
        var quarters = new[]
        {
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026-Q1", Name = "Q1", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2026, 1, 1), EndDate = new(2026, 3, 31), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026-Q2", Name = "Q2", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2026, 4, 1), EndDate = new(2026, 6, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026-Q3", Name = "Q3", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2026, 7, 1), EndDate = new(2026, 9, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2026-Q4", Name = "Q4", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2026, 10, 1), EndDate = new(2026, 12, 31), UpdatedAt = now },
        };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(quarters);

        // The seeded member of deptA has no evaluation profile, so it is eligible through its job's work type (D11).
        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "PG-WT", Name = "Work", Status = RecordStatus.Active, UpdatedAt = now };
        db.WorkTypes.Add(workType);
        db.JobPositionWorkTypes.Add(new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = member.JobPositionId, WorkTypeId = workType.Id, UpdatedAt = now });
        db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = _kpiId, EffectiveFrom = year.StartDate, UpdatedAt = now });

        TargetAssignment Row(Guid departmentId, Guid periodId, decimal value, Guid? parentId, TargetSplitDimension? split) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = periodId,
            ParentAssignmentId = parentId,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        };

        var branchYear = Row(_branchId, year.Id, 4000m, null, null);
        var deptYear = Row(_deptA, year.Id, 4000m, branchYear.Id, TargetSplitDimension.Org);
        db.TargetAssignments.AddRange(branchYear, deptYear);
        foreach (var quarter in quarters)
        {
            db.TargetAssignments.Add(Row(_branchId, quarter.Id, 1000m, branchYear.Id, TargetSplitDimension.Period));
            db.TargetAssignments.Add(Row(_deptA, quarter.Id, 1000m, deptYear.Id, TargetSplitDimension.Period));
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await EnterDraftMonthsAsync(db, branchYear.Id, now);
        var service = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        var result = await service.PublishAsync(branchYear.Id, _adminAccount, CancellationToken.None);

        Assert.Equal((1, 4, 1, 4), (result.BranchYearCount, result.QuarterCount, result.DepartmentYearCount, result.DepartmentQuarterCount));
        var statuses = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.EvaluationPeriodId == year.Id || quarters.Select(q => q.Id).Contains(t.EvaluationPeriodId))
            .Select(t => t.Status)
            .ToListAsync();
        Assert.Equal(10, statuses.Count);
        Assert.All(statuses, s => Assert.Equal(TargetAssignmentStatus.Active, s));
    }

    /// <summary>
    /// Applying a BM version rewrites the ACTIVE branch and department rows in place (month, quarter, year of both):
    /// the deferred children-sum trigger must accept the whole set at commit.
    /// </summary>
    [PostgresFact]
    public async Task ApplyVersion_RewritesMonthQuarterAndYear_ThroughTheChildrenSumTrigger()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2031", Name = "2031", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2031, 1, 1), EndDate = new(2031, 12, 31), UpdatedAt = now };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        var quarters = Enumerable.Range(0, 4).Select(q => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"2031-Q{q + 1}",
            Name = $"Q{q + 1}",
            PeriodType = PeriodType.Quarter,
            ParentPeriodId = year.Id,
            Status = PeriodStatus.Open,
            StartDate = new(2031, (q * 3) + 1, 1),
            EndDate = new DateOnly(2031, (q * 3) + 1, 1).AddMonths(3).AddDays(-1),
            UpdatedAt = now,
        }).ToList();
        db.EvaluationPeriods.AddRange(quarters);
        // department A is staffed for the KPI in 2031 (publishing checks the department headcount)
        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "PG-WT31", Name = "Work", Status = RecordStatus.Active, UpdatedAt = now };
        db.WorkTypes.Add(workType);
        db.JobPositionWorkTypes.Add(new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = member.JobPositionId, WorkTypeId = workType.Id, UpdatedAt = now });
        db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = _kpiId, EffectiveFrom = year.StartDate, UpdatedAt = now });
        TargetAssignment Row(Guid departmentId, Guid periodId, decimal value, Guid? parentId, TargetSplitDimension? split) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = periodId,
            ParentAssignmentId = parentId,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        };
        var branchYear = Row(_branchId, year.Id, 400m, null, null);
        var deptYear = Row(_deptA, year.Id, 400m, branchYear.Id, TargetSplitDimension.Org);
        db.TargetAssignments.AddRange(branchYear, deptYear);
        foreach (var quarter in quarters)
        {
            db.TargetAssignments.Add(Row(_branchId, quarter.Id, 100m, branchYear.Id, TargetSplitDimension.Period));
            db.TargetAssignments.Add(Row(_deptA, quarter.Id, 100m, deptYear.Id, TargetSplitDimension.Period));
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await EnterDraftMonthsAsync(db, branchYear.Id, now);
        var setup = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        await setup.PublishAsync(branchYear.Id, _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();

        var versions = new TargetPlanVersionService(new UnitOfWork(db), db, new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService());
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(_branchId, 2031, "Tăng T1"), _adminAccount, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(_kpiId, _deptA, "MONTH", 1, 44m)]), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        var applied = await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("Đẩy tháng 1"), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();

        Assert.Equal("APPLIED", applied.Status);
        var values = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.KpiDefinitionId == _kpiId && (t.EvaluationPeriodId == year.Id || t.EvaluationPeriodId == quarters[0].Id))
            .Select(t => new { t.DepartmentId, t.EvaluationPeriodId, t.TargetValue })
            .ToListAsync();
        Assert.All(values.Where(v => v.EvaluationPeriodId == year.Id), v => Assert.Equal(410m, v.TargetValue));
        Assert.All(values.Where(v => v.EvaluationPeriodId == quarters[0].Id), v => Assert.Equal(110m, v.TargetValue));
    }

    /// <summary>
    /// D12/D13 end-to-end against the real schema: BM mid-term adjustment moves value from deptA to deptB after
    /// both tiers are published. The DB's deferred <c>trg_validate_target_children_sum</c> trigger requires every
    /// ACTIVE child of an ACTIVE SUM-KPI parent to sum exactly to it — this verifies the adjustment transaction
    /// commits cleanly (demoting deptA's now-mismatched tier-3 rows to DRAFT rather than leaving them ACTIVE), and
    /// that the DM can then rebalance tier 3 back to ACTIVE via AdjustEmployeeAllocationAsync.
    /// </summary>
    [PostgresFact]
    public async Task AdjustAllocation_ReopensTier3AsDraft_AndDmRebalanceRepublishes()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2028", Name = "2028", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2028, 1, 1), EndDate = new(2028, 12, 31), UpdatedAt = now };
        var quarters = new[]
        {
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2028-Q1", Name = "Q1", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2028, 1, 1), EndDate = new(2028, 3, 31), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2028-Q2", Name = "Q2", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2028, 4, 1), EndDate = new(2028, 6, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2028-Q3", Name = "Q3", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2028, 7, 1), EndDate = new(2028, 9, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2028-Q4", Name = "Q4", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2028, 10, 1), EndDate = new(2028, 12, 31), UpdatedAt = now },
        };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(quarters);

        var memberA = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var memberB = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "PG-MEM-B",
            FullName = "PG-MEM-B",
            Email = "pg-mem-b@test.local",
            DepartmentId = _deptB,
            JobPositionId = memberA.JobPositionId,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        db.Employees.Add(memberB);

        var workType = new WorkType { Id = Guid.NewGuid(), Code = "PG-WT2", Name = "Work", Status = RecordStatus.Active, UpdatedAt = now };
        db.WorkTypes.Add(workType);
        db.JobPositionWorkTypes.Add(new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = memberA.JobPositionId, WorkTypeId = workType.Id, UpdatedAt = now });
        db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = _kpiId, EffectiveFrom = year.StartDate, UpdatedAt = now });
        await db.SaveChangesAsync();

        TargetAssignment Row(Guid? departmentId, Guid? employeeId, Guid periodId, decimal value, Guid? parentId, TargetSplitDimension? split) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            EmployeeId = employeeId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = periodId,
            ParentAssignmentId = parentId,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        };

        var branchYear = Row(_branchId, null, year.Id, 1000m, null, null);
        var deptYearA = Row(_deptA, null, year.Id, 600m, branchYear.Id, TargetSplitDimension.Org);
        var deptYearB = Row(_deptB, null, year.Id, 400m, branchYear.Id, TargetSplitDimension.Org);
        db.TargetAssignments.AddRange(branchYear, deptYearA, deptYearB);
        foreach (var quarter in quarters)
        {
            db.TargetAssignments.Add(Row(_branchId, null, quarter.Id, 250m, branchYear.Id, TargetSplitDimension.Period));
            db.TargetAssignments.Add(Row(_deptA, null, quarter.Id, 150m, deptYearA.Id, TargetSplitDimension.Period));
            db.TargetAssignments.Add(Row(_deptB, null, quarter.Id, 100m, deptYearB.Id, TargetSplitDimension.Period));
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await EnterDraftMonthsAsync(db, branchYear.Id, now);
        var service = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        await service.PublishAsync(branchYear.Id, _adminAccount, CancellationToken.None);

        var deptYearAActive = await db.TargetAssignments.AsNoTracking().SingleAsync(
            t => t.DepartmentId == _deptA && t.KpiDefinitionId == _kpiId && t.ParentAssignmentId == branchYear.Id
                && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active);

        var saveResult = await service.SaveEmployeeAllocationAsync(
            deptYearAActive.Id,
            new SaveEmployeeAllocationRequest([new SaveEmployeeAllocationEmployeeRequest(memberA.Id, 600m, 150m, 150m, 150m, 150m)]),
            _adminAccount,
            CancellationToken.None);
        Assert.True(saveResult.Employees.Single().Matched);

        await service.PublishEmployeesAsync(deptYearAActive.Id, _adminAccount, CancellationToken.None);

        // BM moves 100 from deptA to deptB (600/400 -> 500/500). This must not trip the deferred children-sum
        // trigger: deptA's now-mismatched employee-year/quarter rows get demoted to DRAFT instead of staying ACTIVE.
        var adjustRequest = new AdjustKpiAllocationRequest(
            [
                new SaveKpiAllocationDepartmentRequest(_deptA, 500m, 125m, 125m, 125m, 125m),
                new SaveKpiAllocationDepartmentRequest(_deptB, 500m, 125m, 125m, 125m, 125m),
            ],
            "BM giữa kỳ: chuyển 100 từ A sang B");

        var adjustResult = await service.AdjustAllocationAsync(branchYear.Id, _kpiId, adjustRequest, _adminAccount, CancellationToken.None);
        Assert.Equal(500m, adjustResult.Departments.Single(d => d.DepartmentId == _deptA).Year);

        var newDeptYearA = await db.TargetAssignments.AsNoTracking().SingleAsync(
            t => t.DepartmentId == _deptA && t.KpiDefinitionId == _kpiId && t.ParentAssignmentId == branchYear.Id
                && t.SplitDimension == TargetSplitDimension.Org && t.Status == TargetAssignmentStatus.Active);

        // Employee row is reopened as DRAFT (still 600, now mismatched against the new 500 department year) and
        // re-parented onto the new dept-year row — never left ACTIVE with a mismatched sum (the trigger would have
        // rejected the whole adjustment transaction at commit if it had).
        var employeeAllocationA = await service.GetEmployeeAllocationAsync(newDeptYearA.Id, _adminAccount, CancellationToken.None);
        var employeeRow = employeeAllocationA.Employees.Single();
        Assert.Equal(600m, employeeRow.Year);
        // Matched only checks the employee's own quarters vs. their own year (still consistent at 600); the
        // mismatch against the department is reflected in Remaining, not Matched.
        Assert.Equal(-100m, employeeAllocationA.Remaining.Year);

        var memberAYearRow = await db.TargetAssignments.AsNoTracking().SingleAsync(
            t => t.EmployeeId == memberA.Id && t.KpiDefinitionId == _kpiId && t.SplitDimension == TargetSplitDimension.Org);
        Assert.Equal(TargetAssignmentStatus.Draft, memberAYearRow.Status);
        Assert.Equal(newDeptYearA.Id, memberAYearRow.ParentAssignmentId);

        // DM rebalances and republishes via AdjustEmployeeAllocationAsync: no separate publish call needed.
        var dmRequest = new AdjustEmployeeAllocationRequest(
            [new SaveEmployeeAllocationEmployeeRequest(memberA.Id, 500m, 125m, 125m, 125m, 125m)], "DM cân đối lại");
        var dmResult = await service.AdjustEmployeeAllocationAsync(newDeptYearA.Id, dmRequest, _adminAccount, CancellationToken.None);

        Assert.True(dmResult.Employees.Single().Matched);
        var rebalanced = await db.TargetAssignments.AsNoTracking().SingleAsync(
            t => t.EmployeeId == memberA.Id && t.KpiDefinitionId == _kpiId && t.SplitDimension == TargetSplitDimension.Org
                && t.Status == TargetAssignmentStatus.Active);
        Assert.Equal(500m, rebalanced.TargetValue);
    }

    /// <summary>
    /// An average KPI never split by quarter gets its 4 branch-quarter rows while publishing; they are created in the
    /// same transaction, so their approval time must not be earlier than their creation time
    /// (<c>ck_target_assignment_approved_by_time</c>).
    /// </summary>
    [PostgresFact]
    public async Task Publish_AverageKpiWithoutQuarters_CreatesApprovedQuarterRows()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2030", Name = "2030", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2030, 1, 1), EndDate = new(2030, 12, 31), UpdatedAt = now };
        var quarters = new[]
        {
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2030-Q1", Name = "Q1", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2030, 1, 1), EndDate = new(2030, 3, 31), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2030-Q2", Name = "Q2", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2030, 4, 1), EndDate = new(2030, 6, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2030-Q3", Name = "Q3", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2030, 7, 1), EndDate = new(2030, 9, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2030-Q4", Name = "Q4", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2030, 10, 1), EndDate = new(2030, 12, 31), UpdatedAt = now },
        };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(quarters);

        var groupId = (await db.KpiDefinitions.SingleAsync(k => k.Id == _kpiId)).KpiGroupId;
        var avg = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = groupId,
            Code = "PG-AVG",
            Name = "Avg",
            Unit = "điểm",
            AggregationType = KpiAggregationType.Avg,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        db.KpiDefinitions.Add(avg);
        var branchYear = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            DepartmentId = _branchId,
            KpiDefinitionId = avg.Id,
            EvaluationPeriodId = year.Id,
            TargetValue = 4.5m,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        };
        db.TargetAssignments.Add(branchYear);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        var result = await service.PublishAsync(branchYear.Id, _adminAccount, CancellationToken.None);

        Assert.Equal((1, 4), (result.BranchYearCount, result.QuarterCount));
        var rows = await db.TargetAssignments.AsNoTracking().Where(t => t.ParentAssignmentId == branchYear.Id).ToListAsync();
        Assert.All(rows, r => Assert.Equal((TargetAssignmentStatus.Active, 4.5m), (r.Status, r.TargetValue)));
    }

    /// <summary>
    /// Employee plan (DM): a draft may be short or over the department number and still save, the children-sum
    /// trigger accepts the DRAFT rows under an ACTIVE department year, publishing blocks until the numbers match, and
    /// once sent the plan refuses direct edits and deleting the draft. Saved versions live in employee_plan_draft.
    /// </summary>
    [PostgresFact]
    public async Task EmployeePlan_FlexibleDraft_PublishesOnlyWhenMatched()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;

        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2029", Name = "2029", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2029, 1, 1), EndDate = new(2029, 12, 31), UpdatedAt = now };
        var quarters = new[]
        {
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2029-Q1", Name = "Q1", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2029, 1, 1), EndDate = new(2029, 3, 31), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2029-Q2", Name = "Q2", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2029, 4, 1), EndDate = new(2029, 6, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2029-Q3", Name = "Q3", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2029, 7, 1), EndDate = new(2029, 9, 30), UpdatedAt = now },
            new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2029-Q4", Name = "Q4", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2029, 10, 1), EndDate = new(2029, 12, 31), UpdatedAt = now },
        };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(quarters);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(Enumerable.Range(1, 12).Select(m => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"2029-{m:00}",
            Name = $"T{m}",
            PeriodType = PeriodType.Month,
            ParentPeriodId = quarters[(m - 1) / 3].Id,
            Status = PeriodStatus.Open,
            StartDate = new(2029, m, 1),
            EndDate = new DateOnly(2029, m, 1).AddMonths(1).AddDays(-1),
            UpdatedAt = now,
        }));

        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "PG-WT3", Name = "Work", Status = RecordStatus.Active, UpdatedAt = now };
        db.WorkTypes.Add(workType);
        db.JobPositionWorkTypes.Add(new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = member.JobPositionId, WorkTypeId = workType.Id, UpdatedAt = now });
        db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = _kpiId, EffectiveFrom = year.StartDate, UpdatedAt = now });

        TargetAssignment Row(Guid departmentId, Guid periodId, decimal value, Guid? parentId, TargetSplitDimension? split) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = periodId,
            ParentAssignmentId = parentId,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        };

        var branchYear = Row(_branchId, year.Id, 400m, null, null);
        var deptYear = Row(_deptA, year.Id, 400m, branchYear.Id, TargetSplitDimension.Org);
        db.TargetAssignments.AddRange(branchYear, deptYear);
        foreach (var quarter in quarters)
        {
            db.TargetAssignments.Add(Row(_branchId, quarter.Id, 100m, branchYear.Id, TargetSplitDimension.Period));
            db.TargetAssignments.Add(Row(_deptA, quarter.Id, 100m, deptYear.Id, TargetSplitDimension.Period));
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var setup = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        // no actuals last year: the BM enters the months, then publishing writes them ACTIVE (children-sum trigger)
        await setup.SaveYearPlanMonthsAsync(
            new SaveYearPlanMonthsRequest(_branchId, 2029, [.. Enumerable.Range(1, 4).Select(q => new YearPlanMonthInput(_kpiId, _deptA, q, [30m, 30m, 40m]))]),
            _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        await setup.PublishAsync(branchYear.Id, _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        Assert.Equal(24, await db.TargetAssignments.CountAsync(t => t.KpiDefinitionId == _kpiId
            && t.Status == TargetAssignmentStatus.Active && t.EvaluationPeriod.PeriodType == PeriodType.Month));
        var plans = new EmployeePlanService(new UnitOfWork(db), db, new AdminPermissions(), new NoOpTargetChangeLogService());

        // short of the department number: saved as a draft, publishing blocks
        var shortPlan = await plans.SaveCellsAsync(
            new SaveEmployeePlanCellsRequest(_deptA, 2029, [new EmployeePlanCellInput(_kpiId, _memberId, 300m, "SUGGESTED")]),
            _adminAccount, CancellationToken.None);
        var kpi = Assert.Single(shortPlan.Kpis);
        Assert.Equal((300m, "SUGGESTED"), (kpi.Employees.Single().Year.Value, kpi.Employees.Single().Year.Source));
        Assert.Equal("DRAFT", shortPlan.Status);
        var anchor = kpi.DeptYearId;
        await Assert.ThrowsAsync<BusinessRuleException>(() => setup.PublishEmployeesAsync(anchor, _adminAccount, CancellationToken.None));

        // matched year and quarters (one quarter short first: still saves)
        await plans.SaveCellsAsync(
            new SaveEmployeePlanCellsRequest(_deptA, 2029, [new EmployeePlanCellInput(_kpiId, _memberId, 400m, null)]),
            _adminAccount, CancellationToken.None);
        await plans.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(_deptA, 2029, [new EmployeePlanQuarterInput(_kpiId, _memberId, [100m, 100m, 100m, null], null)]),
            _adminAccount, CancellationToken.None);
        var matched = await plans.SaveQuartersAsync(
            new SaveEmployeePlanQuartersRequest(_deptA, 2029, [new EmployeePlanQuarterInput(_kpiId, _memberId, [100m, 100m, 100m, 100m], ["USER", "USER", "USER", "SUGGESTED"])]),
            _adminAccount, CancellationToken.None);
        Assert.True(EmployeePlanService.QuarterDone(matched.Kpis.Single()));

        var version = await plans.CreateDraftAsync(new CreateEmployeePlanDraftRequest(_deptA, 2029, "Bản A", "{\"kpis\":[]}"), _adminAccount, CancellationToken.None);
        Assert.Single(await plans.ListDraftsAsync(_deptA, 2029, _adminAccount, CancellationToken.None));

        db.ChangeTracker.Clear();
        await setup.PublishEmployeesAsync(anchor, _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();

        var sent = await plans.GetAsync(_deptA, 2029, _adminAccount, CancellationToken.None);
        Assert.Equal(("SENT", "ACTIVE"), (sent.Status, sent.Kpis.Single().Status));
        var summary = Assert.Single(await plans.ListAsync(_deptA, _adminAccount, CancellationToken.None));
        Assert.Equal((2029, "SENT", 1, 1, 1), (summary.Year, summary.Status, summary.YearDone, summary.QuarterDone, summary.VersionCount));

        var edit = await Assert.ThrowsAsync<ConflictException>(() => plans.SaveCellsAsync(
            new SaveEmployeePlanCellsRequest(_deptA, 2029, [new EmployeePlanCellInput(_kpiId, _memberId, 350m, null)]),
            _adminAccount, CancellationToken.None));
        Assert.Equal(ErrorCodes.TargetInvalidState, edit.ErrorCode);
        await Assert.ThrowsAsync<ConflictException>(() => plans.DeleteAsync(_deptA, 2029, _adminAccount, CancellationToken.None));

        await plans.DeleteDraftAsync(version.Id, _adminAccount, CancellationToken.None);
        Assert.Empty(await plans.ListDraftsAsync(_deptA, 2029, _adminAccount, CancellationToken.None));
    }

    /// <summary>A department with 0 on a SUM KPI is not assigned it: the BM publishes without it and no 0 rows stay.</summary>
    [PostgresFact]
    public async Task Publish_DepartmentWithZero_IsNotAssignedAndNoRowIsKept()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        const int y = 2033;
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{y}", Name = $"{y}", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(y, 1, 1), EndDate = new(y, 12, 31), UpdatedAt = now };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        var quarters = Enumerable.Range(0, 4).Select(q => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"{y}-Q{q + 1}",
            Name = $"Q{q + 1}",
            PeriodType = PeriodType.Quarter,
            ParentPeriodId = year.Id,
            Status = PeriodStatus.Open,
            StartDate = new(y, q * 3 + 1, 1),
            EndDate = new DateOnly(y, q * 3 + 3, 1).AddMonths(1).AddDays(-1),
            UpdatedAt = now,
        }).ToList();
        db.EvaluationPeriods.AddRange(quarters);
        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "PG-WT5", Name = "Work", Status = RecordStatus.Active, UpdatedAt = now };
        db.WorkTypes.Add(workType);
        db.JobPositionWorkTypes.Add(new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = member.JobPositionId, WorkTypeId = workType.Id, UpdatedAt = now });
        db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = _kpiId, EffectiveFrom = year.StartDate, UpdatedAt = now });

        TargetAssignment Row(Guid departmentId, Guid periodId, decimal value, Guid? parentId, TargetSplitDimension? split) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = periodId,
            ParentAssignmentId = parentId,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        };

        var branchYear = Row(_branchId, year.Id, 400m, null, null);
        var deptA = Row(_deptA, year.Id, 400m, branchYear.Id, TargetSplitDimension.Org);
        var deptB = Row(_deptB, year.Id, 0m, branchYear.Id, TargetSplitDimension.Org);
        db.TargetAssignments.AddRange(branchYear, deptA, deptB);
        foreach (var quarter in quarters)
        {
            db.TargetAssignments.Add(Row(_branchId, quarter.Id, 100m, branchYear.Id, TargetSplitDimension.Period));
            db.TargetAssignments.Add(Row(_deptA, quarter.Id, 100m, deptA.Id, TargetSplitDimension.Period));
            db.TargetAssignments.Add(Row(_deptB, quarter.Id, 0m, deptB.Id, TargetSplitDimension.Period));
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await EnterDraftMonthsAsync(db, branchYear.Id, now);
        var setup = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        await setup.PublishAsync(branchYear.Id, _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();

        Assert.False(await db.TargetAssignments.AnyAsync(t => t.DepartmentId == _deptB && t.KpiDefinitionId == _kpiId && (t.Id == deptB.Id || t.ParentAssignmentId == deptB.Id)));
        Assert.Equal(TargetAssignmentStatus.Active, (await db.TargetAssignments.SingleAsync(t => t.Id == deptA.Id)).Status);
    }

    /// <summary>
    /// Mid-year reallocation of a sent year with a team between the department and one employee: moving a month from
    /// the team member to an employee of the department changes their quarter and year and the team's year and quarter,
    /// keeps the department numbers, and passes <c>trg_validate_target_children_sum</c> at commit.
    /// </summary>
    [PostgresFact]
    public async Task EmployeePeriod_MovesAMonthBetweenEmployees_ThroughATeam()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        const int y = 2032;
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{y}", Name = $"{y}", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(y, 1, 1), EndDate = new(y, 12, 31), UpdatedAt = now };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        var quarters = Enumerable.Range(0, 4).Select(i => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"{y}-Q{i + 1}",
            Name = $"Q{i + 1}",
            PeriodType = PeriodType.Quarter,
            ParentPeriodId = year.Id,
            Status = PeriodStatus.Open,
            StartDate = new(y, i * 3 + 1, 1),
            EndDate = new DateOnly(y, i * 3 + 3, 1).AddMonths(1).AddDays(-1),
            UpdatedAt = now,
        }).ToList();
        db.EvaluationPeriods.AddRange(quarters);
        await db.SaveChangesAsync();
        var months = Enumerable.Range(0, 12).Select(j => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"{y}-{j + 1:00}",
            Name = $"T{j + 1}",
            PeriodType = PeriodType.Month,
            ParentPeriodId = quarters[j / 3].Id,
            Status = PeriodStatus.Open,
            StartDate = new(y, j + 1, 1),
            EndDate = new DateOnly(y, j + 1, 1).AddMonths(1).AddDays(-1),
            UpdatedAt = now,
        }).ToList();
        db.EvaluationPeriods.AddRange(months);

        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var teamMember = Employee("PG-TEAM", _teamId, member.JobPositionId, now);
        db.Employees.Add(teamMember);
        await db.SaveChangesAsync();

        TargetAssignment Row(Guid? departmentId, Guid? employeeId, EvaluationPeriod period, decimal value, Guid? parentId, TargetSplitDimension? split) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            EmployeeId = employeeId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = period.Id,
            ParentAssignmentId = parentId,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            AssignedAt = now,
            ApprovedAt = now,
            EffectiveFrom = period.StartDate,
        };
        var rows = new List<TargetAssignment>();
        var branchYear = Row(_branchId, null, year, 2400m, null, null);
        var deptYear = Row(_deptA, null, year, 2400m, branchYear.Id, TargetSplitDimension.Org);
        var teamYear = Row(_teamId, null, year, 1200m, deptYear.Id, TargetSplitDimension.Org);
        rows.AddRange([branchYear, deptYear, teamYear]);
        foreach (var q in quarters)
        {
            rows.Add(Row(_branchId, null, q, 600m, branchYear.Id, TargetSplitDimension.Period));
            rows.Add(Row(_deptA, null, q, 600m, deptYear.Id, TargetSplitDimension.Period));
            rows.Add(Row(_teamId, null, q, 300m, teamYear.Id, TargetSplitDimension.Period));
        }

        foreach (var (employee, parent) in new[] { (member.Id, deptYear.Id), (teamMember.Id, teamYear.Id) })
        {
            var empYear = Row(null, employee, year, 1200m, parent, TargetSplitDimension.Org);
            rows.Add(empYear);
            foreach (var (q, i) in quarters.Select((q, i) => (q, i)))
            {
                var empQuarter = Row(null, employee, q, 300m, empYear.Id, TargetSplitDimension.Period);
                rows.Add(empQuarter);
                rows.AddRange(months.Skip(i * 3).Take(3).Select(mo => Row(null, employee, mo, 100m, empQuarter.Id, TargetSplitDimension.Period)));
            }
        }

        db.TargetAssignments.AddRange(rows);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new EmployeePeriodService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier());
        var before = await service.GetAsync(_deptA, y, "M2", _adminAccount, CancellationToken.None);
        Assert.True(before.Editable);
        Assert.Equal(200m, before.Kpis.Single().Target);

        var unbalanced = await Assert.ThrowsAsync<BusinessRuleException>(() => service.SaveAsync(
            new SaveEmployeePeriodRequest(_deptA, y, "M2", "x", [new EmployeePeriodCellInput(_kpiId, teamMember.Id, 90m)]), _adminAccount, CancellationToken.None));
        Assert.Equal(ErrorCodes.TargetEmployeeAllocationSumMismatch, unbalanced.ErrorCode);

        var after = await service.SaveAsync(
            new SaveEmployeePeriodRequest(_deptA, y, "M2", "Chuyển khách", [new EmployeePeriodCellInput(_kpiId, teamMember.Id, 70m), new EmployeePeriodCellInput(_kpiId, member.Id, 130m)]),
            _adminAccount, CancellationToken.None);
        Assert.Equal(200m, after.Kpis.Single().Target);

        db.ChangeTracker.Clear();
        decimal Value(Guid? department, Guid? employee, EvaluationPeriod period) => db.TargetAssignments.AsNoTracking()
            .Single(t => t.DepartmentId == department && t.EmployeeId == employee && t.EvaluationPeriodId == period.Id && t.Status == TargetAssignmentStatus.Active).TargetValue;
        Assert.Equal(1170m, Value(null, teamMember.Id, year));
        Assert.Equal(270m, Value(null, teamMember.Id, quarters[0]));
        Assert.Equal(1230m, Value(null, member.Id, year));
        Assert.Equal(1170m, Value(_teamId, null, year));
        Assert.Equal(270m, Value(_teamId, null, quarters[0]));
        Assert.Equal(2400m, Value(_deptA, null, year));
        Assert.Equal(600m, Value(_deptA, null, quarters[0]));

        // a year change is spread over the open quarters and months of the person
        var yearly = await service.SaveAsync(
            new SaveEmployeePeriodRequest(_deptA, y, "YEAR", "Cân lại năm", [new EmployeePeriodCellInput(_kpiId, teamMember.Id, 1200m), new EmployeePeriodCellInput(_kpiId, member.Id, 1200m)]),
            _adminAccount, CancellationToken.None);
        Assert.Equal(2400m, yearly.Kpis.Single().Target);
        db.ChangeTracker.Clear();
        Assert.Equal(1200m, Value(_teamId, null, year));
    }

    /// <summary>
    /// The BM's DRAFT months for a plan with no last-year actuals: the 12 MONTH periods of the year (when missing) and
    /// 3 months under every DRAFT quarter of the departments (of the branch when the KPI has no department).
    /// </summary>
    private static async Task EnterDraftMonthsAsync(AppDbContext db, Guid branchYearId, DateTimeOffset now)
    {
        var branchYear = await db.TargetAssignments.Include(t => t.EvaluationPeriod).SingleAsync(t => t.Id == branchYearId);
        var yearNo = branchYear.EvaluationPeriod.StartDate.Year;
        var quarterPeriods = await db.EvaluationPeriods
            .Where(p => p.PeriodType == PeriodType.Quarter && p.StartDate.Year == yearNo)
            .OrderBy(p => p.StartDate)
            .ToListAsync();
        var months = await db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == yearNo).ToListAsync();
        foreach (var m in Enumerable.Range(1, 12).Where(m => months.All(p => p.StartDate.Month != m)))
        {
            var start = new DateOnly(yearNo, m, 1);
            var period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"{yearNo}-{m:00}",
                Name = $"T{m}",
                PeriodType = PeriodType.Month,
                ParentPeriodId = quarterPeriods[(m - 1) / 3].Id,
                Status = PeriodStatus.Open,
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                UpdatedAt = now,
            };
            db.EvaluationPeriods.Add(period);
            months.Add(period);
        }

        await db.SaveChangesAsync();
        var deptYearIds = await db.TargetAssignments
            .Where(t => t.ParentAssignmentId == branchYearId && t.SplitDimension == TargetSplitDimension.Org)
            .Select(t => t.Id)
            .ToListAsync();
        var parentIds = deptYearIds.Count > 0 ? deptYearIds : [branchYearId];
        var quarters = await db.TargetAssignments
            .Include(t => t.EvaluationPeriod)
            .Where(t => t.ParentAssignmentId != null && parentIds.Contains(t.ParentAssignmentId.Value)
                && t.SplitDimension == TargetSplitDimension.Period && t.Status == TargetAssignmentStatus.Draft)
            .ToListAsync();
        foreach (var quarter in quarters)
        {
            var third = Math.Floor(quarter.TargetValue / 3);
            decimal[] values = [quarter.TargetValue - (2 * third), third, third];
            var quarterMonths = months.Where(m => m.ParentPeriodId == quarter.EvaluationPeriodId).OrderBy(m => m.StartDate).ToList();
            for (var i = 0; i < 3; i++)
            {
                db.TargetAssignments.Add(new TargetAssignment
                {
                    Id = Guid.NewGuid(),
                    ParentAssignmentId = quarter.Id,
                    DepartmentId = quarter.DepartmentId,
                    KpiDefinitionId = quarter.KpiDefinitionId,
                    EvaluationPeriodId = quarterMonths[i].Id,
                    SplitDimension = TargetSplitDimension.Period,
                    TargetValue = values[i],
                    Version = 1,
                    Status = TargetAssignmentStatus.Draft,
                    CreatedAt = now,
                    AssignedAt = now,
                    EffectiveFrom = quarterMonths[i].StartDate,
                });
            }
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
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

    private CreateTargetAssignmentDto Root(decimal value = 1000) => new()
    {
        KpiDefinitionId = _kpiId,
        EvaluationPeriodId = _periodId,
        DepartmentId = _branchId,
        TargetValue = value,
    };

    private static AllocateTargetDto Split(params (Guid? Department, Guid? Employee, decimal Value)[] rows) => new()
    {
        Allocations = [.. rows.Select(r => new TargetAllocationItemDto { DepartmentId = r.Department, EmployeeId = r.Employee, TargetValue = r.Value })],
    };

    private async Task<T> RunAsync<T>(Func<ITargetAssignmentService, Task<T>> action)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ITargetAssignmentService>());
    }

    [PostgresFact]
    public async Task FullChain_BranchToDepartmentToTeamAndEmployee_IsStoredAsActiveOrgSplits()
    {
        var root = await RunAsync(s => s.CreateRootAsync(_adminAccount, Root(1000)));
        var level2 = await RunAsync(s => s.AllocateAsync(_adminAccount, root.Id, Split((_deptA, null, 600m), (_deptB, null, 400m))));
        var level3 = await RunAsync(s => s.AllocateAsync(_adminAccount, level2[0].Id, Split((_teamId, null, 200m), (null, _memberId, 400m))));

        Assert.All(level3, child => Assert.Equal("ORG", child.SplitDimension));
        Assert.Equal(level2[0].Id, level3[0].ParentAssignmentId);
        Assert.Equal(_memberId, level3[1].EmployeeId);
        Assert.Equal("ACTIVE", (await RunAsync(s => s.GetAsync(_adminAccount, root.Id))).Status);
    }

    [PostgresFact]
    public async Task ASumMismatch_IsRejectedWith400AndLeavesNothingBehind()
    {
        var root = await RunAsync(s => s.CreateRootAsync(_adminAccount, Root(1000)));

        await Assert.ThrowsAsync<ValidationException>(
            () => RunAsync(s => s.AllocateAsync(_adminAccount, root.Id, Split((_deptA, null, 600m), (_deptB, null, 300m)))));

        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.TargetAssignments.CountAsync());
    }

    [PostgresFact]
    public async Task AChildOutsideTheParentsOrganisation_IsRejectedWithA4xxError()
    {
        var root = await RunAsync(s => s.CreateRootAsync(_adminAccount, Root(1000)));
        var level2 = await RunAsync(s => s.AllocateAsync(_adminAccount, root.Id, Split((_deptA, null, 1000m))));

        await Assert.ThrowsAsync<ValidationException>(
            () => RunAsync(s => s.AllocateAsync(_adminAccount, level2[0].Id, Split((_deptB, null, 1000m)))));
    }
    [PostgresFact]
    public async Task ADuplicateRoot_IsRejectedWithA4xxError()
    {
        await RunAsync(s => s.CreateRootAsync(_adminAccount, Root()));

        await Assert.ThrowsAsync<ConflictException>(() => RunAsync(s => s.CreateRootAsync(_adminAccount, Root(5))));
    }

    private sealed class AdminPermissions : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserPermissionDto>>([]);

        public Task<bool> HasPermissionAsync(Guid id, string resource, string action, string requiredScope, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task InvalidateUserPermissionsAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
