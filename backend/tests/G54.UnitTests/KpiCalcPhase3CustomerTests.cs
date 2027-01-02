using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Dtos.CustomerCifEvent;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcPhase3CustomerTests
{
    private static readonly DateOnly Opening = new(2026, 12, 28);
    private static readonly DateOnly January = new(2027, 1, 5);

    private static AppDbContext CreateDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);

    // KPI-CALC P3D-07: exercise the real spreadsheet reader and commit transaction.
    internal static async Task<(Guid First, Guid Second)> CampaignsAsync(AppDbContext db)
    {
        var objective = new BusinessObjective
        {
            Id = Guid.NewGuid(),
            Code = "OBJ",
            Name = "Mục tiêu",
            StartDate = Opening,
            EndDate = January,
            Status = BusinessObjectiveStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        BusinessCampaign Campaign(string code) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            StartDate = Opening,
            EndDate = January,
            BusinessObjective = objective,
            Status = BusinessCampaignStatus.Running,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var first = Campaign("CA1");
        var second = Campaign("CA2");
        db.AddRange(first, second);
        await db.SaveChangesAsync();
        return (first.Id, second.Id);
    }

    private static CampaignCustomerImportService Importer(AppDbContext db) =>
        new(new UnitOfWork(db), db, new ClosedXmlSheetReader(), Options.Create(new SystemParametersOptions()), CampaignTestAccess.All(db));

    private static MemoryStream Sheet(string cif, string name)
    {
        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add("Data");
        sheet.Cell(1, 1).Value = "Customer CIF*";
        sheet.Cell(1, 2).Value = "Tên khách hàng*";
        sheet.Cell(1, 3).Value = "Số điện thoại";
        sheet.Cell(1, 4).Value = "Ghi chú";
        sheet.Cell(2, 1).Value = cif;
        sheet.Cell(2, 2).Value = name;
        var file = new MemoryStream();
        book.SaveAs(file);
        file.Position = 0;
        return file;
    }

    internal static async Task CommitAsync(AppDbContext db, Guid campaign, string cif = "abc", string name = "An")
    {
        using var file = Sheet(cif, name);
        await Importer(db).CommitAsync(campaign, file, Guid.NewGuid(), default);
    }

    [Fact]
    public async Task CA_T01_SameCifTwoCampaignsOneCustomerTwoLeads()
    {
        await using var db = CreateDb();
        var (first, second) = await CampaignsAsync(db);
        await CommitAsync(db, first, " abc ");
        using var file = Sheet("ABC", "Bình");
        var preview = await Importer(db).PreviewAsync(second, "data.xlsx", file, Guid.NewGuid(), default);
        Assert.Equal("CREATE", Assert.Single(preview.Rows).Action);
        Assert.Single(db.CampaignCustomers);
        await CommitAsync(db, second, "ABC");
        var customer = Assert.Single(db.Customers);
        Assert.Equal("ABC", customer.Cif);
        Assert.Equal(2, await db.CampaignCustomers.CountAsync(c => c.CustomerId == customer.Id));
    }

    [Fact]
    public async Task CA_T02_SameCampaignNoDuplicateLead()
    {
        await using var db = CreateDb();
        var (first, _) = await CampaignsAsync(db);
        await CommitAsync(db, first);
        var id = Assert.Single(db.CampaignCustomers).Id;
        await CommitAsync(db, first, "ABC", "Bình");
        var lead = Assert.Single(db.CampaignCustomers);
        Assert.Equal(id, lead.Id);
        Assert.Equal("Bình", lead.CustomerName);
        Assert.Equal(Assert.Single(db.Customers).Id, lead.CustomerId);
    }

    [Fact]
    public async Task CA_T03_ImportCreatesPendingCustomerAndNoNewCust()
    {
        await using var db = CreateDb();
        var (first, _) = await CampaignsAsync(db);
        using var file = Sheet("abc", "An");
        await Importer(db).PreviewAsync(first, "data.xlsx", file, Guid.NewGuid(), default);
        Assert.Empty(db.Customers);
        await CommitAsync(db, first);
        var customer = Assert.Single(db.Customers);
        Assert.Equal(CustomerEventStatus.Pending, customer.EventStatus);
        Assert.Null(customer.CifOpenedOn);
        Assert.Null(customer.CreditedEmployeeId);
        Assert.Empty(db.CustomerKpiCredits);
        Assert.Empty(db.ActualProgresses);
    }

    [Fact]
    public async Task CA_T04_DifferentNameKeepsCanonicalName()
    {
        await using var db = CreateDb();
        var (first, second) = await CampaignsAsync(db);
        await CommitAsync(db, first);
        await CommitAsync(db, second, "ABC", "Bình");
        db.ChangeTracker.Clear();
        Assert.Equal("An", Assert.Single(db.Customers).FullName);
        Assert.Equal("Bình", (await db.CampaignCustomers.SingleAsync(c => c.BusinessCampaignId == second)).CustomerName);
    }

    [Fact]
    public async Task CA_T05_LeadingZerosKept()
    {
        await using var db = CreateDb();
        var (first, _) = await CampaignsAsync(db);
        await CommitAsync(db, first, "00123");
        await CommitAsync(db, first, "123");
        Assert.Equal(["00123", "123"], await db.Customers.OrderBy(c => c.Cif).Select(c => c.Cif!).ToArrayAsync());
    }

    [Fact]
    public async Task CA_T06_DeleteCampaignKeepsCustomer()
    {
        await using var db = CreateDb();
        var (first, _) = await CampaignsAsync(db);
        await CommitAsync(db, first);
        var id = Assert.Single(db.CampaignCustomers).CustomerId;
        db.BusinessCampaigns.Remove(await db.BusinessCampaigns.SingleAsync(c => c.Id == first));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Empty(db.CampaignCustomers);
        Assert.Equal(id, Assert.Single(db.Customers).Id);
    }

    // KPI-CALC P3D-06: use the existing ledger fixture with a count KPI and a separate event-only KPI.
    internal static async Task<(RecordCifOpeningRequestDto Request, Guid Actor, Work Work)> SetupAsync(AppDbContext db)
    {
        var (_, work) = await KpiCalcPhase3LedgerTests.SeedAsync(db);
        var employee = await db.Employees.SingleAsync(e => e.Id == work.AssigneeEmployeeId);
        db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            DepartmentId = employee.DepartmentId,
            EffectiveFrom = Opening,
            CreatedAt = DateTimeOffset.UtcNow,
        });
        var account = await db.KpiDefinitions.SingleAsync();
        account.ConversionBasis = KpiValueSource.Count;
        account.UnitSize = 1m;
        var code = Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            KpiGroupId = account.KpiGroupId,
            Unit = "KH",
            DataSource = KpiDataSource.Transaction,
            AggregationType = KpiAggregationType.Sum,
            CreditedFromCifEvent = true,
            Direction = KpiDirection.HigherBetter,
            Status = KpiStatus.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.KpiDefinitions.Add(kpi);
        await db.SaveChangesAsync();
        db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkTypeId = work.WorkTypeId!.Value,
            KpiDefinitionId = kpi.Id,
            IsRequired = true,
            EffectiveFrom = Opening,
            Multiplier = 1m,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        foreach (var target in await db.TargetAssignments.AsNoTracking().ToListAsync())
        {
            target.Id = Guid.NewGuid();
            target.KpiDefinitionId = kpi.Id;
            target.TargetValue = 10m;
            db.TargetAssignments.Add(target);
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var actor = await db.Accounts.Select(a => a.Id).SingleAsync();
        return (new(" 00abc ", "An", Opening, employee.Id, "CORE", "OPEN-1"), actor, work);
    }

    internal static Task<CustomerCifEventResultDto> RecordAsync(AppDbContext db, RecordCifOpeningRequestDto request, Guid actor)
    {
        var grants = new FakePermissionService(null, new UserPermissionDto("verification", "decide", "Dept"));
        return new CustomerKpiCreditService(db, new BusinessClockTimeProvider(January), grants)
            .RecordCifOpeningAsync(request, actor, default);
    }

    private static async Task OpenAccountAsync(AppDbContext db, Work work, string code, DateOnly date)
    {
        await KpiCalcPhase3LedgerTests.ImportAsync(db, work, code, 100m, date);
        (await db.ImportedTransactions.SingleAsync(t => t.TransactionCode == code)).CustomerCode = "00ABC";
        await db.SaveChangesAsync();
        await KpiCalcPhase3LedgerTests.AddAsync(db, work, code);
    }

    [Fact]
    public async Task P3D06_T01_NewCifTwoAccountsGivesNewCustOne()
    {
        await using var db = CreateDb();
        var (request, actor, work) = await SetupAsync(db);
        await RecordAsync(db, request, actor);
        await OpenAccountAsync(db, work, "ACC001", Opening);
        var second = await db.Works.SingleAsync(w => w.Id != work.Id);
        await OpenAccountAsync(db, second, "ACC002", Opening);
        var values = await db.ActualProgresses.Select(p => new { p.TargetAssignment.KpiDefinition.CreditedFromCifEvent, p.Value })
            .ToDictionaryAsync(p => p.CreditedFromCifEvent, p => p.Value);
        Assert.Equal(1m, values[true]);
        Assert.Equal(2m, values[false]);
        Assert.Equal(2, await db.WorkResultItems.CountAsync());
        Assert.Single(db.CustomerKpiCredits);
    }

    [Fact]
    public async Task P3D06_T02_OldCifReopenOrRmChangeNoSecondNewCust()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        await RecordAsync(db, request, actor);
        var other = await db.Employees.SingleAsync(e => e.Id != request.CreditedEmployeeId);
        await Assert.ThrowsAsync<ConflictException>(() => RecordAsync(db, request with { CreationEventReference = "REOPEN" }, actor));
        await Assert.ThrowsAsync<ConflictException>(() => RecordAsync(db, request with { CreditedEmployeeId = other.Id }, actor));
        Assert.Equal(request.CreditedEmployeeId, Assert.Single(db.CustomerKpiCredits).EmployeeId);
        Assert.Equal(1m, Assert.Single(db.ActualProgresses).Value);
    }

    [Fact]
    public async Task P3D06_T03_Cif28Dec2026Account05Jan2027SplitsYears()
    {
        await using var db = CreateDb();
        var (request, actor, work) = await SetupAsync(db);
        await RecordAsync(db, request, actor);
        await OpenAccountAsync(db, work, "ACC003", January);
        var dates = await db.ActualProgresses.Include(p => p.TargetAssignment).ThenInclude(t => t.EvaluationPeriod)
            .Include(p => p.TargetAssignment).ThenInclude(t => t.KpiDefinition)
            .ToDictionaryAsync(p => p.TargetAssignment.KpiDefinition.CreditedFromCifEvent);
        Assert.Equal(Opening, dates[true].ProgressDate);
        Assert.Equal(2026, dates[true].TargetAssignment.EvaluationPeriod.StartDate.Year);
        Assert.Equal(January, dates[false].ProgressDate);
        Assert.Equal(2027, dates[false].TargetAssignment.EvaluationPeriod.StartDate.Year);
    }

    [Fact]
    public async Task P3D06_T04_CifEventWithoutWorkIsCredited()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        db.Works.RemoveRange(db.Works);
        await db.SaveChangesAsync();
        var result = await RecordAsync(db, request, actor);
        Assert.Equal("RECORDED", result.Status);
        Assert.Equal("00ABC", Assert.Single(db.Customers).Cif);
        Assert.Equal(Assert.Single(db.ActualProgresses).Id, Assert.Single(db.CustomerKpiCredits).ActualProgressId);
        Assert.Empty(db.Works);
        Assert.Empty(db.Verifications);
        Assert.Empty(db.WorkTransactions);
    }

    [Fact]
    public async Task P3R05_T01_MissingTargetKeepsPendingAndNoCredit()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        db.TargetAssignments.RemoveRange(db.TargetAssignments);
        await db.SaveChangesAsync();
        var result = await RecordAsync(db, request, actor);
        Assert.Equal("PENDING_RECONCILIATION", result.Status);
        Assert.Equal(ErrorCodes.KpiTargetNotAssigned, result.Reason);
        Assert.Equal(CustomerEventStatus.Verified, Assert.Single(db.Customers).EventStatus);
        Assert.Empty(db.CustomerKpiCredits);
        Assert.Empty(db.ActualProgresses);
    }

    [Fact]
    public async Task P3D06_T05_RetrySameEventCreditsOnce()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        var first = await RecordAsync(db, request, actor);
        db.ChangeTracker.Clear();
        Assert.Equal(first, await RecordAsync(db, request with { Cif = "00ABC" }, actor));
        Assert.Equal(Assert.Single(db.CustomerKpiCredits).Id, first.CreditId);
        Assert.Equal(1m, Assert.Single(db.ActualProgresses).Value);
    }

    [Fact]
    public async Task LockedPeriodDefersUntilRetry()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        var year = await db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Year && p.StartDate.Year == Opening.Year);
        year.Status = PeriodStatus.Locked;
        await db.SaveChangesAsync();
        Assert.Equal(ErrorCodes.PeriodLocked, (await RecordAsync(db, request, actor)).Reason);
        Assert.Empty(db.ActualProgresses);
        Assert.Empty(db.CustomerKpiCredits);
        year.Status = PeriodStatus.Open;
        await db.SaveChangesAsync();
        Assert.Equal("RECORDED", (await RecordAsync(db, request, actor)).Status);
    }

    [Fact]
    public async Task OnlyCifMappingDoesNotCreditManualOrImportedWork()
    {
        await using var db = CreateDb();
        var (manual, import) = await KpiCalcPhase3LedgerTests.SeedAsync(db);
        (await db.KpiDefinitions.SingleAsync()).CreditedFromCifEvent = true;
        await db.SaveChangesAsync();
        var submission = await KpiCalcPhase3LedgerTests.SubmitAsync(db, manual, Opening);
        await KpiCalcPhase3LedgerTests.ApproveAsync(db, submission);
        await OpenAccountAsync(db, import, "ACC004", Opening);
        Assert.Empty(db.WorkResultItems);
        Assert.Empty(db.ActualProgresses);
        Assert.Empty(db.CustomerKpiCredits);
    }

    [Fact]
    public async Task MissingHistoryKeepsVerifiedEvidenceOnly()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        db.EmployeeDepartmentHistories.RemoveRange(db.EmployeeDepartmentHistories);
        await db.SaveChangesAsync();
        var result = await RecordAsync(db, request, actor);
        Assert.Equal("MISSING_DEPARTMENT_HISTORY", result.Reason);
        Assert.Equal(CustomerEventStatus.Verified, Assert.Single(db.Customers).EventStatus);
        Assert.Empty(db.ActualProgresses);
        Assert.Empty(db.CustomerKpiCredits);
    }

    [Fact]
    public async Task DepartmentManagerCannotCreditOutsideOpeningDepartment()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        var branch = await db.Departments.SingleAsync(d => d.LevelType == DepartmentLevelType.Branch);
        (await db.EmployeeDepartmentHistories.SingleAsync()).DepartmentId = branch.Id;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => RecordAsync(db, request, actor));
        Assert.Empty(db.Customers);
        Assert.Empty(db.ActualProgresses);
    }

    [Fact]
    public async Task FutureOpeningRejectedBeforeCreatingCustomer()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        await Assert.ThrowsAsync<ValidationException>(() => RecordAsync(db, request with { CifOpenedOn = January.AddDays(1) }, actor));
        Assert.Empty(db.Customers);
    }

    private static CustomerKpiCreditService CreditService(AppDbContext db) =>
        new(db, new BusinessClockTimeProvider(January),
            new FakePermissionService(null, new UserPermissionDto("verification", "decide", "Dept")));

    private static async Task<decimal> SumAsync(AppDbContext db, bool fromCifEvent) =>
        await db.ActualProgresses.Where(p => p.TargetAssignment.KpiDefinition.CreditedFromCifEvent == fromCifEvent)
            .SumAsync(p => p.Value);

    // CT05 / CA-06: a really different name keeps the canonical name, imports the row and warns in preview and commit.
    [Fact]
    public async Task CT05_T01_RealNameConflictWarnsAndKeepsCanonicalName()
    {
        await using var db = CreateDb();
        var (first, second) = await CampaignsAsync(db);
        await CommitAsync(db, first, "ABC", "Nguyễn An");
        using var previewFile = Sheet("ABC", "Trần Bình");
        var row = Assert.Single((await Importer(db).PreviewAsync(second, "data.xlsx", previewFile, Guid.NewGuid(), default)).Rows);
        Assert.Equal("CREATE", row.Action);
        Assert.Equal(ErrorCodes.CustomerNameMismatch, Assert.Single(row.Warnings!).Code);

        using var commitFile = Sheet("ABC", "Trần Bình");
        var result = await Importer(db).CommitAsync(second, commitFile, Guid.NewGuid(), default);
        Assert.Equal(1, result.Created);
        var warned = Assert.Single(result.Warnings!);
        Assert.Equal(2, warned.RowNumber);
        Assert.Equal(ErrorCodes.CustomerNameMismatch, Assert.Single(warned.Warnings).Code);
        db.ChangeTracker.Clear();
        Assert.Equal("Nguyễn An", Assert.Single(db.Customers).FullName);
        Assert.Equal("Trần Bình", (await db.CampaignCustomers.SingleAsync(c => c.BusinessCampaignId == second)).CustomerName);
    }

    // CT05: spacing, letter case and Unicode composition are not a real conflict.
    [Fact]
    public async Task CT05_T02_SpacingCaseOrCompositionIsNotAConflict()
    {
        await using var db = CreateDb();
        var (first, second) = await CampaignsAsync(db);
        await CommitAsync(db, first, "ABC", "Nguyễn An");
        using var file = Sheet("abc", "  nguye\u0302\u0303n   AN ");
        var row = Assert.Single((await Importer(db).PreviewAsync(second, "data.xlsx", file, Guid.NewGuid(), default)).Rows);
        Assert.Null(row.Warnings);
    }

    // CT16: a Customer known only from another branch's campaign is not revealed, and that campaign is not reachable.
    [Fact]
    public async Task CT16_T01_CustomerOutsideScopeIsNotRevealed()
    {
        await using var db = CreateDb();
        var (other, own) = await CampaignsAsync(db);
        var now = DateTimeOffset.UtcNow;
        Department Unit(string code) => new()
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var mine = Unit("CN-A");
        var theirs = Unit("CN-B");
        var job = new JobPosition { Id = Guid.NewGuid(), Code = "P", Title = "P", Status = RecordStatus.Active, LastSyncAt = now, UpdatedAt = now };
        var manager = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "M",
            FullName = "M",
            Email = "m@x.test",
            DepartmentId = mine.Id,
            JobPositionId = job.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var account = new Account { Id = Guid.NewGuid(), EmployeeId = manager.Id, Username = "m", PasswordHash = "h", LastSyncAt = now, UpdatedAt = now };
        db.AddRange(mine, theirs, job, manager, account);
        (await db.BusinessCampaigns.SingleAsync(c => c.Id == other)).OwnerDepartmentId = theirs.Id;
        (await db.BusinessCampaigns.SingleAsync(c => c.Id == own)).OwnerDepartmentId = mine.Id;
        await db.SaveChangesAsync();
        await CommitAsync(db, other, "ABC", "Nguyễn An");

        var access = new CampaignAccess(db, new FakePermissionService(null, new UserPermissionDto("campaign", "manage", "Dept")));
        var scoped = new CampaignCustomerImportService(new UnitOfWork(db), db, new ClosedXmlSheetReader(),
            Options.Create(new SystemParametersOptions()), access);
        using var file = Sheet("ABC", "Trần Bình");
        var row = Assert.Single((await scoped.PreviewAsync(own, "data.xlsx", file, account.Id, default)).Rows);
        Assert.Equal("CREATE", row.Action);
        Assert.Null(row.Warnings);
        Assert.DoesNotContain("Nguyễn An", string.Join(' ', row.Data.Values));
        await Assert.ThrowsAsync<NotFoundException>(() => access.RequireCampaignAsync(other, account.Id, "manage", default));
    }

    // CT14: revoking the evidence reverses NEW_CUST once, keeps who/when/why and blocks the same evidence.
    [Fact]
    public async Task CT14_T01_ReversalTakesBackNewCustOnceAndBlocksTheSameEvidence()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        var recorded = await RecordAsync(db, request, actor);
        var reversed = await CreditService(db).ReverseCreditAsync(recorded.CreditId!.Value, new(" Chứng từ sai "), actor, default);
        Assert.Equal((CustomerEventStatus.Invalid, CustomerKpiCreditStatus.Reversed, recorded.CreditId),
            (reversed.EventStatus, reversed.Status, reversed.CreditId));
        db.ChangeTracker.Clear();
        var credit = Assert.Single(db.CustomerKpiCredits);
        var actorEmployee = await db.Accounts.Where(a => a.Id == actor).Select(a => a.EmployeeId).SingleAsync();
        Assert.Equal((CustomerKpiCreditStatus.Reversed, actorEmployee, "Chứng từ sai"), (credit.Status, credit.ReversedBy, credit.ReversalReason));
        Assert.NotNull(credit.ReversedAt);
        Assert.Equal(0m, await SumAsync(db, true));

        var again = await Assert.ThrowsAsync<ConflictException>(() => CreditService(db).ReverseCreditAsync(credit.Id, new("x"), actor, default));
        Assert.Equal(ErrorCodes.CustomerCreditAlreadyReversed, again.ErrorCode);
        var resend = await Assert.ThrowsAsync<ConflictException>(() => RecordAsync(db, request, actor));
        Assert.Equal(ErrorCodes.CifEvidenceRevoked, resend.ErrorCode);
        Assert.Equal(0m, await SumAsync(db, true));

        var corrected = await RecordAsync(db, request with { CreationEventReference = "OPEN-2" }, actor);
        Assert.Equal("RECORDED", corrected.Status);
        Assert.NotEqual(credit.Id, corrected.CreditId);
        Assert.Equal(1m, await SumAsync(db, true));
    }

    // CT14: cancelling the account opening does not touch NEW_CUST; the two credits live on separate ledger rows.
    [Fact]
    public async Task CT14_T02_AccountCreditIsSeparateFromNewCust()
    {
        await using var db = CreateDb();
        var (request, actor, work) = await SetupAsync(db);
        await RecordAsync(db, request, actor);
        await OpenAccountAsync(db, work, "ACC030", Opening);
        var credit = await db.CustomerKpiCredits.SingleAsync();
        var accountRows = await db.WorkResultItems.Select(i => i.ActualProgressId).ToListAsync();
        Assert.DoesNotContain(credit.ActualProgressId, accountRows);
        Assert.Equal((1m, 1m), (await SumAsync(db, true), await SumAsync(db, false)));
    }

    // CT14 / P3R-04: a locked period refuses the reversal and changes nothing; bad input is refused first.
    [Fact]
    public async Task CT14_T03_LockedPeriodOrBadInputChangesNothing()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        var recorded = await RecordAsync(db, request, actor);
        await Assert.ThrowsAsync<ValidationException>(() => CreditService(db).ReverseCreditAsync(recorded.CreditId!.Value, new("  "), actor, default));
        await Assert.ThrowsAsync<NotFoundException>(() => CreditService(db).ReverseCreditAsync(Guid.NewGuid(), new("x"), actor, default));
        var year = await db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Year && p.StartDate.Year == Opening.Year);
        year.Status = PeriodStatus.Locked;
        await db.SaveChangesAsync();
        var locked = await Assert.ThrowsAsync<ConflictException>(() => CreditService(db).ReverseCreditAsync(recorded.CreditId!.Value, new("x"), actor, default));
        Assert.Equal(ErrorCodes.PeriodLocked, locked.ErrorCode);
        db.ChangeTracker.Clear();
        Assert.Equal(CustomerKpiCreditStatus.Recorded, Assert.Single(db.CustomerKpiCredits).Status);
        Assert.Equal(CustomerEventStatus.Verified, Assert.Single(db.Customers).EventStatus);
        Assert.Equal(1m, await SumAsync(db, true));
    }

    // CT08: an already credited CIF opening one more account adds NEW_ACCOUNT 1 and NEW_CUST 0.
    [Fact]
    public async Task CT08_T01_OldCifNewAccountGivesNewCustZeroAndAccountOne()
    {
        await using var db = CreateDb();
        var (request, actor, work) = await SetupAsync(db);
        await RecordAsync(db, request, actor);
        var newCustBefore = await SumAsync(db, true);
        await OpenAccountAsync(db, work, "ACC040", January);
        Assert.Equal(newCustBefore, await SumAsync(db, true));
        Assert.Equal(1m, await SumAsync(db, false));
        Assert.Single(db.CustomerKpiCredits);
    }

    // CT11: only the RM with the opening evidence gets NEW_CUST; a supporting RM gets 0 and the total stays 1.
    [Fact]
    public async Task CT11_T01_OnlyTheOpeningRmGetsNewCust()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        var supporting = await db.Employees.SingleAsync(e => e.Id != request.CreditedEmployeeId);
        await RecordAsync(db, request, actor);
        await Assert.ThrowsAsync<ConflictException>(() => RecordAsync(db, request with { CreditedEmployeeId = supporting.Id }, actor));
        var byRm = await db.CustomerKpiCredits.GroupBy(c => c.EmployeeId).Select(g => new { g.Key, Total = g.Sum(c => c.Value) }).ToListAsync();
        Assert.Equal(request.CreditedEmployeeId, Assert.Single(byRm).Key);
        Assert.False(await db.ActualProgresses.AnyAsync(p => p.TargetAssignment.EmployeeId == supporting.Id));
        Assert.Equal(1m, await SumAsync(db, true));
    }

    // CT13: the account is credited first; NEW_CUST waits for the CIF evidence and then counts once.
    [Fact]
    public async Task CT13_T01_AccountFirstThenCifEvidenceCountsOnce()
    {
        await using var db = CreateDb();
        var (request, actor, work) = await SetupAsync(db);
        await OpenAccountAsync(db, work, "ACC050", Opening);
        Assert.Equal((0m, 1m), (await SumAsync(db, true), await SumAsync(db, false)));
        Assert.Empty(db.CustomerKpiCredits);

        var first = await RecordAsync(db, request, actor);
        Assert.Equal(first, await RecordAsync(db, request, actor));
        Assert.Equal((1m, 1m), (await SumAsync(db, true), await SumAsync(db, false)));
    }

    // CT09: a CIF credited in one branch; another branch opens an account and sends a CIF event for it.
    // No second NEW_CUST and the origin branch's Customer, credit and progress are untouched.
    [Fact]
    public async Task CT09_T01_OtherBranchAccountNoSecondNewCustOriginUnchanged()
    {
        await using var db = CreateDb();
        var (request, actor, work) = await SetupAsync(db);
        await RecordAsync(db, request, actor);
        async Task<string> FingerprintAsync() => string.Join('|',
            (await db.Customers.AsNoTracking().SingleAsync()) is var c
                ? $"{c.Id},{c.Cif},{c.FullName},{c.CifOpenedOn},{c.CreditedEmployeeId},{c.CreationEventReference},{c.EventStatus},{c.UpdatedAt}" : "",
            (await db.CustomerKpiCredits.AsNoTracking().SingleAsync()) is var k
                ? $"{k.Id},{k.EmployeeId},{k.TargetAssignmentId},{k.ActualProgressId},{k.Value},{k.Status}" : "",
            string.Join(',', await db.ActualProgresses.AsNoTracking()
                .Where(p => p.TargetAssignment.EmployeeId == request.CreditedEmployeeId)
                .OrderBy(p => p.Id).Select(p => $"{p.Id}:{p.Value}").ToListAsync()));
        var origin = await FingerprintAsync();

        var now = DateTimeOffset.UtcNow;
        var otherBranch = new Department
        {
            Id = Guid.NewGuid(),
            Code = "HN",
            Name = "HN",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        db.Departments.Add(otherBranch);
        var rm = await db.Employees.SingleAsync(e => e.Id != request.CreditedEmployeeId);
        rm.DepartmentId = otherBranch.Id;
        db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = rm.Id,
            DepartmentId = otherBranch.Id,
            EffectiveFrom = Opening,
            CreatedAt = now,
        });
        foreach (var target in await db.TargetAssignments.AsNoTracking().Where(t => t.EmployeeId == request.CreditedEmployeeId).ToListAsync())
        {
            target.Id = Guid.NewGuid();
            target.EmployeeId = rm.Id;
            db.TargetAssignments.Add(target);
        }
        (await db.Works.SingleAsync(w => w.Id == work.Id)).AssigneeEmployeeId = rm.Id;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        work = await db.Works.AsNoTracking().SingleAsync(w => w.Id == work.Id);

        await OpenAccountAsync(db, work, "ACC090", January);
        var resend = await Assert.ThrowsAsync<ConflictException>(() =>
            RecordAsync(db, request with { CreditedEmployeeId = rm.Id, CreationEventReference = "HN-OPEN", CifOpenedOn = January }, actor));
        Assert.Equal(ErrorCodes.Conflict, resend.ErrorCode);

        Assert.Equal(origin, await FingerprintAsync());
        Assert.Equal(1m, await SumAsync(db, true));
        Assert.Equal(1m, await db.ActualProgresses
            .Where(p => !p.TargetAssignment.KpiDefinition.CreditedFromCifEvent && p.TargetAssignment.EmployeeId == rm.Id)
            .SumAsync(p => p.Value));
        Assert.False(await db.ActualProgresses.AnyAsync(p => p.TargetAssignment.KpiDefinition.CreditedFromCifEvent && p.TargetAssignment.EmployeeId == rm.Id));
    }

    // CT18: rerun the same import and the same CIF event after users worked the Lead.
    // No duplicate Customer, Lead or NEW_CUST; the user's assignment, contact status and the verified evidence stay.
    [Fact]
    public async Task CT18_T01_RerunAfterUserEditsKeepsEditsAndDuplicatesNothing()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        var (campaign, _) = await CampaignsAsync(db);
        await CommitAsync(db, campaign, "00abc", "An");
        var lead = await db.CampaignCustomers.SingleAsync();
        var assignee = request.CreditedEmployeeId;
        var assignedAt = DateTimeOffset.UtcNow.AddHours(-1);
        lead.AssigneeEmployeeId = assignee;
        lead.AssignedAt = assignedAt;
        lead.ContactStatus = CampaignContactStatus.Called;
        lead.CallAnswered = true;
        await db.SaveChangesAsync();
        var first = await RecordAsync(db, request, actor);
        db.ChangeTracker.Clear();

        await CommitAsync(db, campaign, "00ABC", "An");
        Assert.Equal(first, await RecordAsync(db, request, actor));
        db.ChangeTracker.Clear();

        var customer = Assert.Single(db.Customers);
        var rerunLead = Assert.Single(db.CampaignCustomers);
        Assert.Equal((lead.Id, customer.Id, assignee, CampaignContactStatus.Called, (bool?)true),
            (rerunLead.Id, rerunLead.CustomerId, rerunLead.AssigneeEmployeeId, rerunLead.ContactStatus, rerunLead.CallAnswered));
        Assert.Equal((CustomerEventStatus.Verified, "OPEN-1", (Guid?)assignee),
            (customer.EventStatus, customer.CreationEventReference, customer.CreditedEmployeeId));
        Assert.Equal(first.CreditId, Assert.Single(db.CustomerKpiCredits).Id);
        Assert.Equal(1m, await SumAsync(db, true));
    }

    // CT05 (Seed finding 22/12): a Customer created by a CIF event, with no Lead yet, is compared on the first import
    // by a manager of the credited RM's department; a manager of another branch still gets no warning (CT16).
    [Fact]
    public async Task CT05_T03_CifEventCustomerWarnsOnFirstImportOnlyInsideScope()
    {
        await using var db = CreateDb();
        var (request, actor, _) = await SetupAsync(db);
        await RecordAsync(db, request, actor);
        var (campaign, _) = await CampaignsAsync(db);
        var department = await db.Employees.Where(e => e.Id == request.CreditedEmployeeId).Select(e => e.DepartmentId).SingleAsync();
        (await db.BusinessCampaigns.SingleAsync(c => c.Id == campaign)).OwnerDepartmentId = department;
        var now = DateTimeOffset.UtcNow;
        var otherBranch = new Department
        {
            Id = Guid.NewGuid(),
            Code = "HN",
            Name = "HN",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var outsiderEmployee = await db.Employees.AsNoTracking().FirstAsync();
        outsiderEmployee.Id = Guid.NewGuid();
        outsiderEmployee.EmployeeCode = "OUT";
        outsiderEmployee.Email = "out@x.test";
        outsiderEmployee.DepartmentId = otherBranch.Id;
        var outsider = new Account { Id = Guid.NewGuid(), EmployeeId = outsiderEmployee.Id, Username = "out", PasswordHash = "h", LastSyncAt = now, UpdatedAt = now };
        db.AddRange(otherBranch, outsiderEmployee, outsider);
        var otherCampaign = await db.BusinessCampaigns.SingleAsync(c => c.Id != campaign);
        otherCampaign.OwnerDepartmentId = otherBranch.Id;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        CampaignCustomerImportService Scoped() => new(new UnitOfWork(db), db, new ClosedXmlSheetReader(),
            Options.Create(new SystemParametersOptions()),
            new CampaignAccess(db, new FakePermissionService(null, new UserPermissionDto("campaign", "manage", "Dept"))));
        using (var file = Sheet("00ABC", "Trần Bình"))
        {
            var row = Assert.Single((await Scoped().PreviewAsync(campaign, "data.xlsx", file, actor, default)).Rows);
            Assert.Equal(ErrorCodes.CustomerNameMismatch, Assert.Single(row.Warnings!).Code);
        }

        using (var file = Sheet("00ABC", "Trần Bình"))
        {
            var result = await Scoped().CommitAsync(campaign, file, actor, default);
            Assert.Equal(ErrorCodes.CustomerNameMismatch, Assert.Single(Assert.Single(result.Warnings!).Warnings).Code);
        }

        using (var file = Sheet("00ABC", "Trần Bình"))
        {
            var row = Assert.Single((await Scoped().PreviewAsync(otherCampaign.Id, "data.xlsx", file, outsider.Id, default)).Rows);
            Assert.Null(row.Warnings);
        }

        db.ChangeTracker.Clear();
        Assert.Equal("An", Assert.Single(db.Customers).FullName);
    }
}
