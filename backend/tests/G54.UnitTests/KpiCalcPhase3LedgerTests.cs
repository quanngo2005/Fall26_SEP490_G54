using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Submission;
using G54.BLL.Dtos.Verification;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcPhase3LedgerTests
{
    internal const decimal Million = 1_000_000m;
    internal static readonly DateOnly Day = new(2026, 12, 29);
    private static readonly DateOnly January = new(2027, 1, 10);
    private static readonly TimeProvider Clock = new BusinessClockTimeProvider(new(2027, 1, 5));

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    // KPI-CALC F2: both channels share an employee and a monthly target, with a separate target after New Year.
    internal static async Task<(Work Manual, Work Import)> SeedAsync(AppDbContext db, bool credit = false, bool approved = true)
    {
        var now = DateTimeOffset.UtcNow;
        var branch = new Department
        {
            Id = Guid.NewGuid(),
            Code = "B",
            Name = "B",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D",
            Name = "D",
            LevelType = DepartmentLevelType.Department,
            ParentDepartmentId = branch.Id,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var job = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "P",
            Title = "P",
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        db.AddRange(branch, dept, job);
        await db.SaveChangesAsync();

        Employee Person(string code) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code}@x.test",
            DepartmentId = dept.Id,
            JobPositionId = job.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var owner = Person("maker");
        var checker = Person("checker");
        var group = new KpiGroup
        {
            Id = Guid.NewGuid(),
            Code = "G",
            Name = "G",
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        db.AddRange(owner, checker, group);
        await db.SaveChangesAsync();
        db.Accounts.Add(new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = checker.Id,
            Username = checker.EmployeeCode,
            PasswordHash = "h",
            LastSyncAt = now,
            UpdatedAt = now,
        });
        var type = new WorkType
        {
            Id = Guid.NewGuid(),
            Code = "WT",
            Name = "WT",
            ProductCode = "TX",
            Status = RecordStatus.Active,
            UpdatedAt = now,
        };
        var code = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            KpiGroupId = group.Id,
            Code = code,
            Name = code,
            Unit = "VND",
            DataSource = KpiDataSource.Transaction,
            AggregationType = KpiAggregationType.Sum,
            ConversionBasis = KpiValueSource.Amount,
            UnitSize = Million,
            RequiresCreditApproval = credit,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = now,
        };
        db.AddRange(type, kpi);
        await db.SaveChangesAsync();
        db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = type.Id,
            KpiDefinitionId = kpi.Id,
            IsRequired = true,
            Multiplier = 1m,
            EffectiveFrom = new(2026, 1, 1),
            UpdatedAt = now,
        });

        foreach (var date in new[] { Day, January })
        {
            var start = new DateOnly(date.Year, date.Month, 1);
            var quarterStart = start.AddMonths(-((start.Month - 1) % 3));
            EvaluationPeriod Period(PeriodType kind, Guid? parent, DateOnly first, int months) => new()
            {
                Id = Guid.NewGuid(),
                Code = $"{kind}-{date.Year}",
                Name = $"{kind}-{date.Year}",
                PeriodType = kind,
                ParentPeriodId = parent,
                StartDate = first,
                EndDate = first.AddMonths(months).AddDays(-1),
                Status = PeriodStatus.Open,
                UpdatedAt = now,
            };
            var year = Period(PeriodType.Year, null, new(date.Year, 1, 1), 12);
            var quarter = Period(PeriodType.Quarter, year.Id, quarterStart, 3);
            var month = Period(PeriodType.Month, quarter.Id, start, 1);
            db.AddRange(year, quarter, month);
            await db.SaveChangesAsync();
            db.TargetAssignments.Add(new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = kpi.Id,
                EmployeeId = owner.Id,
                EvaluationPeriodId = month.Id,
                Version = 1,
                TargetValue = 3000 * Million,
                EffectiveFrom = start,
                Status = TargetAssignmentStatus.Active,
                AssignedAt = now,
                ApprovedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        Work NewWork(string key) => new()
        {
            Id = Guid.NewGuid(),
            Code = key,
            Title = key,
            WorkTypeId = type.Id,
            AssigneeEmployeeId = owner.Id,
            CreatedBy = owner.Id,
            Status = WorkStatus.InProgress,
            Priority = WorkPriority.Medium,
            UpdatedAt = now,
        };
        var manual = NewWork("W1");
        var import = NewWork("W2");
        db.Works.AddRange(manual, import);
        if (credit && approved)
        {
            db.CreditApprovals.Add(new CreditApproval
            {
                Id = Guid.NewGuid(),
                WorkId = import.Id,
                DossierCode = "X10",
                ApprovedLimit = 3000 * Million,
                ApprovedOn = Day.AddDays(-1),
                ConfirmationSource = "T04",
                CreatedBy = checker.Id,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return (manual, import);
    }

    internal static async Task<Guid> SubmitAsync(
        AppDbContext db, Work work, DateOnly? date, string? code = null, decimal amount = 800 * Million)
    {
        var uow = new UnitOfWork(db);
        var storage = new StorageService(new ConfigurationBuilder().Build(), NullLogger<StorageService>.Instance);
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var service = new ResultSubmissionService(uow, storage, new WorkSubmissionValidator(uow, Clock),
            new EventBus(cache, NullLogger<EventBus>.Instance), NullLogger<ResultSubmissionService>.Instance,
            Clock, new FakePermissionService(null));
        var kpiId = await db.KpiDefinitions.Select(k => k.Id).SingleAsync();
        var result = await service.CreateSubmissionAsync(work.Id, work.AssigneeEmployeeId, new CreateWorkSubmissionRequestDto
        {
            EvidenceDate = date,
            TransactionCode = code,
            TransactionAmount = code is null ? null : amount,
            MetricItems = [new(kpiId, amount, null)],
        });
        return result.SubmissionId;
    }

    internal static async Task ApproveAsync(AppDbContext db, Guid submissionId)
    {
        var permissions = new FakePermissionService(null, new UserPermissionDto("verification", "decide", "All"));
        var service = new VerificationService(db, NullLogger<VerificationService>.Instance, Clock, permissions);
        var accountId = await db.Accounts.Select(a => a.Id).SingleAsync();
        await service.SubmitDecisionAsync(submissionId, accountId, new SubmitVerificationDecisionDto { Decision = "APPROVED" });
    }

    internal static async Task ImportAsync(AppDbContext db, Work work, string code, decimal amount, DateOnly date)
    {
        db.ImportedTransactions.Add(new ImportedTransaction
        {
            Id = Guid.NewGuid(),
            TransactionCode = code,
            EmployeeId = work.AssigneeEmployeeId,
            ProductCode = "TX",
            TransactionDate = date,
            Amount = amount,
            ImportBatch = new ImportBatch
            {
                Id = Guid.NewGuid(),
                FileName = "tx.xlsx",
                ImportedBy = work.AssigneeEmployeeId,
                ImportedAt = DateTimeOffset.UtcNow,
                TotalRows = 1,
                ImportedRows = 1,
            },
        });
        await db.SaveChangesAsync();
    }

    internal static Task<WorkTransactionsDto> AddAsync(AppDbContext db, Work work, string code) =>
        new WorkTransactionService(db, new BusinessClockTimeProvider(January))
            .AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto([code]));

    private static async Task<WorkTransactionDto> ReconcileAsync(
        AppDbContext db, Work work, string code, decimal amount, DateOnly date)
    {
        await ImportAsync(db, work, code, amount, date);
        db.ChangeTracker.Clear();
        var result = await AddAsync(db, work, code);
        return Assert.Single(result.Items, i => i.TransactionCode == code);
    }

    // KPI-CALC F2: submission can omit the date, but approval must have it before writing Actual.
    [Fact]
    public async Task P3R01_T01_ApprovalWithoutEvidenceDateIs409AndWritesNothing()
    {
        await using var db = CreateDb();
        var (manual, _) = await SeedAsync(db);
        var id = await SubmitAsync(db, manual, null, "GN001");

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => ApproveAsync(db, id));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal("EVIDENCE_DATE_REQUIRED", error.ErrorCode);
        db.ChangeTracker.Clear();
        Assert.Equal(SubmissionStatus.Submitted, (await db.ResultSubmissions.SingleAsync()).Status);
        Assert.Equal(WorkStatus.Submitted, (await db.Works.SingleAsync(w => w.Id == manual.Id)).Status);
        Assert.Empty(db.Verifications);
        Assert.Empty(db.VerifiedWorkResults);
        Assert.Empty(db.TransactionEvents);
        Assert.Empty(db.WorkResultItems);
        Assert.Empty(db.ActualProgresses);
    }

    [Fact]
    public async Task P3R01_T02_SubmissionWithoutEvidenceDateCanBeSaved()
    {
        await using var db = CreateDb();
        var (manual, _) = await SeedAsync(db);
        var id = await SubmitAsync(db, manual, null);

        var saved = await db.ResultSubmissions.AsNoTracking().SingleAsync();
        Assert.Equal(id, saved.Id);
        Assert.Null(saved.EvidenceDate);
        Assert.Equal(SubmissionStatus.Submitted, saved.Status);
    }

    [Fact]
    public async Task P3R01_T03_ActualUsesEvidenceDateNotApprovalDate()
    {
        await using var db = CreateDb();
        var (manual, _) = await SeedAsync(db);
        await ApproveAsync(db, await SubmitAsync(db, manual, Day));

        var progress = await db.ActualProgresses.Include(p => p.TargetAssignment).ThenInclude(t => t.EvaluationPeriod).SingleAsync();
        Assert.Equal(Day, progress.ProgressDate);
        Assert.Equal(2026, progress.TargetAssignment.EvaluationPeriod.StartDate.Year);
        Assert.Equal(800 * Million, progress.Value);
    }

    [Fact]
    public async Task P3R01_T04_FutureEvidenceDateRejectedOnSubmit()
    {
        await using var db = CreateDb();
        var (manual, _) = await SeedAsync(db);
        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => SubmitAsync(db, manual, new(2027, 1, 6)));

        Assert.Equal("EVIDENCE_DATE_IN_FUTURE", error.ErrorCode);
        Assert.Empty(db.ResultSubmissions);
    }

    // KPI-CALC F4: normalized transaction identity spans both channels, including conflicting amounts.
    [Fact]
    public async Task P3D04_T01_ManualThenImportSameCodeSameDataCountsOnce()
    {
        await using var db = CreateDb();
        var (manual, import) = await SeedAsync(db);
        await ApproveAsync(db, await SubmitAsync(db, manual, Day, " gn001 "));
        Assert.Equal(800 * Million, Assert.Single(db.ActualProgresses).Value);

        var item = await ReconcileAsync(db, import, "GN001", 800 * Million, Day);

        Assert.Equal("NOT_MATCHED", item.Status);
        Assert.Equal("TRANSACTION_ALREADY_RECORDED", item.Reason);
        Assert.Equal("MANUAL", Assert.Single(db.TransactionEvents).FirstChannel);
        Assert.Single(db.WorkResultItems);
        Assert.Empty(db.TransactionConflicts);
        Assert.Equal(800 * Million, Assert.Single(db.ActualProgresses).Value);
    }

    [Fact]
    public async Task P3D04_T02_ImportThenManualSameCodeCountsOnce()
    {
        await using var db = CreateDb();
        var (manual, import) = await SeedAsync(db);
        Assert.Equal("MATCHED", (await ReconcileAsync(db, import, "GN001", 800 * Million, Day)).Status);
        var original = Assert.Single(db.WorkResultItems).Id;
        db.ChangeTracker.Clear();

        await ApproveAsync(db, await SubmitAsync(db, manual, Day, "gn001"));

        Assert.Equal(SubmissionStatus.Approved, Assert.Single(db.ResultSubmissions).Status);
        Assert.Equal(original, Assert.Single(db.WorkResultItems).Id);
        Assert.Equal("IMPORT", Assert.Single(db.TransactionEvents).FirstChannel);
        Assert.Empty(db.TransactionConflicts);
        Assert.Equal(800 * Million, Assert.Single(db.ActualProgresses).Value);
    }

    [Fact]
    public async Task P3D05_T01_GN001Manual800Import850KeepsOriginalAndOpensConflict()
    {
        await using var db = CreateDb();
        var (manual, import) = await SeedAsync(db);
        await ApproveAsync(db, await SubmitAsync(db, manual, Day, "GN001"));

        var item = await ReconcileAsync(db, import, "GN001", 850 * Million, Day);

        Assert.Equal("NOT_MATCHED", item.Status);
        Assert.Equal("TRANSACTION_CONFLICT", item.Reason);
        var conflict = Assert.Single(db.TransactionConflicts);
        Assert.Equal("OPEN", conflict.Status);
        Assert.Equal("GN001", conflict.TransactionCode);
        Assert.Equal(850 * Million, conflict.IncomingAmount);
        Assert.Equal(800 * Million, conflict.RecordedAmount);
        Assert.Equal(800 * Million, Assert.Single(db.TransactionEvents).Amount);
        Assert.Equal(800 * Million, Assert.Single(db.ActualProgresses).Value);
        Assert.Single(db.WorkResultItems);
    }

    // KPI-CALC F1: later disbursements share one limit across business years.
    [Fact]
    public async Task P3D01_T01_DoneCreditWorkTakesSecondTrancheAndStaysDone()
    {
        await using var db = CreateDb();
        var (_, work) = await SeedAsync(db, credit: true);
        Assert.Equal("MATCHED", (await ReconcileAsync(db, work, "GN001", 1000 * Million, Day)).Status);
        Assert.Equal(WorkStatus.Done, (await db.Works.FindAsync(work.Id))!.Status);

        Assert.Equal("MATCHED", (await ReconcileAsync(db, work, "GN002", 800 * Million, January)).Status);

        db.ChangeTracker.Clear();
        Assert.Equal(WorkStatus.Done, (await db.Works.FindAsync(work.Id))!.Status);
        var codes = await db.WorkTransactions.Include(t => t.ImportedTransaction).ToListAsync();
        Assert.Collection(codes,
            first => Assert.Equal("MATCHED", first.Status),
            second => Assert.Equal("MATCHED", second.Status));
        Assert.Equal(1200 * Million, Assert.Single(db.CreditApprovals).ApprovedLimit - codes.Sum(t => t.ImportedTransaction!.Amount));
        var actual = await db.ActualProgresses.Include(p => p.TargetAssignment).ThenInclude(t => t.EvaluationPeriod)
            .ToDictionaryAsync(p => p.TargetAssignment.EvaluationPeriod.StartDate.Year);
        Assert.Equal(Day, actual[2026].ProgressDate);
        Assert.Equal(1000 * Million, actual[2026].Value);
        Assert.Equal(January, actual[2027].ProgressDate);
        Assert.Equal(800 * Million, actual[2027].Value);
    }

    [Fact]
    public async Task AD02_1_FourthTrancheOverLimitIsRejected()
    {
        await using var db = CreateDb();
        var (_, work) = await SeedAsync(db, credit: true);
        Assert.Equal("MATCHED", (await ReconcileAsync(db, work, "GN001", 1000 * Million, Day)).Status);
        Assert.Equal("MATCHED", (await ReconcileAsync(db, work, "GN002", 800 * Million, January)).Status);
        Assert.Equal("MATCHED", (await ReconcileAsync(db, work, "GN003", 1200 * Million, January)).Status);

        var item = await ReconcileAsync(db, work, "GN004", 200 * Million, January);

        Assert.Equal("IN_REVIEW", item.Status);
        Assert.Equal("CREDIT_LIMIT_EXCEEDED", item.Reason);
        Assert.Equal(WorkStatus.Done, (await db.Works.FindAsync(work.Id))!.Status);
        Assert.Equal(3000 * Million, await db.ActualProgresses.SumAsync(p => p.Value));
        Assert.Equal(3, await db.TransactionEvents.CountAsync());
    }

    [Fact]
    public async Task AD02_2_ClosedDossierTakesNoMoreTranches()
    {
        await using var db = CreateDb();
        var (_, work) = await SeedAsync(db, credit: true);
        Assert.Equal("MATCHED", (await ReconcileAsync(db, work, "GN001", 1800 * Million, Day)).Status);
        var approval = await db.CreditApprovals.SingleAsync();
        approval.Status = CreditApprovalStatus.Closed;
        approval.ClosedOn = Day.AddDays(1);
        await db.SaveChangesAsync();

        var item = await ReconcileAsync(db, work, "GN002", 800 * Million, January);

        Assert.Equal("IN_REVIEW", item.Status);
        Assert.Equal("CREDIT_DOSSIER_CLOSED", item.Reason);
        Assert.Equal(1800 * Million, Assert.Single(db.ActualProgresses).Value);
        Assert.Single(db.TransactionEvents);
    }

    [Fact]
    public async Task AD02_4_NoApprovalMeansNoActualAndAReason()
    {
        await using var db = CreateDb();
        var (_, work) = await SeedAsync(db, credit: true, approved: false);
        var item = await ReconcileAsync(db, work, "GN001", 800 * Million, Day);

        Assert.Equal("IN_REVIEW", item.Status);
        Assert.Equal("CREDIT_APPROVAL_MISSING", item.Reason);
        Assert.Empty(db.ActualProgresses);
        Assert.Empty(db.TransactionEvents);
        Assert.Empty(db.WorkResultItems);
    }

    [Fact]
    public async Task P3D01_T02_NonCreditDoneWorkStillRejectsNewCodes()
    {
        await using var db = CreateDb();
        var (_, work) = await SeedAsync(db);
        Assert.Equal("MATCHED", (await ReconcileAsync(db, work, "GN001", 800 * Million, Day)).Status);
        Assert.Equal(WorkStatus.Done, (await db.Works.FindAsync(work.Id))!.Status);

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => AddAsync(db, work, "GN002"));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal("WORK_INVALID_STATE", error.ErrorCode);
        Assert.Single(db.WorkTransactions);
    }
}
