using G54.BLL.Common;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.UnitTests;

// KPI-CALC Phase 4 EX-T06: eBank and Auto Saving count distinct CIF per level and period, traced through
// actual_progress -> work_result_item -> verified_work_result -> verification -> result_submission -> work.customer_cif.
public sealed class KpiCalcPhase4Ex06PostgresTests : IAsyncLifetime
{
    private readonly string _database = $"g54_p4_ex06_{Guid.NewGuid():N}";
    private static readonly Guid WorkTypeId = Guid.NewGuid();
    private ServiceProvider _provider = null!;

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

    /// <summary>
    /// Reads and counts in one call. Moved here from <see cref="KpiDistinctCustomerReader"/> (2.5): this test class is
    /// the only caller, product code only ever loads rows itself and calls <see cref="KpiDistinctCustomerReader.Count"/>.
    /// </summary>
    private static async Task<KpiDistinctCustomerResult> ReadDistinctCustomersAsync(
        AppDbContext db, Guid kpiId, IReadOnlyCollection<Guid> employeeIds, DateOnly start, DateOnly end, bool periodClosed, CancellationToken ct)
    {
        var ids = employeeIds.Distinct().ToArray();
        var rows = await db.ActualProgresses.AsNoTracking()
            .Where(ap => ap.Status == ActualProgressStatus.Valid
                && ap.TargetAssignment.KpiDefinitionId == kpiId
                && ap.TargetAssignment.EmployeeId != null && ids.Contains(ap.TargetAssignment.EmployeeId.Value)
                && ap.ProgressDate >= start && ap.ProgressDate <= end)
            .Select(ap => new DistinctProgressRow(ap.Id, ap.TargetAssignment.EmployeeId!.Value, ap.Value))
            .ToListAsync(ct);
        return KpiDistinctCustomerReader.Count(rows, await KpiDistinctCustomerReader.LoadAsync(db.WorkResultItems, rows, ct), periodClosed);
    }

    [PostgresFact]
    public async Task ExT06_SameCifAcrossMonthsAndRms_CountsOncePerLevelAndPeriod()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm1, rm2, ebank, auto) = await SetupAsync(db);

        // eBank: CIF A three times in January and once in February for RM1; RM2 also serves CIF A in February.
        await RecordAsync(db, rm1, ebank, "cif-a", new(2026, 1, 5));
        await RecordAsync(db, rm1, ebank, "CIF-A", new(2026, 1, 12));
        await RecordAsync(db, rm1, ebank, " cif-a ", new(2026, 1, 20));
        await RecordAsync(db, rm1, ebank, "CIF-A", new(2026, 2, 3));
        await RecordAsync(db, rm2, ebank, "CIF-A", new(2026, 2, 10));
        // Auto Saving is counted independently of eBank.
        await RecordAsync(db, rm1, auto, "CIF-A", new(2026, 1, 8));

        async Task<KpiDistinctCustomerResult> Count(Guid kpi, Guid[] rms, DateOnly from, DateOnly to) =>
            await ReadDistinctCustomersAsync(db, kpi, rms, from, to, periodClosed: false, CancellationToken.None);

        Assert.Equal(1m, (await Count(ebank, [rm1], new(2026, 1, 1), new(2026, 1, 31))).Actual.Actual);
        Assert.Equal(1m, (await Count(ebank, [rm1], new(2026, 2, 1), new(2026, 2, 28))).Actual.Actual);
        Assert.Equal(1m, (await Count(ebank, [rm1], new(2026, 1, 1), new(2026, 3, 31))).Actual.Actual);
        Assert.Equal(1m, (await Count(ebank, [rm1], new(2026, 1, 1), new(2026, 6, 30))).Actual.Actual);
        Assert.Equal(1m, (await Count(ebank, [rm1], new(2026, 1, 1), new(2026, 12, 31))).Actual.Actual);
        Assert.Equal(1m, (await Count(auto, [rm1], new(2026, 1, 1), new(2026, 12, 31))).Actual.Actual);

        // Each RM keeps its own customer; the unit counts the CIF once and flags it for reconciliation.
        Assert.Equal(1m, (await Count(ebank, [rm2], new(2026, 1, 1), new(2026, 12, 31))).Actual.Actual);
        var unit = await Count(ebank, [rm1, rm2], new(2026, 1, 1), new(2026, 12, 31));
        Assert.Equal(1m, unit.Actual.Actual);
        Assert.Equal(["CIF-A"], unit.SharedCifs);
    }

    [PostgresFact]
    public async Task ExT06_UntraceableAmount_IsMissingData_NotZeroOrSum()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm1, _, ebank, _) = await SetupAsync(db);
        await RecordAsync(db, rm1, ebank, "CIF-B", new(2026, 3, 2));
        await RecordAsync(db, rm1, ebank, null, new(2026, 3, 9));
        var assignment = await db.TargetAssignments.FirstAsync(t => t.EmployeeId == rm1 && t.KpiDefinitionId == ebank);
        var period = new DateOnly(2026, 4, 1);
        db.ActualProgresses.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = assignment.Id,
            ProgressDate = period,
            Value = 1m,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var march = await ReadDistinctCustomersAsync(db, ebank, [rm1], new(2026, 3, 1), new(2026, 3, 31), periodClosed: false, CancellationToken.None);
        var april = await ReadDistinctCustomersAsync(db, ebank, [rm1], new(2026, 4, 1), new(2026, 4, 30), periodClosed: false, CancellationToken.None);
        var may = await ReadDistinctCustomersAsync(db, ebank, [rm1], new(2026, 5, 1), new(2026, 5, 31), periodClosed: false, CancellationToken.None);
        Assert.Equal(KpiActualStatus.MissingData, march.Actual.Status);
        Assert.Null(march.Actual.Actual);
        Assert.Equal(KpiActualStatus.MissingData, april.Actual.Status);
        Assert.Equal(KpiActualStatus.NoData, may.Actual.Status);
    }

    // Rule 1 and 2: a fully traced closed period stays distinct (locking does not turn 1 back into 3); an untraced closed
    // period keeps the recorded sum, flagged Legacy; an untraced open period is MissingData (rule 3, test above).
    [PostgresFact]
    public async Task ExT06_ClosedPeriod_DistinctWhenTraced_LegacySumWhenNot()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm1, _, ebank, _) = await SetupAsync(db);
        await RecordAsync(db, rm1, ebank, "CIF-C", new(2026, 6, 2));
        await RecordAsync(db, rm1, ebank, "CIF-C", new(2026, 6, 9));
        await RecordAsync(db, rm1, ebank, "CIF-C", new(2026, 6, 16));
        await RecordAsync(db, rm1, ebank, "CIF-D", new(2026, 7, 2));
        await RecordAsync(db, rm1, ebank, null, new(2026, 7, 9));

        async Task<KpiDistinctCustomerResult> Read(DateOnly from, DateOnly to, bool closed) =>
            await ReadDistinctCustomersAsync(db, ebank, [rm1], from, to, closed, CancellationToken.None);

        var juneOpen = await Read(new(2026, 6, 1), new(2026, 6, 30), closed: false);
        var juneClosed = await Read(new(2026, 6, 1), new(2026, 6, 30), closed: true);
        Assert.Equal(1m, juneOpen.Actual.Actual);
        Assert.Equal(1m, juneClosed.Actual.Actual);
        Assert.False(juneClosed.Legacy);

        var julyClosed = await Read(new(2026, 7, 1), new(2026, 7, 31), closed: true);
        Assert.Equal(2m, julyClosed.Actual.Actual);
        Assert.True(julyClosed.Legacy);
        Assert.Equal(KpiActualStatus.MissingData, (await Read(new(2026, 7, 1), new(2026, 7, 31), closed: false)).Actual.Status);
    }

    // Readers agree: the evaluation score sees the same distinct Actual as the shared reader (2 customers, not 4 results).
    [PostgresFact]
    public async Task ExT06_ScoreCalculatorAndReader_GiveTheSameDistinctActual()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm1, _, ebank, _) = await SetupAsync(db);
        await RecordAsync(db, rm1, ebank, "CIF-A", new(2026, 1, 5));
        await RecordAsync(db, rm1, ebank, "CIF-A", new(2026, 1, 12));
        await RecordAsync(db, rm1, ebank, "CIF-A", new(2026, 1, 20));
        await RecordAsync(db, rm1, ebank, "CIF-B", new(2026, 2, 3));
        var (year, scored) = await ScoreYearAsync(db, rm1, ebank);
        var reader = await ReadDistinctCustomersAsync(db, ebank, [rm1], year.StartDate, year.EndDate, periodClosed: false, CancellationToken.None);

        Assert.Equal(2m, reader.Actual.Actual);
        Assert.Equal(2m, Assert.Single(scored).ActualValue);
    }

    // A target changed mid-period splits the score into segments; a customer seen in both still counts once (EX06B),
    // in the segment holding its earliest business date.
    [PostgresFact]
    public async Task ExT06_TargetChangedMidPeriod_CustomerCountsOnceAcrossSegments()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm1, _, ebank, _) = await SetupAsync(db);
        var first = await db.TargetAssignments.SingleAsync(t => t.EmployeeId == rm1 && t.KpiDefinitionId == ebank);
        first.EffectiveFrom = new DateOnly(2026, 1, 1);
        first.EffectiveTo = new DateOnly(2026, 6, 30);
        first.Status = TargetAssignmentStatus.Superseded;
        db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = ebank,
            EmployeeId = rm1,
            EvaluationPeriodId = first.EvaluationPeriodId,
            Version = 2,
            TargetValue = 12m,
            EffectiveFrom = new DateOnly(2026, 7, 1),
            Status = TargetAssignmentStatus.Active,
            AssignedAt = first.AssignedAt,
            ApprovedAt = first.ApprovedAt,
            CreatedAt = first.CreatedAt,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        await RecordAsync(db, rm1, ebank, "CIF-A", new(2026, 2, 3));
        await RecordAsync(db, rm1, ebank, "CIF-A", new(2026, 8, 3));
        await RecordAsync(db, rm1, ebank, "CIF-B", new(2026, 8, 10));

        var (_, scored) = await ScoreYearAsync(db, rm1, ebank);

        Assert.Equal(2, scored.Count);
        Assert.Equal(2m, scored.Sum(k => k.ActualValue));
        Assert.Equal([1m, 1m], scored.Select(k => k.ActualValue!.Value));
    }

    private static async Task<(EvaluationPeriod Year, List<ScoredKpi> Kpis)> ScoreYearAsync(AppDbContext db, Guid rm1, Guid ebank)
    {
        var year = await db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Year && p.StartDate == new DateOnly(2026, 1, 1));
        var employee = await db.Employees.SingleAsync(e => e.Id == rm1);
        var now = DateTimeOffset.UtcNow;
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = employee.JobPositionId,
            Code = "EX06",
            Name = "EX06",
            Version = 1,
            EffectiveFrom = new(2026, 1, 1),
            Status = EvaluationProfileStatus.Draft,
            UpdatedAt = now,
        };
        var root = new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = profile.Id, Name = "KD", WeightPercent = 100m, DisplayOrder = 1, UpdatedAt = now };
        db.EvaluationProfiles.Add(profile);
        db.EvaluationProfileItems.AddRange(root, new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            ParentItemId = root.Id,
            KpiDefinitionId = ebank,
            WeightPercent = 100m,
            DisplayOrder = 1,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();
        profile.Status = EvaluationProfileStatus.Active;
        profile.ApprovedAt = now;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var loaded = await db.EvaluationProfiles.Include(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition)
            .ThenInclude(k => k!.KpiGroup).SingleAsync(p => p.Id == profile.Id);
        var scored = await new PerformanceScoreCalculator(db, new PerformanceScoreFormula()).CalculateAsync(
            [new PerformanceScoreSubject(rm1, employee.DepartmentId, loaded, new Dictionary<Guid, QualitativeScoreInputDto>())], year);
        return (year, Assert.Single(scored[rm1].Groups).Kpis.ToList());
    }

    private static async Task<(Guid Rm1, Guid Rm2, Guid Ebank, Guid Auto)> SetupAsync(AppDbContext db)
    {
        var (request, _, _) = await KpiCalcPhase3CustomerTests.SetupAsync(db);
        var now = DateTimeOffset.UtcNow;
        var rm1 = await db.Employees.SingleAsync(e => e.Id == request.CreditedEmployeeId);
        var rm2 = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "EX06-RM2",
            FullName = "RM 2",
            Email = "ex06-rm2@bank.test",
            DepartmentId = rm1.DepartmentId,
            JobPositionId = rm1.JobPositionId,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        db.Employees.Add(rm2);
        var group = await db.KpiDefinitions.Select(k => k.KpiGroupId).FirstAsync();
        KpiDefinition Kpi(string code) => new()
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group,
            Code = code,
            Name = code,
            Unit = "KH",
            AggregationType = KpiAggregationType.Sum,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        var ebank = Kpi("KPI_EBANK_ACTIVE");
        var auto = Kpi("KPI_AUTO_SAVING");
        db.KpiDefinitions.AddRange(ebank, auto);
        var workType = new WorkType { Id = WorkTypeId, Code = "EX06-WT", Name = "EX06", Status = RecordStatus.Active, UpdatedAt = now };
        db.WorkTypes.Add(workType);
        db.WorkTypeKpis.AddRange(
            new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = WorkTypeId, KpiDefinitionId = ebank.Id, EffectiveFrom = new(2020, 1, 1), UpdatedAt = now },
            new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = WorkTypeId, KpiDefinitionId = auto.Id, EffectiveFrom = new(2020, 1, 1), UpdatedAt = now });
        var year = await db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Year && p.StartDate == new DateOnly(2026, 1, 1));
        foreach (var (employee, kpi) in new[] { (rm1.Id, ebank.Id), (rm2.Id, ebank.Id), (rm1.Id, auto.Id) })
        {
            db.TargetAssignments.Add(new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = kpi,
                EmployeeId = employee,
                EvaluationPeriodId = year.Id,
                Version = 1,
                TargetValue = 10m,
                Status = TargetAssignmentStatus.Active,
                AssignedAt = now,
                ApprovedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await db.SaveChangesAsync();
        Assert.True(KpiDistinctCustomerReader.Applies(ebank) && KpiDistinctCustomerReader.Applies(auto));
        Assert.False(KpiDistinctCustomerReader.Applies(await db.KpiDefinitions.SingleAsync(k => k.CreditedFromCifEvent)));
        return (rm1.Id, rm2.Id, ebank.Id, auto.Id);
    }

    // One verified Work for one customer: Work -> submission -> approved verification -> verified result -> item -> progress.
    private static async Task RecordAsync(AppDbContext db, Guid employeeId, Guid kpiId, string? cif, DateOnly date)
    {
        var now = DateTimeOffset.UtcNow;
        var assignment = await db.TargetAssignments.FirstAsync(t => t.EmployeeId == employeeId && t.KpiDefinitionId == kpiId);
        var work = new Work
        {
            Id = Guid.NewGuid(),
            AssigneeEmployeeId = employeeId,
            CreatedBy = employeeId,
            Code = $"W-{Guid.NewGuid():N}"[..20],
            Title = "EX06",
            WorkTypeId = WorkTypeId,
            CustomerCif = cif,
            Priority = WorkPriority.Medium,
            Status = WorkStatus.Done,
            AssignedAt = now,
            UpdatedAt = now,
        };
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmitterEmployeeId = employeeId,
            SubmissionNo = 1,
            SubmittedAt = now,
            Status = SubmissionStatus.Submitted,
            UpdatedAt = now,
        };
        var verification = new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission.Id,
            VerifierEmployeeId = employeeId,
            RoundNo = 1,
            Decision = VerificationDecision.Approved,
            VerifiedAt = now,
            UpdatedAt = now,
        };
        var verified = new VerifiedWorkResult
        {
            Id = Guid.NewGuid(),
            VerificationId = verification.Id,
            VerifiedAt = now,
            Status = VerifiedResultStatus.Valid,
            UpdatedAt = now,
        };
        var progress = new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = assignment.Id,
            ProgressDate = date,
            Value = 1m,
            Status = ActualProgressStatus.Valid,
            UpdatedAt = now,
        };
        db.AddRange(work, submission, verification, verified, progress);
        db.WorkResultItems.Add(new WorkResultItem
        {
            Id = Guid.NewGuid(),
            VerifiedWorkResultId = verified.Id,
            ActualProgressId = progress.Id,
            EmployeeId = employeeId,
            Value = 2m,
            RawValue = 1m,
            MultiplierApplied = 2m,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }
}
