using System.Text.Json;
using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import.Reading;
// KPI-CALC spec Â§1, Â§4, Â§9, Â§11.1 and Â§11.2 / T05, P0-05/P0-09 (Phase 2).
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.EvaluationProfile;
using G54.BLL.Dtos.Submission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace G54.UnitTests;

public sealed class KpiCalcPendingActualProgressTests(KpiCalcPendingPostgresFixture fixture)
    : IClassFixture<KpiCalcPendingPostgresFixture>
{
    private static readonly DateOnly FirstDay = new(2027, 1, 15);
    private static readonly DateOnly SecondDay = FirstDay.AddDays(1);
    private static readonly DateTimeOffset Now = At(FirstDay);

    [Fact]
    public async Task SignedCasaProgressPersistsAndSumsToTwenty()
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, period, target) = await SeedAsync(db, "KPI_CASA", KpiAggregationType.Sum, KpiValueSource.Amount, "VND");

        db.ActualProgresses.Add(Progress(target.Id, FirstDay, -30m));
        await db.SaveChangesAsync();
        db.ActualProgresses.Add(Progress(target.Id, SecondDay, 50m));
        await db.SaveChangesAsync();

        Assert.Equal(new[] { -30m, 50m }, (await ReadProgressAsync(db, target.Id)).Select(row => row.Value));
        Assert.Equal(20m, await ScoreActualAsync(db, rm, kpi, period));
    }

    [Fact]
    public async Task NegativeCountProgressIsStillRejectedByPostgres()
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (_, _, _, target) = await SeedAsync(db, "KPI_ACC_OPEN", KpiAggregationType.Sum, KpiValueSource.Count, "account");
        db.ActualProgresses.Add(Progress(target.Id, FirstDay, 1m));
        await db.SaveChangesAsync();
        db.ActualProgresses.Add(Progress(target.Id, SecondDay, -1m));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Contains(postgres.SqlState, new[] { PostgresErrorCodes.CheckViolation, PostgresErrorCodes.RaiseException });
        Assert.Equal(1m, Assert.Single(await ReadProgressAsync(db, target.Id)).Value);
    }

    [Fact]
    public async Task VerifiedCsatRatingsPersistAndUseObservationCountAcrossDates()
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, period, target) = await SeedAsync(db, "KPI_CSAT", KpiAggregationType.Avg, KpiValueSource.Count, "star");
        var checker = EmployeeFor("CSAT-CHECKER", rm.DepartmentId, rm.JobPositionId);
        var type = new WorkType { Id = Guid.NewGuid(), Code = "CSAT", Name = "CSAT", Status = RecordStatus.Active, UpdatedAt = Now };
        db.AddRange(checker, type, new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = type.Id,
            KpiDefinitionId = kpi.Id,
            IsRequired = true,
            EffectiveFrom = period.StartDate,
            Multiplier = 1m,
            UpdatedAt = Now,
        });
        await db.SaveChangesAsync();

        // Distinct observations on unequal-volume days. An average of daily averages would be 4.5.
        await RecordRatingAsync(db, rm.Id, checker.Id, type, kpi.Id, "CSAT-1", FirstDay, 4m);
        await RecordRatingAsync(db, rm.Id, checker.Id, type, kpi.Id, "CSAT-2", SecondDay, 5m);
        await RecordRatingAsync(db, rm.Id, checker.Id, type, kpi.Id, "CSAT-3", SecondDay, 5m);

        Assert.Collection(await ReadProgressAsync(db, target.Id),
            row => Assert.Equal((FirstDay, 4m, (decimal?)1m), (row.ProgressDate, row.Value, row.Denominator)),
            row => Assert.Equal((SecondDay, 10m, (decimal?)2m), (row.ProgressDate, row.Value, row.Denominator)));

        // KPI-CALC P3D-08: a SERVICE_RATING AVG KPI scores from the imported ratings behind those readings, Σscore / count.
        var batch = new ImportBatch
        {
            Id = Guid.NewGuid(),
            FileType = ImportFileType.ServiceRating,
            FileName = "csat.xlsx",
            TotalRows = 3,
            ImportedRows = 3,
            ImportedBy = Guid.NewGuid(),
            ImportedAt = Now,
        };
        db.ImportBatches.Add(batch);
        foreach (var (code, day, score) in new[] { ("CSAT-1", FirstDay, (short)4), ("CSAT-2", SecondDay, (short)5), ("CSAT-3", SecondDay, (short)5) })
        {
            db.ServiceRatings.Add(new ServiceRating
            {
                Id = Guid.NewGuid(),
                ImportBatchId = batch.Id,
                EmployeeId = rm.Id,
                TransactionCode = code,
                RatingDate = day,
                Score = score,
                CreatedAt = Now,
            });
        }

        await db.SaveChangesAsync();
        Assert.Equal(4.6667m, await ScoreActualAsync(db, rm, kpi, period));
    }

    // S01–S04, S08–S11: signed ledger, both cancellation directions and idempotency.
    [Theory]
    [InlineData(-30, 50, 20, true, -30)]
    [InlineData(-30, 50, 20, false, 50)]
    [InlineData(-50, 20, -30, true, -50)]
    public async Task SignedRecorderAndInvalidationPreserveTheNet(
        int decrease, int increase, int net, bool invalidateIncrease, int remainder)
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, period, target) = await SeedAsync(db, "SIGNED-" + Guid.NewGuid().ToString("N")[..8],
            KpiAggregationType.Sum, KpiValueSource.Amount, "VND");
        kpi.AllowsNegativeActual = true;
        var (checker, type) = await AddMappingAsync(db, rm, kpi);
        var debit = await RecordRatingAsync(db, rm.Id, checker.Id, type, kpi.Id, type.Code + "-D", FirstDay, decrease);
        Assert.Equal(decrease, Assert.Single(await ReadProgressAsync(db, target.Id)).Value);
        var credit = await RecordRatingAsync(db, rm.Id, checker.Id, type, kpi.Id, type.Code + "-C", FirstDay, increase);
        Assert.Equal(net, Assert.Single(await ReadProgressAsync(db, target.Id)).Value);
        Assert.Equal((decimal)net, await ScoreActualAsync(db, rm, kpi, period));
        var entries = await db.WorkResultItems.AsNoTracking()
            .Where(item => item.VerifiedWorkResultId == debit || item.VerifiedWorkResultId == credit)
            .OrderBy(item => item.RawValue).Select(item => new { item.RawValue, item.Value }).ToListAsync();
        Assert.Collection(entries,
            item => Assert.Equal(((decimal)decrease, (decimal)decrease), (item.RawValue, item.Value)),
            item => Assert.Equal(((decimal)increase, (decimal)increase), (item.RawValue, item.Value)));

        var result = invalidateIncrease ? credit : debit;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE verified_work_result SET status = 'INVALID', invalidated_at = {Now} WHERE id = {result}");
            var progress = Assert.Single(await ReadProgressAsync(db, target.Id));
            Assert.Equal(remainder, progress.Value);
            Assert.Equal(ActualProgressStatus.Valid, progress.Status);
        }
    }

    // S05–S07, A04–A07, A09: same invalid inputs at the recorder and PostgreSQL boundaries.
    [Theory]
    [InlineData(KpiAggregationType.Sum, KpiValueSource.Count, -1, null, "signed SUM")]
    [InlineData(KpiAggregationType.Sum, KpiValueSource.Amount, -1, null, "signed SUM")]
    [InlineData(KpiAggregationType.Sum, KpiValueSource.Amount, 1, 1, "Only RATIO and AVG")]
    [InlineData(KpiAggregationType.Sum, KpiValueSource.Count, 1, 1, "Only RATIO and AVG")]
    [InlineData(KpiAggregationType.Avg, KpiValueSource.Amount, 1, -1, "ck_actual_progress_denominator")]
    [InlineData(KpiAggregationType.Avg, KpiValueSource.Amount, 1, 0, "ck_actual_progress_denominator")]
    [InlineData(KpiAggregationType.Ratio, KpiValueSource.Amount, 1, null, "requires denominator")]
    [InlineData(KpiAggregationType.Ratio, KpiValueSource.Amount, 1, 0, "requires denominator")]
    public async Task RecorderAndDirectSqlRejectInvalidActuals(
        KpiAggregationType aggregation, string basis, int value, int? denominator, string postgresMessage)
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, _, target) = await SeedAsync(db, "RULE-" + Guid.NewGuid().ToString("N")[..8], aggregation, basis, "unit");
        var (checker, type) = await AddMappingAsync(db, rm, kpi);
        var sqlError = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO actual_progress (target_assignment_id, progress_date, value, denominator, status, updated_at)
            VALUES ({target.Id}, {FirstDay}, {value}, {denominator}, 'VALID', {Now})
            """));
        Assert.Contains(postgresMessage, sqlError.Message);
        await Assert.ThrowsAsync<ValidationException>(() =>
            RecordRatingAsync(db, rm.Id, checker.Id, type, kpi.Id, type.Code, FirstDay, value, denominator));
        Assert.Empty(await ReadProgressAsync(db, target.Id));
    }

    [Theory]
    [InlineData(KpiAggregationType.Avg, 2, 2)]
    [InlineData(KpiAggregationType.Avg, null, 1)]
    [InlineData(KpiAggregationType.Ratio, 2, 2)]
    public async Task ValidDenominatorsAreStored(KpiAggregationType aggregation, int? denominator, int expected)
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, _, target) = await SeedAsync(db, "OBS-" + Guid.NewGuid().ToString("N")[..8],
            aggregation, KpiValueSource.Amount, "unit");
        var (checker, type) = await AddMappingAsync(db, rm, kpi);
        await RecordRatingAsync(db, rm.Id, checker.Id, type, kpi.Id, type.Code, FirstDay, 4m, denominator);
        Assert.Equal((decimal)expected, Assert.Single(await ReadProgressAsync(db, target.Id)).Denominator);
    }

    [Fact]
    public async Task ImportKeepsTheSignOnlyForAnEffectiveSignedProductKpi()
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, _, _) = await SeedAsync(db, "IMPORT-SIGN", KpiAggregationType.Sum, KpiValueSource.Amount, "VND");
        kpi.AllowsNegativeActual = true;
        var (_, type) = await AddMappingAsync(db, rm, kpi);
        type.ProductCode = "DEPOSIT";
        db.WorkTypes.Add(new WorkType
        {
            Code = "OTHER-PRODUCT",
            Name = "Other",
            ProductCode = "OTHER",
            Status = RecordStatus.Active,
            UpdatedAt = Now,
        });
        await db.SaveChangesAsync();

        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Transactions");
        string[][] rows =
        [
            ["transaction_code", "employee_code", "product_code", "transaction_date", "amount", "denominator"],
            ["CASA-SIGNED", rm.EmployeeCode, "DEPOSIT", "2027-01-15", "-30", ""],
            ["CASA-EARLY", rm.EmployeeCode, "DEPOSIT", "2027-01-14", "-30", ""],
            ["OTHER-UNSIGNED", rm.EmployeeCode, "OTHER", "2027-01-15", "-30", ""],
            ["CASA-DENOMINATOR", rm.EmployeeCode, "DEPOSIT", "2027-01-15", "30", "2"],
        ];
        sheet.Cell("A1").InsertData(rows);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        var service = new TransactionImportService(new UnitOfWork(db), new FixedClock(Now), new ClosedXmlSheetReader(),
            Options.Create(new SystemParametersOptions()));

        var batch = await service.ImportAsync("signed.xlsx", stream, rm.Id);

        Assert.Equal(1, batch.ImportedRows);
        Assert.Equal(3, batch.ErrorRows);
        Assert.Equal(-30m, (await db.ImportedTransactions.SingleAsync(t => t.ImportBatchId == batch.Id)).Amount);
    }

    [Fact]
    public async Task AverageCountsLegacyRowsAndHandlesAnEmptyPeriod()
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, period, target) = await SeedAsync(db, "AVG-LEGACY", KpiAggregationType.Avg, KpiValueSource.Amount, "unit");

        // KPI-CALC P3D-08: SERVICE_RATING AVG KPIs score from ratings; legacy AVG readings apply to the other sources.
        kpi.DataSource = KpiDataSource.Transaction;
        Assert.Null(await ScoreActualAsync(db, rm, kpi, period));
        var legacy = Progress(target.Id, FirstDay, 4m);
        var counted = Progress(target.Id, SecondDay, 10m);
        counted.Denominator = 2m;
        db.ActualProgresses.AddRange(legacy, counted);
        await db.SaveChangesAsync();
        Assert.Equal(4.6667m, await ScoreActualAsync(db, rm, kpi, period));
    }

    [Theory]
    [InlineData(EvaluationProfileStatus.Inactive)]
    [InlineData(EvaluationProfileStatus.Draft)]
    [InlineData(EvaluationProfileStatus.PendingApproval)]
    [InlineData(EvaluationProfileStatus.Rejected)]
    [InlineData(EvaluationProfileStatus.Archived)]
    public async Task CalculatorRejectsAProfileWithoutUsableApproval(EvaluationProfileStatus status)
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, period, target) = await SeedAsync(db, "GUARD-" + status,
            KpiAggregationType.Sum, KpiValueSource.Amount, "unit");
        db.ActualProgresses.Add(Progress(target.Id, FirstDay, 25m));
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => ScoreActualAsync(db, rm, kpi, period, status));
    }

    [Fact]
    public async Task SubmissionValidationAcceptsNegativeActualOnlyForTheSignedAmountKpi()
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, _, _) = await SeedAsync(db, "SIGNED-INPUT", KpiAggregationType.Sum, KpiValueSource.Amount, "VND");
        kpi.AllowsNegativeActual = true;
        var (_, type) = await AddMappingAsync(db, rm, kpi);
        var validator = new WorkSubmissionValidator(new UnitOfWork(db), new FixedClock(Now));
        var work = new Work { WorkTypeId = type.Id };
        var request = new CreateWorkSubmissionRequestDto { MetricItems = [new(kpi.Id, -30m, null)] };
        Assert.Empty((await validator.ValidateAsync(work, rm.Id, request)).Errors);

        kpi.AllowsNegativeActual = false;
        await db.SaveChangesAsync();
        Assert.Contains("không được là số âm", Assert.Single((await validator.ValidateAsync(work, rm.Id, request)).Errors));
    }

    // P01–P04, P07–P08: use the real profile workflow against migrated PostgreSQL.
    [Fact]
    public async Task ApprovalAloneStampsTheVersionAndSupersedingPreservesIt()
    {
        await using var scope = fixture.Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (rm, kpi, period, target) = await SeedAsync(db, "PROFILE", KpiAggregationType.Sum, KpiValueSource.Amount, "unit");
        var position = await db.JobPositions.SingleAsync(p => p.Id == rm.JobPositionId);
        kpi.JobPositions.Add(position);
        await db.SaveChangesAsync();
        var service = new EvaluationProfileService(db, NullLogger<EvaluationProfileService>.Instance);
        var nextEffectiveFrom = period.StartDate.AddYears(1);
        var input = new CreateEvaluationProfileDto
        {
            Code = "PROFILE",
            Name = "Profile",
            JobPositionId = position.Id,
            EffectiveFrom = period.StartDate,
            // KPI-CALC CP-D02: use adjacent ranges so both approved versions can be scored in their own periods.
            EffectiveTo = nextEffectiveFrom.AddDays(-1),
            Items = [new() { Name = "Results", WeightPercent = 100, DisplayOrder = 1,
                Children = [new() { KpiDefinitionId = kpi.Id, WeightPercent = 100, DisplayOrder = 1 }] }],
        };
        var payload = JsonSerializer.SerializeToNode(input)!.AsObject();
        payload["ApprovedAt"] = Now.AddYears(-1);
        var posted = payload.Deserialize<CreateEvaluationProfileDto>()!;
        var first = await service.CreateProfileAsync(posted);
        async Task<EvaluationProfile> ReadAsync(Guid id) => await db.EvaluationProfiles.AsNoTracking()
            .Include(p => p.EvaluationProfileItems).ThenInclude(i => i.KpiDefinition)
            .SingleAsync(p => p.Id == id);

        Assert.Null((await ReadAsync(first.Id)).ApprovedAt);
        await service.ChangeStatusAsync(first.Id, new() { Status = "PENDING_APPROVAL" });
        position.Status = RecordStatus.Inactive;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.ApproveProfileAsync(first.Id));
        Assert.Equal(EvaluationProfileStatus.PendingApproval, (await ReadAsync(first.Id)).Status);
        Assert.Null((await ReadAsync(first.Id)).ApprovedAt);
        position.Status = RecordStatus.Active;
        await db.SaveChangesAsync();

        var before = DateTimeOffset.UtcNow.AddMilliseconds(-1);
        await service.ApproveProfileAsync(first.Id);
        var approvedAt = Assert.IsType<DateTimeOffset>((await ReadAsync(first.Id)).ApprovedAt);
        Assert.InRange(approvedAt, before, DateTimeOffset.UtcNow);
        // KPI-CALC P2R-05: an approved version is immutable, its status included; only a newer approved version supersedes it.
        var statusChange = await Assert.ThrowsAsync<ConflictException>(
            () => service.ChangeStatusAsync(first.Id, new() { Status = "INACTIVE" }));
        Assert.Equal(ErrorCodes.EvaluationProfileImmutable, statusChange.ErrorCode);
        Assert.Equal(approvedAt, (await ReadAsync(first.Id)).ApprovedAt);
        await Assert.ThrowsAsync<ConflictException>(() => service.RemoveItemAsync(first.Id, first.Items[0].Id));
        Assert.Equal(approvedAt, (await ReadAsync(first.Id)).ApprovedAt);

        var next = await service.CreateProfileAsync(input with { EffectiveFrom = nextEffectiveFrom, EffectiveTo = null });
        await service.ChangeStatusAsync(next.Id, new() { Status = "PENDING_APPROVAL" });
        await service.ApproveProfileAsync(next.Id);
        var historical = await ReadAsync(first.Id);
        Assert.Equal(EvaluationProfileStatus.Inactive, historical.Status);
        Assert.Equal(approvedAt, historical.ApprovedAt);

        db.ActualProgresses.Add(Progress(target.Id, FirstDay, 25m));
        await db.SaveChangesAsync();
        var calculator = new PerformanceScoreCalculator(db, new PerformanceScoreFormula());
        var scores = await calculator.CalculateAsync(
            [new PerformanceScoreSubject(rm.Id, rm.DepartmentId, historical, new Dictionary<Guid, QualitativeScoreInputDto>())],
            period);
        Assert.Equal(25m, Assert.Single(Assert.Single(scores[rm.Id].Groups).Kpis).ActualValue);
    }

    private static async Task<(Employee Checker, WorkType Type)> AddMappingAsync(AppDbContext db, Employee rm, KpiDefinition kpi)
    {
        var checker = EmployeeFor(kpi.Code + "-CHECK", rm.DepartmentId, rm.JobPositionId);
        var type = new WorkType { Id = Guid.NewGuid(), Code = kpi.Code, Name = kpi.Code, Status = RecordStatus.Active, UpdatedAt = Now };
        db.AddRange(checker, type, new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = type.Id,
            KpiDefinitionId = kpi.Id,
            IsRequired = true,
            EffectiveFrom = FirstDay,
            Multiplier = 1m,
            UpdatedAt = Now,
        });
        await db.SaveChangesAsync();
        return (checker, type);
    }

    private static async Task<(Employee Rm, KpiDefinition Kpi, EvaluationPeriod Period, TargetAssignment Target)> SeedAsync(
        AppDbContext db, string code, KpiAggregationType aggregation, string conversion, string unit)
    {
        var department = new Department
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            Status = RecordStatus.Active,
            LevelType = DepartmentLevelType.Department,
            LastSyncAt = Now,
            UpdatedAt = Now,
        };
        var job = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = code,
            Status = RecordStatus.Active,
            LastSyncAt = Now,
            UpdatedAt = Now,
        };
        var rm = EmployeeFor(code, department.Id, job.Id);
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = code, Name = code, Status = KpiStatus.Active, UpdatedAt = Now };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = code,
            Name = code,
            Unit = unit,
            UpdatedAt = Now,
            AggregationType = aggregation,
            ConversionBasis = conversion,
            Direction = KpiDirection.HigherBetter,
            DataSource = aggregation == KpiAggregationType.Avg ? KpiDataSource.ServiceRating : KpiDataSource.Transaction,
            Status = KpiStatus.Active,
            AllowsNegativeActual = code == "KPI_CASA",
        };
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            PeriodType = PeriodType.Year,
            UpdatedAt = Now,
            StartDate = new DateOnly(2027, 1, 1),
            EndDate = new DateOnly(2027, 12, 31),
            Status = PeriodStatus.Open,
        };
        var target = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = rm.Id,
            EvaluationPeriodId = period.Id,
            Version = 1,
            TargetValue = aggregation == KpiAggregationType.Avg ? 4.6m : 100m,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = period.StartDate,
            AssignedAt = Now,
            ApprovedAt = Now,
            CreatedAt = Now,
            UpdatedAt = Now,
        };
        db.AddRange(department, job, rm, group, kpi, period, target);
        await db.SaveChangesAsync();
        return (rm, kpi, period, target);
    }

    private static async Task<Guid> RecordRatingAsync(
        AppDbContext db, Guid rm, Guid checker, WorkType type, Guid kpi, string code, DateOnly date, decimal stars, decimal? denominator = null)
    {
        var now = At(date);
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = code,
            WorkType = type,
            AssigneeEmployeeId = rm,
            CreatedBy = rm,
            Status = WorkStatus.Done,
            Priority = WorkPriority.Medium,
            AssignedAt = now,
            UpdatedAt = now,
        };
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmitterEmployeeId = rm,
            SubmissionNo = 1,
            Status = SubmissionStatus.Submitted,
            SubmittedAt = now,
            UpdatedAt = now,
            EvidenceDate = DateOnly.FromDateTime(now.UtcDateTime),
        };
        var verification = new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission.Id,
            VerifierEmployeeId = checker,
            RoundNo = 1,
            Decision = VerificationDecision.Approved,
            VerifiedAt = now,
            UpdatedAt = now,
        };
        db.AddRange(work, submission, verification);
        await VerifiedResultRecorder.RecordAsync(db, new FixedClock(now), verification, work, rm,
            [new SubmissionMetricInputDto(kpi, stars, denominator)], submission, now, CancellationToken.None);
        await db.SaveChangesAsync();
        return await db.VerifiedWorkResults.Where(r => r.VerificationId == verification.Id).Select(r => r.Id).SingleAsync();
    }

    private static async Task<decimal?> ScoreActualAsync(
        AppDbContext db, Employee rm, KpiDefinition kpi, EvaluationPeriod period,
        EvaluationProfileStatus profileStatus = EvaluationProfileStatus.Active)
    {
        var root = new EvaluationProfileItem { Id = Guid.NewGuid(), Name = "Results", WeightPercent = 100m };
        var profile = new EvaluationProfile
        {
            Status = profileStatus,
            EffectiveFrom = period.StartDate,
            ApprovedAt = profileStatus == EvaluationProfileStatus.Active ? new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero) : null,
            EvaluationProfileItems =
            [
                root,
                new EvaluationProfileItem
                {
                    Id = Guid.NewGuid(), ParentItemId = root.Id, KpiDefinitionId = kpi.Id, KpiDefinition = kpi, WeightPercent = 100m,
                },
            ],
        };
        var calculator = new PerformanceScoreCalculator(db, new PerformanceScoreFormula());
        var scores = await calculator.CalculateAsync(
            [new PerformanceScoreSubject(rm.Id, rm.DepartmentId, profile, new Dictionary<Guid, QualitativeScoreInputDto>())], period);
        return Assert.Single(Assert.Single(scores[rm.Id].Groups).Kpis).ActualValue;
    }

    private static Task<List<ActualProgress>> ReadProgressAsync(AppDbContext db, Guid target) =>
        db.ActualProgresses.AsNoTracking().Where(row => row.TargetAssignmentId == target)
            .OrderBy(row => row.ProgressDate).ToListAsync();

    private static Employee EmployeeFor(string code, Guid department, Guid job) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code}@example.test",
        DepartmentId = department,
        JobPositionId = job,
        Status = EmployeeStatus.Active,
        LastSyncAt = Now,
        UpdatedAt = Now,
    };

    private static ActualProgress Progress(Guid target, DateOnly date, decimal value) => new()
    {
        Id = Guid.NewGuid(),
        TargetAssignmentId = target,
        ProgressDate = date,
        Value = value,
        Status = ActualProgressStatus.Valid,
        UpdatedAt = At(date),
    };

    private static DateTimeOffset At(DateOnly date) => new(date.ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

public sealed class KpiCalcPendingPostgresFixture : IAsyncLifetime
{
    private readonly string _database = $"g54_kpi_pending_{Guid.NewGuid():N}";
    private string? _admin;
    private bool _created;

    public ServiceProvider Provider { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Assert.False(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TestPostgres.ConnectionVariable)),
            $"Set {TestPostgres.ConnectionVariable} to the dedicated PostgreSQL test connection.");
        _admin = TestPostgres.AdminConnectionString!;
        await ExecuteAdminAsync($"CREATE DATABASE \"{_database}\"");
        _created = true;

        var services = new ServiceCollection();
        services.AddFixtureDataAccess(new NpgsqlConnectionStringBuilder(_admin) { Database = _database, Pooling = false }.ConnectionString);
        services.AddSingleton(TimeProvider.System);
        Provider = services.BuildServiceProvider();
        await using var scope = Provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (Provider is not null)
        {
            await Provider.DisposeAsync();
        }

        if (_created)
        {
            await ExecuteAdminAsync($"DROP DATABASE \"{_database}\" WITH (FORCE)");
        }
    }

    private async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
