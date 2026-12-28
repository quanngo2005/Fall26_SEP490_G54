using ClosedXML.Excel;
using G54.Api.Middleware;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Dtos.TargetAssignment;
using G54.BLL.Services;
using G54.BLL.Services.Import.BranchYearTarget;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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
    /// The parent FK is RESTRICT and nothing in the in-memory provider checks it: an import that clears proposed department
    /// numbers and takes a KPI out with its quarters and months must delete in an order the database accepts, and a commit
    /// that fails must leave the plan as it was.
    /// </summary>
    [PostgresFact]
    public async Task Import_ClearsProposedDepartmentsAndRemovesKpis_InOneTransaction()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2033", Name = "2033", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2033, 1, 1), EndDate = new(2033, 12, 31), UpdatedAt = now };
        var quarter = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2033-Q1", Name = "Q1", PeriodType = PeriodType.Quarter, ParentPeriodId = year.Id, Status = PeriodStatus.Open, StartDate = new(2033, 1, 1), EndDate = new(2033, 3, 31), UpdatedAt = now };
        var month = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2033-01", Name = "T1", PeriodType = PeriodType.Month, ParentPeriodId = quarter.Id, Status = PeriodStatus.Open, StartDate = new(2033, 1, 1), EndDate = new(2033, 1, 31), UpdatedAt = now };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.Add(quarter);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.Add(month);
        var groupId = (await db.KpiDefinitions.SingleAsync(k => k.Id == _kpiId)).KpiGroupId;
        var dropped = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = groupId, Code = "PG-DROP", Name = "Drop", Unit = "VND", AggregationType = KpiAggregationType.Sum, Direction = KpiDirection.HigherBetter, Status = KpiStatus.Active, UpdatedAt = now };
        db.KpiDefinitions.Add(dropped);
        await db.SaveChangesAsync();

        TargetAssignment Row(Guid kpiId, Guid departmentId, EvaluationPeriod period, decimal value, Guid? parentId, TargetSplitDimension? split) => new()
        {
            Id = Guid.NewGuid(),
            DepartmentId = departmentId,
            KpiDefinitionId = kpiId,
            EvaluationPeriodId = period.Id,
            ParentAssignmentId = parentId,
            SplitDimension = split,
            TargetValue = value,
            ValueSource = TargetValueSources.Suggested,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
            EffectiveFrom = period.StartDate,
        };
        foreach (var kpiId in new[] { _kpiId, dropped.Id })
        {
            var branchYear = Row(kpiId, _branchId, year, 400m, null, null);
            var branchQuarter = Row(kpiId, _branchId, quarter, 100m, branchYear.Id, TargetSplitDimension.Period);
            var deptYear = Row(kpiId, _deptA, year, 400m, branchYear.Id, TargetSplitDimension.Org);
            var deptQuarter = Row(kpiId, _deptA, quarter, 100m, deptYear.Id, TargetSplitDimension.Period);
            db.TargetAssignments.AddRange(
                branchYear, branchQuarter, deptYear, deptQuarter,
                Row(kpiId, _branchId, month, 30m, branchQuarter.Id, TargetSplitDimension.Period),
                Row(kpiId, _deptA, month, 30m, deptQuarter.Id, TargetSplitDimension.Period));
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        async Task ImportAsync(decimal value)
        {
            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("KPI");
            string[] cells = ["Mã KPI", "Đơn vị", "Năm 2033"];
            for (var i = 0; i < cells.Length; i++)
            {
                sheet.Cell(1, i + 1).Value = cells[i];
            }

            (sheet.Cell(2, 1).Value, sheet.Cell(2, 2).Value, sheet.Cell(2, 3).Value) = ("PG-SUM", "VND", value);
            using var file = new MemoryStream();
            workbook.SaveAs(file);
            file.Position = 0;
            var uow = new UnitOfWork(db);
            var import = new TargetImportService(
                uow, db, new BranchYearTargetImportDefinition(uow, new AdminPermissions()), new BranchYearTargetCommitter(uow),
                new TargetSetupService(uow, new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService()),
                Microsoft.Extensions.Options.Options.Create(new SystemParametersOptions()), TimeProvider.System);
            try
            {
                await import.CommitAsync(_branchId, 2033, "giao.xlsx", file, true, _adminAccount, CancellationToken.None);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        Task<List<TargetAssignment>> StoredAsync() =>
            db.TargetAssignments.AsNoTracking().Where(t => t.EffectiveFrom.Year == 2033).ToListAsync();

        // numeric(18,4) refuses the number: nothing of the commit is kept, the KPI to remove included
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => ImportAsync(1_000_000_000_000_000m));
        Assert.Equal(12, (await StoredAsync()).Count);

        await ImportAsync(500m);

        var stored = await StoredAsync();
        Assert.All(stored, r => Assert.Equal(_kpiId, r.KpiDefinitionId));
        var branch = stored.Single(r => r.ParentAssignmentId == null);
        Assert.Equal((500m, TargetValueSources.Imported), (branch.TargetValue, branch.ValueSource));
        var department = stored.Single(r => r.SplitDimension == TargetSplitDimension.Org);
        Assert.Equal((0m, TargetValueSources.Empty), (department.TargetValue, department.ValueSource));
        Assert.Equal(4, stored.Count); // the branch quarter and its month stay, the department's are gone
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

        var versions = new TargetPlanVersionService(new UnitOfWork(db), db, new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new MemoryStorageService());
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(_branchId, 2031, "Tăng T1"), _adminAccount, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(_kpiId, _deptA, "MONTH", 1, 44m)]), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        await versions.ApplyAsync(
            draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Đẩy tháng 1", "12/QĐ", new DateOnly(2026, 11, 18)), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        var applied = await versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(_deptA, draft.Id, []), _adminAccount, CancellationToken.None);
        Assert.Equal(("CORRECTION", "12/QĐ", new DateOnly(2026, 11, 18)), (applied.ReasonType, applied.Document!.Number, applied.Document.Date!.Value));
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
    /// DM-B: a version waiting for the manager is written with the re-split employee quarters and years when the
    /// department confirms; the deferred children-sum trigger accepts branch, department and employee rows together.
    /// </summary>
    [PostgresFact]
    public async Task Revision_ManagerConfirms_WritesDepartmentAndEmployees_ThroughTheChildrenSumTrigger()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2032", Name = "2032", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2032, 1, 1), EndDate = new(2032, 12, 31), UpdatedAt = now };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        var quarters = Enumerable.Range(0, 4).Select(q => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"2032-Q{q + 1}",
            Name = $"Q{q + 1}",
            PeriodType = PeriodType.Quarter,
            ParentPeriodId = year.Id,
            Status = PeriodStatus.Open,
            StartDate = new(2032, (q * 3) + 1, 1),
            EndDate = new DateOnly(2032, (q * 3) + 1, 1).AddMonths(3).AddDays(-1),
            UpdatedAt = now,
        }).ToList();
        db.EvaluationPeriods.AddRange(quarters);
        // department A is staffed for the KPI in 2032 (publishing checks the department headcount)
        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "PG-WT32", Name = "Work", Status = RecordStatus.Active, UpdatedAt = now };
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

        // the member already holds the department's targets (year 400, 100 a quarter)
        var employeeYear = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = deptYear.Id,
            EmployeeId = _memberId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = year.Id,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = 400m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            AssignedAt = now,
            ApprovedAt = now,
        };
        db.TargetAssignments.Add(employeeYear);
        db.TargetAssignments.AddRange(quarters.Select(q => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = employeeYear.Id,
            EmployeeId = _memberId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = q.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = 100m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            AssignedAt = now,
            ApprovedAt = now,
        }));
        await db.SaveChangesAsync();
        // the member's Q1 is split into months (30 / 30 / 40), as the mid-year reallocation leaves it
        var employeeQ1 = await db.TargetAssignments.SingleAsync(t => t.EmployeeId == _memberId && t.EvaluationPeriodId == quarters[0].Id);
        var months = await db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == 2032 && p.StartDate.Month <= 3)
            .OrderBy(p => p.StartDate).ToListAsync();
        db.TargetAssignments.AddRange(months.Select((m, i) => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = employeeQ1.Id,
            EmployeeId = _memberId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = m.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = i == 2 ? 40m : 30m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            AssignedAt = now,
            ApprovedAt = now,
        }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var versions = new TargetPlanVersionService(new UnitOfWork(db), db, new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new MemoryStorageService());
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(_branchId, 2032, "Tăng T1"), _adminAccount, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(_kpiId, _deptA, "MONTH", 1, 44m)]), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        var pending = await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Đẩy tháng 1"), _adminAccount, CancellationToken.None);
        Assert.Equal("PENDING_DM", pending.Status);
        db.ChangeTracker.Clear();

        var revision = (await versions.GetRevisionAsync(_deptA, 2032, _adminAccount, CancellationToken.None))!;
        Assert.Equal(110m, revision.Kpis.Single().Employees.Single().Suggested.Single());
        db.ChangeTracker.Clear();
        var applied = await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(_deptA, draft.Id, [new EmployeeRevisionRowInput(_kpiId, _memberId, [110m])]), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();

        Assert.Equal("APPLIED", applied.Status);
        var values = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.KpiDefinitionId == _kpiId && (t.EvaluationPeriodId == year.Id || t.EvaluationPeriodId == quarters[0].Id))
            .Select(t => new { t.EmployeeId, t.EvaluationPeriodId, t.TargetValue })
            .ToListAsync();
        Assert.All(values.Where(v => v.EvaluationPeriodId == year.Id), v => Assert.Equal(410m, v.TargetValue));
        Assert.All(values.Where(v => v.EvaluationPeriodId == quarters[0].Id), v => Assert.Equal(110m, v.TargetValue));
        Assert.Contains(values, v => v.EmployeeId == _memberId && v.EvaluationPeriodId == year.Id);
        var employeeMonths = await db.TargetAssignments.AsNoTracking()
            .Where(t => t.ParentAssignmentId == employeeQ1.Id).OrderBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync();
        Assert.Equal([33m, 33m, 44m], employeeMonths);
    }

    /// <summary>
    /// A version gives a branch a KPI it did not have, from quarter 2 on: its rows (year, quarters and months of the branch,
    /// the department and its employee) are all new and must pass the hierarchy, approval and children-sum rules together.
    /// </summary>
    [PostgresFact]
    public async Task ApplyVersion_ThatAddsAKpi_WritesItsWholeTree_ThroughTheChildrenSumTrigger()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = "2033", Name = "2033", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(2033, 1, 1), EndDate = new(2033, 12, 31), UpdatedAt = now };
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(Enumerable.Range(0, 4).Select(q => new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = $"2033-Q{q + 1}",
            Name = $"Q{q + 1}",
            PeriodType = PeriodType.Quarter,
            ParentPeriodId = year.Id,
            Status = PeriodStatus.Open,
            StartDate = new(2033, (q * 3) + 1, 1),
            EndDate = new DateOnly(2033, (q * 3) + 1, 1).AddMonths(3).AddDays(-1),
            UpdatedAt = now,
        }));
        var added = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = await db.KpiGroups.Select(g => g.Id).FirstAsync(),
            Code = "PG-NEW",
            Name = "New",
            Unit = "HĐ",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var workType = new WorkType { Id = Guid.NewGuid(), Code = "PG-WT33", Name = "Work", Status = RecordStatus.Active, UpdatedAt = now };
        db.AddRange(added, workType, new JobPositionWorkType { Id = Guid.NewGuid(), JobPositionId = member.JobPositionId, WorkTypeId = workType.Id, UpdatedAt = now });
        foreach (var kpiId in new[] { _kpiId, added.Id })
        {
            db.WorkTypeKpis.Add(new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = workType.Id, KpiDefinitionId = kpiId, EffectiveFrom = year.StartDate, UpdatedAt = now });
        }

        TargetAssignment Year(Guid departmentId, Guid? parentId) => new()
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parentId,
            DepartmentId = departmentId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = year.Id,
            SplitDimension = parentId is null ? null : TargetSplitDimension.Org,
            TargetValue = 400m,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        };
        var branchYear = Year(_branchId, null);
        var departmentYear = Year(_deptA, branchYear.Id);
        db.TargetAssignments.AddRange(branchYear, departmentYear);
        var quarters = await SaveQuartersAsync(db, [branchYear, departmentYear], now);
        await EnterDraftMonthsAsync(db, branchYear.Id, now);
        var setup = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        await setup.PublishAsync(branchYear.Id, _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();

        var versions = new TargetPlanVersionService(new UnitOfWork(db), db, new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new MemoryStorageService());
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(_branchId, 2033, "Thêm KPI"), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        await versions.SaveKpisAsync(draft.Id, new SaveTargetPlanVersionKpisRequest([new(added.Id, _deptA)], null), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [.. Enumerable.Range(2, 3).Select(q => new TargetPlanVersionCellInput(added.Id, _deptA, "QUARTER", q, 10m * q))]), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        var status = (await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Bổ sung KPI"), _adminAccount, CancellationToken.None)).Status;
        db.ChangeTracker.Clear();
        if (status == "PENDING_DM")
        {
            var revision = (await versions.GetRevisionAsync(_deptA, 2033, _adminAccount, CancellationToken.None))!;
            db.ChangeTracker.Clear();
            status = (await versions.ConfirmRevisionAsync(
                new ConfirmEmployeeRevisionRequest(_deptA, draft.Id, [.. revision.Kpis.SelectMany(k => k.Employees.Select(e => new EmployeeRevisionRowInput(k.KpiId, e.EmployeeId, [.. e.Suggested])))]),
                _adminAccount, CancellationToken.None)).Status;
            db.ChangeTracker.Clear();
        }

        Assert.Equal("APPLIED", status);
        var rows = await db.TargetAssignments.AsNoTracking().Include(t => t.EvaluationPeriod)
            .Where(t => t.KpiDefinitionId == added.Id).ToListAsync();
        Assert.All(rows, r => Assert.Equal(TargetAssignmentStatus.Active, r.Status));
        foreach (var departmentId in new[] { _branchId, _deptA })
        {
            var own = rows.Where(r => r.DepartmentId == departmentId).ToList();
            Assert.Equal(90m, own.Single(r => r.EvaluationPeriodId == year.Id).TargetValue);
            Assert.Equal([20m, 30m, 40m], own.Where(r => quarters.Contains(r.EvaluationPeriodId)).OrderBy(r => r.EvaluationPeriod.StartDate).Select(r => r.TargetValue));
            Assert.Equal(90m, own.Where(r => r.EvaluationPeriod.PeriodType == PeriodType.Month).Sum(r => r.TargetValue));
        }
    }

    /// <summary><c>replied_by</c> is an employee in the database, while the manager is signed in with an account.</summary>
    [PostgresFact]
    public async Task Feedback_IsRepliedByTheEmployeeBehindTheAccount()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var branch = Row(_branchId, null, 100m);
        var target = Row(null, _memberId, 100m, branch.Id);
        db.TargetAssignments.AddRange(branch, target);
        var feedback = new TargetAssignmentFeedback { Id = Guid.NewGuid(), TargetAssignmentId = target.Id, EmployeeId = _memberId, Type = TargetAssignmentFeedbackType.Comment, Comment = "Xin giảm" };
        db.Add(feedback);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var mine = new MyTargetsService(
            new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), TimeProvider.System,
            new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new RecordingNotifier());
        var answered = await mine.ReplyFeedbackAsync(_adminAccount, feedback.Id, new ReplyTargetFeedbackRequest("Đồng ý"), CancellationToken.None);

        Assert.Equal("Đồng ý", answered.Reply);
        Assert.Equal((await db.Employees.SingleAsync(e => e.Account!.Id == _adminAccount)).FullName, answered.RepliedByName);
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

        var bmPosition = await db.JobPositions.SingleAsync(p => p.Code == JobPositionCodes.BranchManager);
        var branchManager = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "PG-BM",
            FullName = "Branch Manager",
            Email = "pg-bm@test.com",
            DepartmentId = _branchId,
            JobPositionId = bmPosition.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        db.Employees.Add(branchManager);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var notifier = new RecordingNotifier();
        var setup = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), notifier, new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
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

        // over the department: kept as a draft, blocked at publish
        await plans.SaveCellsAsync(
            new SaveEmployeePlanCellsRequest(_deptA, 2029, [new EmployeePlanCellInput(_kpiId, _memberId, 450m, null)]),
            _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        var over = await Assert.ThrowsAsync<BusinessRuleException>(() => setup.PublishEmployeesAsync(anchor, _adminAccount, CancellationToken.None));
        Assert.Contains(over.Errors!, e => e.Contains("chỉ tiêu phụ"));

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
        // a secondary (stretch) target on top: published with the primary one, outside the department sum
        await plans.SaveSecondaryAsync(
            new SaveEmployeePlanSecondaryRequest(_deptA, 2029, [new EmployeePlanSecondaryInput(_kpiId, _memberId, 40m, null)]),
            _adminAccount, CancellationToken.None);

        var version = await plans.CreateDraftAsync(new CreateEmployeePlanDraftRequest(_deptA, 2029, "Bản A", "{\"kpis\":[]}"), _adminAccount, CancellationToken.None);
        Assert.Single(await plans.ListDraftsAsync(_deptA, 2029, _adminAccount, CancellationToken.None));

        db.ChangeTracker.Clear();
        await setup.PublishEmployeesAsync(anchor, _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        var told = Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == branchManager.Id);
        Assert.Equal(_branchId, told.RelatedId);
        Assert.EndsWith("đã giao chỉ tiêu cho nhân viên", told.Title, StringComparison.Ordinal);

        var sent = await plans.GetAsync(_deptA, 2029, _adminAccount, CancellationToken.None);
        Assert.Equal(("SENT", "ACTIVE"), (sent.Status, sent.Kpis.Single().Status));
        Assert.Equal(40m, sent.Kpis.Single().Employees.Single().Secondary!.Year);
        Assert.Equal(5, await db.TargetAssignments.IgnoreQueryFilters().CountAsync(t => t.TargetKind == TargetKinds.Secondary
            && t.KpiDefinitionId == _kpiId && t.Status == TargetAssignmentStatus.Active));
        var summary = Assert.Single(await plans.ListAsync(_deptA, _adminAccount, CancellationToken.None));
        Assert.Equal((2029, "SENT", 1, 1, 1), (summary.Year, summary.Status, summary.YearDone, summary.QuarterDone, summary.VersionCount));

        var edit = await Assert.ThrowsAsync<ConflictException>(() => plans.SaveCellsAsync(
            new SaveEmployeePlanCellsRequest(_deptA, 2029, [new EmployeePlanCellInput(_kpiId, _memberId, 350m, null)]),
            _adminAccount, CancellationToken.None));
        Assert.Equal(ErrorCodes.TargetInvalidState, edit.ErrorCode);
        await Assert.ThrowsAsync<ConflictException>(() => plans.DeleteAsync(_deptA, 2029, _adminAccount, CancellationToken.None));

        // sent again: the months of a quarter follow it, under the database's children-sum rule
        db.ChangeTracker.Clear();
        var third = await db.TargetAssignments.SingleAsync(t => t.EmployeeId == _memberId && t.KpiDefinitionId == _kpiId
            && t.EvaluationPeriodId == quarters[2].Id && t.Status == TargetAssignmentStatus.Active);
        var months = await db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate >= quarters[2].StartDate && p.EndDate <= quarters[2].EndDate)
            .OrderBy(p => p.StartDate).ToListAsync();
        db.TargetAssignments.AddRange(months.Select((month, i) => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = third.Id,
            EmployeeId = _memberId,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = month.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = i == 2 ? 40m : 30m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            CreatedAt = now,
            AssignedAt = now,
            ApprovedAt = now,
            EffectiveFrom = month.StartDate,
        }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await setup.AdjustEmployeeAllocationAsync(
            anchor, new AdjustEmployeeAllocationRequest([new SaveEmployeeAllocationEmployeeRequest(_memberId, 400m, 100m, 100m, 50m, 150m)], "Dời sang quý 4"),
            _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        Assert.Equal([15m, 15m, 20m], await db.TargetAssignments
            .Where(t => t.EmployeeId == _memberId && t.KpiDefinitionId == _kpiId && t.Status == TargetAssignmentStatus.Active && t.EvaluationPeriod.PeriodType == PeriodType.Month)
            .OrderBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync());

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

        var notifier = new RecordingNotifier();
        var service = new EmployeePeriodService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), notifier, new WeekdayWorkingDayCalendar(), Microsoft.Extensions.Options.Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var before = await service.GetAsync(_deptA, y, "M2", _adminAccount, CancellationToken.None);
        Assert.True(before.Editable);
        Assert.Equal(200m, before.Kpis.Single().Target);

        // a month ahead: in effect at once
        var changed = await service.ChangeAsync(
            new SaveEmployeeChangesRequest(_deptA, y, TargetChangeKinds.Month, "M2", TargetChangeReasons.Customers, "Chuyển khách",
                [new EmployeeChangeCellInput(_kpiId, teamMember.Id, 100m, 70m), new EmployeeChangeCellInput(_kpiId, member.Id, 100m, 130m)]),
            _adminAccount, CancellationToken.None);
        Assert.Single(changed.Applied);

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

        // secondary targets wait for the branch manager: one pending request per KPI and period, also for the database
        var extra = new SaveEmployeeChangesRequest(_deptA, y, TargetChangeKinds.Secondary, "Q1", TargetChangeReasons.NewCustomers, "Thêm khách trả lương",
            [new EmployeeChangeCellInput(_kpiId, teamMember.Id, 0m, 25m)]);
        Assert.Single((await service.ChangeAsync(extra, _adminAccount, CancellationToken.None)).Requested);
        db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<ConflictException>(() => service.ChangeAsync(extra, _adminAccount, CancellationToken.None));
        var request = await db.TargetChangeRequests.AsNoTracking().Include(r => r.Lines).SingleAsync(r => r.DepartmentId == _deptA && r.Year == y);
        Assert.Equal((2, _branchId, 25m), (request.Lines.Count, request.BranchId, request.Lines.Sum(l => l.NewValue)));
        db.TargetChangeRequests.Add(new TargetChangeRequest
        {
            BranchId = _branchId,
            DepartmentId = _deptA,
            Year = y,
            Kind = request.Kind,
            KpiDefinitionId = _kpiId,
            EvaluationPeriodId = request.EvaluationPeriodId,
            ReasonType = request.ReasonType,
            Reason = "Lần hai",
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        // two answers at once: the second finds the request answered
        var decider = Guid.NewGuid();
        await using var other = _provider.CreateAsyncScope();
        var otherDb = other.ServiceProvider.GetRequiredService<AppDbContext>();
        var stale = await otherDb.TargetChangeRequests.SingleAsync(r => r.Id == request.Id);
        var approved = await service.DecideRequestAsync(request.Id, true, null, decider, CancellationToken.None);
        Assert.Equal(TargetChangeStatuses.Approved, approved.Status);
        stale.Status = TargetChangeStatuses.Rejected;
        stale.DecisionNote = "Trùng";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => otherDb.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Equal(25m, await db.TargetAssignments.IgnoreQueryFilters()
            .Where(t => t.EmployeeId == teamMember.Id && t.TargetKind == TargetKinds.Secondary && t.EvaluationPeriodId == year.Id).Select(t => t.TargetValue).SingleAsync());
        Assert.Equal(1170m, Value(null, teamMember.Id, year));
        Assert.Contains(notifier.Drafts, d => d.RecipientEmployeeId == teamMember.Id && d.Type == NotificationType.TargetRevised);
    }

    [PostgresFact]
    public async Task Transfer_RunningMonthKeepsTheAchieved_TheRestMovesThroughATeam_WithTheSecondary()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var y = today.Year;
        var year = await db.EvaluationPeriods.FirstOrDefaultAsync(p => p.Code == $"{y}" && p.PeriodType == PeriodType.Year);
        if (year is null)
        {
            year = new EvaluationPeriod { Id = Guid.NewGuid(), Code = $"{y}", Name = $"{y}", PeriodType = PeriodType.Year, Status = PeriodStatus.Open, StartDate = new(y, 1, 1), EndDate = new(y, 12, 31), UpdatedAt = now };
            db.EvaluationPeriods.Add(year);
            await db.SaveChangesAsync();
        }

        var quarters = await db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Quarter && p.StartDate.Year == y).OrderBy(p => p.StartDate).ToListAsync();
        if (quarters.Count == 0)
        {
            quarters = Enumerable.Range(0, 4).Select(i => new EvaluationPeriod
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
        }

        var months = await db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == y).OrderBy(p => p.StartDate).ToListAsync();
        if (months.Count == 0)
        {
            months = Enumerable.Range(0, 12).Select(j => new EvaluationPeriod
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
        }

        var member = await db.Employees.SingleAsync(e => e.Id == _memberId);
        var leaver = Employee("PG-LEAVE", _teamId, member.JobPositionId, now);
        // hired this month, in the team, without any target yet
        var joiner = Employee("PG-NEW", _teamId, member.JobPositionId, now);
        joiner.HireDate = today;
        var position = await db.JobPositions.Include(j => j.KpiDefinitions).SingleAsync(j => j.Id == member.JobPositionId);
        position.KpiDefinitions.Add(await db.KpiDefinitions.SingleAsync(k => k.Id == _kpiId));
        db.Employees.AddRange(leaver, joiner);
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

        TargetAssignment? running = null;
        foreach (var (employee, parent) in new[] { (member.Id, deptYear.Id), (leaver.Id, teamYear.Id) })
        {
            var empYear = Row(null, employee, year, 1200m, parent, TargetSplitDimension.Org);
            rows.Add(empYear);
            foreach (var (q, i) in quarters.Select((q, i) => (q, i)))
            {
                var empQuarter = Row(null, employee, q, 300m, empYear.Id, TargetSplitDimension.Period);
                rows.Add(empQuarter);
                foreach (var mo in months.Skip(i * 3).Take(3))
                {
                    var monthRow = Row(null, employee, mo, 100m, empQuarter.Id, TargetSplitDimension.Period);
                    rows.Add(monthRow);
                    if (employee == leaver.Id && mo.StartDate.Month == today.Month)
                    {
                        running = monthRow;
                    }
                }
            }
        }

        // the leaver's secondary: 10 a quarter
        var secondaryYear = Row(null, leaver.Id, year, 40m, deptYear.Id, TargetSplitDimension.Org);
        secondaryYear.TargetKind = TargetKinds.Secondary;
        rows.Add(secondaryYear);
        rows.AddRange(quarters.Select(q =>
        {
            var row = Row(null, leaver.Id, q, 10m, secondaryYear.Id, TargetSplitDimension.Period);
            row.TargetKind = TargetKinds.Secondary;
            return row;
        }));
        db.TargetAssignments.AddRange(rows);
        db.ActualProgresses.Add(new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = running!.Id, ProgressDate = today, Value = 30m, Status = ActualProgressStatus.Valid, UpdatedAt = now });
        // the leaver has already left in HR: still picked as the one who transfers, never as a receiver
        leaver.Status = EmployeeStatus.Terminated;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var notifier = new RecordingNotifier();
        var service = new EmployeePeriodService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), notifier, new WeekdayWorkingDayCalendar(), Microsoft.Extensions.Options.Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var preview = await service.GetTransferAsync(_deptA, y, leaver.Id, null, null, _adminAccount, CancellationToken.None);
        var left = 13 - today.Month;
        Assert.Equal(today.Month, preview.FromMonth);
        Assert.Equal(left, preview.Months.Count);
        var kpi = Assert.Single(preview.Kpis);
        Assert.Equal((100m, 30m, 30m, 70m), (kpi.Current[0], kpi.Achieved[0], kpi.Keeps[0], kpi.Transfer[0]));
        Assert.All(kpi.Transfer.Skip(1), v => Assert.Equal(100m, v));
        Assert.Equal(new[] { member.Id, joiner.Id }.Order(), kpi.Receivers.Select(x => x.EmployeeId).Order());
        Assert.Equal(EmployeeTransferReasons.Leaving, preview.ReasonType);
        Assert.Equal(today.Month, preview.Employees.Single(e => e.Id == joiner.Id).JoinedMonth);
        Assert.False(preview.Employees.Single(e => e.Id == leaver.Id).Active);
        Assert.Equal([10m], kpi.Secondary!.TakeLast(1));

        var moved = kpi.Transfer.ToList();
        await Assert.ThrowsAsync<NotFoundException>(() => service.SaveTransferAsync(new SaveEmployeeTransferRequest(
            _deptA, y, Guid.NewGuid(), today.Month, EmployeeTransferReasons.Leaving, "Nghỉ việc", null,
            [new EmployeeTransferKpiInput(_kpiId, [new EmployeeTransferValuesInput(member.Id, moved)], null)]), _adminAccount, CancellationToken.None));
        // a preview older than the numbers is refused instead of mis-splitting
        var stale = await Assert.ThrowsAsync<ConflictException>(() => service.SaveTransferAsync(new SaveEmployeeTransferRequest(
            _deptA, y, leaver.Id, today.Month, EmployeeTransferReasons.Leaving, "Nghỉ việc", null,
            [new EmployeeTransferKpiInput(_kpiId, [new EmployeeTransferValuesInput(member.Id, moved.Select(v => v + 1).ToList())], null, moved.Select(v => v + 1).ToList())]),
            _adminAccount, CancellationToken.None));
        Assert.Equal(ErrorCodes.TargetInvalidState, stale.ErrorCode);
        Assert.Empty(notifier.Drafts);
        await Assert.ThrowsAsync<ValidationException>(() => service.SaveTransferAsync(new SaveEmployeeTransferRequest(
            _deptA, y, leaver.Id, today.Month, EmployeeTransferReasons.Leaving, "Nghỉ việc", null,
            [new EmployeeTransferKpiInput(_kpiId, [new EmployeeTransferValuesInput(member.Id, moved.Select(v => v - 1).ToList())], null)]), _adminAccount, CancellationToken.None));

        var saved = await service.SaveTransferAsync(new SaveEmployeeTransferRequest(
            _deptA, y, leaver.Id, today.Month, EmployeeTransferReasons.Leaving, "Nghỉ việc", "MOVE",
            [new EmployeeTransferKpiInput(
                _kpiId,
                [new EmployeeTransferValuesInput(member.Id, moved.Select(v => v - 10).ToList()), new EmployeeTransferValuesInput(joiner.Id, moved.Select(_ => 10m).ToList())],
                [new EmployeeTransferValuesInput(member.Id, kpi.SecondaryMoves!.ToList())])]),
            _adminAccount, CancellationToken.None);
        Assert.All(saved.Kpis.Single().Transfer, v => Assert.Equal(0m, v));
        Assert.Equal(new[] { leaver.Id, member.Id, joiner.Id }.Order(), notifier.Drafts.Select(d => d.RecipientEmployeeId).Order());

        db.ChangeTracker.Clear();
        decimal Value(Guid? department, Guid? employee, EvaluationPeriod period) => db.TargetAssignments.AsNoTracking()
            .Single(t => t.DepartmentId == department && t.EmployeeId == employee && t.EvaluationPeriodId == period.Id && t.Status == TargetAssignmentStatus.Active).TargetValue;
        var runningMonth = months[today.Month - 1];
        var total = moved.Sum();
        Assert.Equal(30m, Value(null, leaver.Id, runningMonth));
        Assert.Equal(160m, Value(null, member.Id, runningMonth));
        // the new employee has the year, the running quarter and its months; the months before they came are 0
        Assert.Equal(10m, Value(null, joiner.Id, runningMonth));
        Assert.Equal(10m * moved.Count, Value(null, joiner.Id, year));
        Assert.Equal(0m, db.TargetAssignments.AsNoTracking().Where(t => t.EmployeeId == joiner.Id && t.EvaluationPeriod.PeriodType == PeriodType.Month
            && t.EvaluationPeriod.StartDate < runningMonth.StartDate).Sum(t => t.TargetValue));
        Assert.Equal(EmployeeTargetAckStatus.Pending, (await db.EmployeeTargetAcks.AsNoTracking().SingleAsync(a => a.EmployeeId == joiner.Id && a.Year == y)).Status);
        Assert.Equal(1200m - total, Value(null, leaver.Id, year));
        Assert.Equal(1200m + total - (10m * moved.Count), Value(null, member.Id, year));
        Assert.Equal(1200m - total + (10m * moved.Count), Value(_teamId, null, year));
        Assert.Equal(2400m, Value(_deptA, null, year));
        var secondary = await db.TargetAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.TargetKind == TargetKinds.Secondary && t.SplitDimension == TargetSplitDimension.Org && t.KpiDefinitionId == _kpiId && t.EvaluationPeriodId == year.Id)
            .ToDictionaryAsync(t => t.EmployeeId!.Value, t => t.TargetValue);
        var movedSecondary = kpi.SecondaryMoves!.Sum();
        Assert.Equal(movedSecondary, secondary[member.Id]);
        Assert.Equal(40m - movedSecondary, secondary.GetValueOrDefault(leaver.Id));

        var history = Assert.Single(await service.GetTransferHistoryAsync(_deptA, y, _adminAccount, CancellationToken.None));
        Assert.Equal((leaver.Id, EmployeeTransferReasons.Leaving, "Nghỉ việc"), (history.FromEmployeeId, history.ReasonType, history.Reason));
        Assert.False(string.IsNullOrEmpty(history.By));
        Assert.Contains(history.Cells, c => c.EmployeeId == joiner.Id && c.Period == $"M{today.Month}" && (c.From, c.To) == (0m, 10m));
    }

    /// <summary>
    /// Someone moving from A to B on 01/07: B can give the same KPI before that day, A can still hand over after it, and
    /// each keeps the results of its own half. The database refuses a second target under the same department only.
    /// </summary>
    [PostgresFact]
    public async Task WhoChangesDepartments_HasTheKpiUnderBoth()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        const int y = 2036;
        EvaluationPeriod Period(string code, PeriodType type, int month, int length, Guid? parent) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            PeriodType = type,
            ParentPeriodId = parent,
            Status = PeriodStatus.Open,
            StartDate = new(y, month, 1),
            EndDate = new DateOnly(y, month, 1).AddMonths(length).AddDays(-1),
            UpdatedAt = now,
        };
        var year = Period($"{y}", PeriodType.Year, 1, 12, null);
        var quarters = Enumerable.Range(0, 4).Select(q => Period($"{y}-Q{q + 1}", PeriodType.Quarter, (q * 3) + 1, 3, year.Id)).ToList();
        var months = Enumerable.Range(0, 12).Select(j => Period($"{y}-{j + 1:00}", PeriodType.Month, j + 1, 1, quarters[j / 3].Id)).ToList();
        db.EvaluationPeriods.Add(year);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(quarters);
        await db.SaveChangesAsync();
        db.EvaluationPeriods.AddRange(months);

        var position = await db.JobPositions.Include(j => j.KpiDefinitions).SingleAsync(j => j.Id == db.Employees.Single(e => e.Id == _memberId).JobPositionId);
        position.KpiDefinitions.Add(await db.KpiDefinitions.SingleAsync(k => k.Id == _kpiId));
        var mover = Employee("PG-MOVE", _deptA, position.Id, now);
        var host = Employee("PG-HOST", _deptB, position.Id, now);
        db.Employees.AddRange(mover, host);
        await db.SaveChangesAsync();
        var july = new DateOnly(y, 7, 1);
        db.EmployeeDepartmentHistories.AddRange(
            new EmployeeDepartmentHistory { EmployeeId = mover.Id, DepartmentId = _deptA, EffectiveFrom = new(2024, 1, 1), EffectiveTo = july },
            new EmployeeDepartmentHistory { EmployeeId = mover.Id, DepartmentId = _deptB, EffectiveFrom = july });

        TargetAssignment Row(Guid? departmentId, Guid? employeeId, EvaluationPeriod period, decimal value, Guid? parentId, TargetSplitDimension? split)
        {
            var row = new TargetAssignment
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
            db.TargetAssignments.Add(row);
            return row;
        }

        var branchYear = Row(_branchId, null, year, 3600m, null, null);
        var monthOf = new Dictionary<(Guid Employee, int Month), Guid>();
        var yearA = Guid.Empty;
        foreach (var (unit, people) in new[] { (_deptA, new[] { _memberId, mover.Id }), (_deptB, [host.Id]) })
        {
            var deptYear = Row(unit, null, year, 1200m * people.Length, branchYear.Id, TargetSplitDimension.Org);
            yearA = unit == _deptA ? deptYear.Id : yearA;
            foreach (var q in quarters)
            {
                Row(unit, null, q, 300m * people.Length, deptYear.Id, TargetSplitDimension.Period);
            }

            foreach (var person in people)
            {
                var own = Row(null, person, year, 1200m, deptYear.Id, TargetSplitDimension.Org);
                for (var j = 0; j < 12; j++)
                {
                    var quarter = j % 3 == 0 ? Row(null, person, quarters[j / 3], 300m, own.Id, TargetSplitDimension.Period).Id : monthOf[(person, -1)];
                    monthOf[(person, -1)] = quarter;
                    monthOf[(person, j)] = Row(null, person, months[j], 100m, quarter, TargetSplitDimension.Period).Id;
                }
            }
        }

        db.ActualProgresses.AddRange(
            new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = monthOf[(mover.Id, 2)], ProgressDate = new(y, 3, 10), Value = 40m, Status = ActualProgressStatus.Valid, UpdatedAt = now },
            new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = monthOf[(mover.Id, 7)], ProgressDate = new(y, 8, 10), Value = 50m, Status = ActualProgressStatus.Valid, UpdatedAt = now });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new EmployeePeriodService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new WeekdayWorkingDayCalendar(), Microsoft.Extensions.Options.Options.Create(new G54.BLL.Common.SystemParametersOptions()));
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments, CancellationToken.None);
        Assert.Equal(1, (await DepartmentHandover.KpisLeftAsync(db, hierarchy, new() { [mover.Id] = _deptA }, july, CancellationToken.None))[mover.Id]);
        Assert.Empty(await DepartmentHandover.KpisLeftAsync(db, hierarchy, new() { [mover.Id] = _deptB }, july, CancellationToken.None));
        decimal[] ten = [10m, 10m, 10m, 10m, 10m, 10m];
        await service.SaveTransferAsync(new SaveEmployeeTransferRequest(
            _deptB, y, host.Id, 7, EmployeeTransferReasons.Reassign, "Chia lại", null,
            [new EmployeeTransferKpiInput(_kpiId, [new EmployeeTransferValuesInput(mover.Id, ten)], null, ten)]), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();
        (await db.Employees.SingleAsync(e => e.Id == mover.Id)).DepartmentId = _deptB;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await service.SaveTransferAsync(new SaveEmployeeTransferRequest(
            _deptA, y, mover.Id, 7, EmployeeTransferReasons.DepartmentChange, "Chuyển phòng", null,
            [new EmployeeTransferKpiInput(_kpiId, [new EmployeeTransferValuesInput(_memberId, [100m, 100m, 100m, 100m, 100m, 100m])], null)]), _adminAccount, CancellationToken.None);
        db.ChangeTracker.Clear();

        Assert.Empty(await DepartmentHandover.KpisLeftAsync(db, hierarchy, new() { [host.Id] = _deptB }, new(y + 1, 1, 1), CancellationToken.None));
        Assert.Equal([60m, 600m], (await db.TargetAssignments.AsNoTracking()
            .Where(t => t.EmployeeId == mover.Id && t.EvaluationPeriodId == year.Id && t.Status == TargetAssignmentStatus.Active).Select(t => t.TargetValue).ToListAsync()).Order());

        // the branch manager's and the department manager's pages: each half under its own department
        var setup = new TargetSetupService(new UnitOfWork(db), new AdminPermissions(), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), new NoOpTargetPlanDraftService());
        var halves = (await setup.GetYearPlanEmployeesAsync(_branchId, y, _adminAccount, CancellationToken.None)).Rows.Where(r => r.EmployeeId == mover.Id).ToDictionary(r => r.DepartmentId);
        Assert.Equal((600m, 40m, null), (halves[_deptA].Target, halves[_deptA].ActualMonths[2], halves[_deptA].ActualMonths[7]));
        Assert.Equal((60m, null, 50m), (halves[_deptB].Target, halves[_deptB].ActualMonths[2], halves[_deptB].ActualMonths[7]));
        Assert.NotEmpty((await setup.GetYearPlanAsync(_branchId, y, _adminAccount, CancellationToken.None)).Kpis);
        var plans = new EmployeePlanService(new UnitOfWork(db), db, new AdminPermissions(), new NoOpTargetChangeLogService());
        var plan = Assert.Single((await plans.GetAsync(_deptA, y, _adminAccount, CancellationToken.None)).Kpis);
        Assert.Equal((600m, true), (plan.Employees.Single(e => e.EmployeeId == mover.Id).Year.Value, plan.Employees.Sum(e => e.Year.Value) == plan.Department.Year));

        Row(null, mover.Id, year, 0m, yearA, TargetSplitDimension.Org);
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    /// <summary>Shares draft years evenly over the 4 quarters just added; answers the quarters.</summary>
    private static async Task<List<Guid>> SaveQuartersAsync(AppDbContext db, TargetAssignment[] years, DateTimeOffset now)
    {
        var periods = db.ChangeTracker.Entries<EvaluationPeriod>().Select(e => e.Entity).Where(p => p.PeriodType == PeriodType.Quarter).ToList();
        db.TargetAssignments.AddRange(years.SelectMany(own => periods.Select(p => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = own.Id,
            DepartmentId = own.DepartmentId,
            KpiDefinitionId = own.KpiDefinitionId,
            EvaluationPeriodId = p.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = own.TargetValue / 4,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
            CreatedAt = now,
            AssignedAt = now,
        })));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return [.. periods.Select(p => p.Id)];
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

    /// <summary>An ACTIVE target row of the test KPI and period; ORG split when it has a parent.</summary>
    private TargetAssignment Row(Guid? departmentId, Guid? employeeId, decimal value, Guid? parentId = null) => new()
    {
        Id = Guid.NewGuid(),
        KpiDefinitionId = _kpiId,
        EvaluationPeriodId = _periodId,
        DepartmentId = departmentId,
        EmployeeId = employeeId,
        ParentAssignmentId = parentId,
        SplitDimension = parentId is null ? null : TargetSplitDimension.Org,
        TargetValue = value,
        Version = 1,
        Status = TargetAssignmentStatus.Active,
        CreatedAt = DateTimeOffset.UtcNow,
        AssignedAt = DateTimeOffset.UtcNow,
        ApprovedAt = DateTimeOffset.UtcNow,
    };

    /// <summary>Saves the rows in one transaction (the children-sum trigger is deferred to its commit).</summary>
    private async Task SaveAsync(params TargetAssignment[] rows)
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.TargetAssignments.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private async Task<int> CountAsync()
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().TargetAssignments.CountAsync();
    }

    [PostgresFact]
    public async Task FullChain_BranchToDepartmentToTeamAndEmployee_IsStoredAsActiveOrgSplits()
    {
        var root = Row(_branchId, null, 1000m);
        var deptA = Row(_deptA, null, 600m, root.Id);
        var deptB = Row(_deptB, null, 400m, root.Id);
        var team = Row(_teamId, null, 200m, deptA.Id);
        var member = Row(null, _memberId, 400m, deptA.Id);

        await SaveAsync(root, deptA, deptB, team, member);

        Assert.Equal(5, await CountAsync());
    }

    [PostgresFact]
    public async Task ASumMismatch_IsRejectedByTheDatabaseAndLeavesNothingBehind()
    {
        var root = Row(_branchId, null, 1000m);
        await SaveAsync(root);

        // the deferred trigger fires at commit, so the error may surface as the raw PostgresException
        var error = await Assert.ThrowsAnyAsync<Exception>(
            () => SaveAsync(Row(_deptA, null, 600m, root.Id), Row(_deptB, null, 300m, root.Id)));
        Assert.Contains("must sum to parent target", (error.InnerException ?? error).Message, StringComparison.Ordinal);

        Assert.Equal(1, await CountAsync());
    }

    /// <summary>What PostgreSQL really says when a second writer loses reaches the user as a conflict, not as a system error.</summary>
    [PostgresFact]
    public async Task ASecondWriterRefusedByTheDatabase_IsAnsweredAsAConflict()
    {
        var root = Row(_branchId, null, 1000m);
        await SaveAsync(root);
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);

        foreach (var second in new[] { Row(_deptA, null, 600m, root.Id), Row(_branchId, null, 5m) })
        {
            var refused = await Assert.ThrowsAnyAsync<Exception>(() => SaveAsync(second));
            var context = new DefaultHttpContext();
            await handler.TryHandleAsync(context, refused, CancellationToken.None);
            Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        }
    }

    [PostgresFact]
    public async Task AChildOutsideTheParentsOrganisation_IsRejectedByTheDatabase()
    {
        var root = Row(_branchId, null, 1000m);
        var deptA = Row(_deptA, null, 1000m, root.Id);
        await SaveAsync(root, deptA);

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => SaveAsync(Row(_deptB, null, 1000m, deptA.Id)));
    }

    [PostgresFact]
    public async Task ADuplicateRoot_IsRejectedByTheDatabase()
    {
        await SaveAsync(Row(_branchId, null, 1000m));

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => SaveAsync(Row(_branchId, null, 5m)));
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
