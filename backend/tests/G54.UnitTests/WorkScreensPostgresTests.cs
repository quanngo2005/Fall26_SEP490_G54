using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Work;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;
using static G54.UnitTests.WorkBaselineLedgerTests;

namespace G54.UnitTests;

/// <summary>
/// The reads behind the work and campaign screens on real PostgreSQL (WORK_CONTRACT §3.1a, §3.8, §3.9; CAMPAIGN_CONTRACT §3.6,
/// §5.8, §5.9). Business day 05/01/2027. "maker" handles the customers, "checker" is in the same department, "far" in another branch.
/// </summary>
public sealed class WorkScreensPostgresTests : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2027, 1, 5);

    private static readonly string[][] ImportRows =
    [
        ["Customer CIF", "Tên khách hàng", "Số điện thoại"],
        ["CIF-NEW", "Khách mới", ""],
    ];

    private readonly string _database = $"g54_screens_{Guid.NewGuid():N}";
    private ServiceProvider? _provider;
    private AsyncServiceScope _scope;
    private AppDbContext _db = null!;
    private Employee _maker = null!;
    private Employee _checker = null!;
    private Employee _far = null!;
    private Guid _makerAccount;
    private Guid _checkerAccount;
    private Guid _workType;
    private Guid _department;
    private BusinessCampaign _campaign = null!;
    private int _codes;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        await TestPostgres.CreateMigratedDatabaseAsync(_database);
        _provider = new ServiceCollection()
            .AddFixtureDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString, audit: false)
            .BuildServiceProvider();
        _scope = _provider.CreateAsyncScope();
        _db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SeedBaseAsync();
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    // §3.8 · one row for each customer, described by the open work; five groups; new customers; source filters.
    [PostgresFact]
    public async Task MyCustomers_AreMergedGroupedAndFiltered()
    {
        await AddLeadAsync("CIF-A", CampaignContactStatus.Closed, WorkStatus.Submitted);
        await AddLeadAsync("CIF-B", CampaignContactStatus.Called, WorkStatus.New, answered: false);
        await AddLeadAsync(null, CampaignContactStatus.NotContacted, WorkStatus.New, phone: "0900000009");
        var old = await AddWorkAsync("CIF-C", WorkStatus.Done, outcome: WorkOutcome.Success);
        var open = await AddWorkAsync("CIF-C", WorkStatus.InProgress);
        await AddWorkAsync("CIF-D", WorkStatus.Cancelled, outcome: WorkOutcome.Refused);
        await AddWorkAsync("CIF-E", WorkStatus.Cancelled, outcome: WorkOutcome.CreatedByMistake);
        await AddWorkAsync("CIF-X", WorkStatus.New, assignee: _far);
        var opened = new Customer { Id = Guid.NewGuid(), Cif = "CIF-B", CifOpenedOn = new(2027, 1, 2), CreatedAt = Clock.GetUtcNow() };
        var before = new Customer { Id = Guid.NewGuid(), Cif = "CIF-C", CifOpenedOn = new(2026, 12, 31), CreatedAt = Clock.GetUtcNow() };
        _db.AddRange(opened, before);
        await _db.SaveChangesAsync();
        await _db.Works.Where(w => w.CustomerCif == "CIF-B").ExecuteUpdateAsync(s => s.SetProperty(w => w.CustomerId, opened.Id));
        await _db.Works.Where(w => w.CustomerCif == "CIF-C").ExecuteUpdateAsync(s => s.SetProperty(w => w.CustomerId, before.Id));
        await _db.Works.Where(w => w.Id == old.Id).ExecuteUpdateAsync(s => s.SetProperty(w => w.UpdatedAt, Clock.GetUtcNow().AddDays(1)));
        await AddContactAsync(open.Id, ContactResult.Talked, Today);

        var all = await Works("Own").GetMyCustomersAsync(_makerAccount, new MyCustomerFilterDto());

        Assert.Equal(["CIF-A", "CIF-B", "CIF-C", "CIF-D", null], all.Page.Items.Select(c => c.CustomerCif).Order(NullsLast));
        Assert.Equal(
            [("NOT_CONTACTED", 1), ("UNREACHED", 1), ("IN_PROGRESS", 1), ("AGREED", 1), ("LOST", 1)],
            all.ByGroup.Select(g => (g.Status, g.Count)));
        var merged = all.Page.Items.Single(c => c.CustomerCif == "CIF-C");
        Assert.Equal((open.Id, "IN_PROGRESS", 1, 2, false), (merged.WorkId, merged.Group, merged.OpenWorkCount, merged.WorkCount, merged.IsNew));
        Assert.Equal(["CIF-B", null], (await MineAsync(new() { NewOnly = true })).Order(NullsLast));
        Assert.Equal(["CIF-C", "CIF-D"], (await MineAsync(new() { OutsideCampaigns = true })).Order(NullsLast));
        Assert.Equal(["CIF-A", "CIF-B", null], (await MineAsync(new() { CampaignId = _campaign.Id })).Order(NullsLast));
        Assert.Equal(["CIF-A"], await MineAsync(new() { Group = "agreed" }));
        Assert.Equal([(string?)null], await MineAsync(new() { Search = "0900000009" }));
        await Assert.ThrowsAsync<ValidationException>(() => MineAsync(new() { Group = "OTHER" }));
        await Assert.ThrowsAsync<ValidationException>(() => MineAsync(new() { CampaignId = _campaign.Id, OutsideCampaigns = true }));
    }

    // §3.9 · other employees' services are listed, their codes and KPI are not; no CIF gives a reason; out of scope gives nothing.
    [PostgresFact]
    public async Task ServiceHistory_HidesCodesAndKpiOfWorksTheCallerMayNotRead()
    {
        var mine = await AddWorkAsync("CIF-A", WorkStatus.InProgress);
        var theirs = await AddWorkAsync("CIF-A", WorkStatus.Done, assignee: _far, outcome: WorkOutcome.Success);
        await AddWorkAsync("CIF-A", WorkStatus.Cancelled, assignee: _far, outcome: WorkOutcome.CreatedByMistake);
        var prospect = await AddWorkAsync(null, WorkStatus.New, phone: "0900000001");
        await AddCodeAsync(mine.Id, "MINE-1", WorkTransactionStatus.InReview);
        await AddCodeAsync(theirs.Id, "THEIRS-1", WorkTransactionStatus.InReview);

        var history = (await Works("Own").GetServiceHistoryAsync(mine.Id, _makerAccount))!;

        Assert.Equal(("CIF-A", null, 2), (history.CustomerCif, history.UnavailableReason, history.Items.Count));
        var own = history.Items.Single(i => i.WorkId == mine.Id);
        Assert.Equal(["MINE-1"], own.TransactionCodes!);
        Assert.NotNull(own.Kpi);
        var other = history.Items.Single(i => i.WorkId is null);
        Assert.Equal(("far", "WT", null, null), (other.HandledBy, other.WorkTypeName, other.TransactionCodes, other.Kpi));
        Assert.Equal("NO_CIF", (await Works("Own").GetServiceHistoryAsync(prospect.Id, _makerAccount))!.UnavailableReason);
        Assert.Null(await Works("Own").GetServiceHistoryAsync(theirs.Id, _makerAccount));
    }

    // §3.1a · open works always stay, ended ones follow their end day in Vietnam; the four load counts never overlap.
    [PostgresFact]
    public async Task ListAndSummary_ShareTheirFilters()
    {
        await AddWorkAsync("C1", WorkStatus.New, plannedEnd: Today.AddDays(-1));
        await AddWorkAsync("C2", WorkStatus.New, plannedEnd: Today);
        await AddWorkAsync("C3", WorkStatus.InProgress);
        await AddWorkAsync("C4", WorkStatus.Submitted, plannedEnd: Today.AddDays(-1));
        var first = await AddWorkAsync("C5", WorkStatus.Done);
        first.CompletedAt = new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.FromHours(7)).ToUniversalTime();
        var december = await AddWorkAsync("C6", WorkStatus.Done);
        december.CompletedAt = new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.FromHours(7)).ToUniversalTime();
        var lead = await AddLeadAsync("C7", CampaignContactStatus.Met, WorkStatus.InProgress);
        await _db.SaveChangesAsync();
        var service = Works("Dept");
        WorkFilterDto January(bool leads = false) => new()
        {
            CompletedFrom = new(2027, 1, 1),
            CompletedTo = new(2027, 1, 31),
            IncludeCampaignCustomers = leads,
            PageSize = 50,
        };

        var list = await service.GetWorksAsync(_checkerAccount, January());
        Assert.Equal(["C1", "C2", "C3", "C4", "C5"], list.Items.Select(w => w.CustomerCif).Order(NullsLast));
        var withLeads = await service.GetWorksAsync(_checkerAccount, January(leads: true));
        Assert.Equal((6, "IN_PROGRESS"), (withLeads.TotalCount, withLeads.Items.Single(w => w.Id == lead.WorkId).CustomerGroup));
        var met = await service.GetWorksAsync(_checkerAccount, new WorkFilterDto { CustomerGroup = "IN_PROGRESS" });
        Assert.Equal(lead.WorkId, Assert.Single(met.Items).Id);

        var summary = await service.GetSummaryAsync(_checkerAccount, new WorkFilterDto { CompletedFrom = new(2027, 1, 1), Status = ["NEW"] });
        Assert.Equal(5, summary.ByStatus.Sum(s => s.Count));
        Assert.Equal(1, summary.ByStatus.Single(s => s.Status == "DONE").Count);
        var load = Assert.Single(summary.OpenByAssignee);
        Assert.Equal(("maker", 4, 1, 1, 1, 1), (load.EmployeeCode, load.Open, load.WaitingReview, load.Overdue, load.InProgress, load.NotStarted));
        await Assert.ThrowsAsync<ValidationException>(() => service.GetSummaryAsync(
            _checkerAccount, new WorkFilterDto { CompletedFrom = Today, CompletedTo = Today.AddDays(-1) }));
    }

    // Campaign §5.8 · groups and Core counts are the same for the manager and the employee, and filter the list.
    [PostgresFact]
    public async Task CampaignFigures_CountGroupsAndCore()
    {
        var waiting = await AddLeadAsync("CIF-A", CampaignContactStatus.Closed, WorkStatus.Submitted);
        var matched = await AddLeadAsync("CIF-B", CampaignContactStatus.Closed, WorkStatus.Submitted);
        await AddLeadAsync("CIF-C", CampaignContactStatus.Closed, WorkStatus.InProgress);
        await AddLeadAsync("CIF-D", CampaignContactStatus.Called, WorkStatus.New, answered: false);
        await AddLeadAsync("CIF-E", CampaignContactStatus.Called, WorkStatus.InProgress, answered: true);
        await AddCodeAsync(waiting.WorkId!.Value, "W-1", WorkTransactionStatus.InReview);
        await AddCodeAsync(matched.WorkId!.Value, "M-1", WorkTransactionStatus.InReview);
        await AddCodeAsync(matched.WorkId!.Value, "M-2", WorkTransactionStatus.Matched);
        var manager = new CampaignCustomerService(_db, Clock, CampaignTestAccess.All(_db));
        var employee = new MyCampaignService(_db, null!);

        var list = await manager.ListAsync(_campaign.Id, null, null, null, false, 1, 20, _checkerAccount, "UNREACHED");
        var mine = Assert.Single(await employee.GetMyCampaignsAsync(_makerAccount));

        Assert.Equal(("CIF-D", "UNREACHED"), (Assert.Single(list.Page.Items).CustomerCif, list.Page.Items[0].Group));
        (string, int)[] groups = [("NOT_CONTACTED", 0), ("UNREACHED", 1), ("IN_PROGRESS", 1), ("AGREED", 3), ("LOST", 0)];
        Assert.Equal(groups, list.Summary.ByGroup!.Select(g => (g.Status, g.Count)));
        Assert.Equal(groups, mine.ByGroup!.Select(g => (g.Status, g.Count)));
        Assert.Equal((1, 1), (list.Summary.WaitingCore, list.Summary.CoreConfirmed));
        Assert.Equal((1, 1), (mine.WaitingCore, mine.CoreConfirmed));
        var answered = await employee.GetMyCustomersAsync(_campaign.Id, _makerAccount, null, null, 1, 20, "IN_PROGRESS");
        Assert.Equal("CIF-E", Assert.Single(answered.Items).CustomerCif);
    }

    // Campaign §3.6 · weeks run from the start day; undone contacts do not count; old customers without history are told apart.
    [PostgresFact]
    public async Task WeeklyProgress_AddsUpContactsOfTheCampaign()
    {
        var agreed = await AddLeadAsync("CIF-A", CampaignContactStatus.Closed, WorkStatus.InProgress);
        var missed = await AddLeadAsync("CIF-B", CampaignContactStatus.Called, WorkStatus.New, answered: false);
        await AddLeadAsync("CIF-C", CampaignContactStatus.Met, WorkStatus.InProgress);
        await AddContactAsync(agreed.WorkId!.Value, ContactResult.Talked, new(2026, 12, 29));
        await AddContactAsync(agreed.WorkId!.Value, ContactResult.Agreed, Today);
        await AddContactAsync(missed.WorkId!.Value, ContactResult.NoAnswer, Today);
        await AddContactAsync(missed.WorkId!.Value, ContactResult.Agreed, Today, undone: true);
        var service = new CampaignService(_db, NullLogger<CampaignService>.Instance, Clock, CampaignTestAccess.All(_db));

        var progress = await service.GetWeeklyProgressAsync(_campaign.Id, _checkerAccount);

        Assert.Equal((3, 1), (progress.CustomerTotal, progress.CustomersWithoutHistory));
        Assert.Equal(
            [(new DateOnly(2026, 12, 28), 1, 1, 0), (new DateOnly(2027, 1, 4), 2, 1, 1)],
            progress.Weeks.Select(w => (w.From, w.Contacts, w.Handled, w.Agreed)));
        await Assert.ThrowsAsync<NotFoundException>(() => service.GetWeeklyProgressAsync(Guid.NewGuid(), _checkerAccount));
    }

    // Campaign §5.9 · same product, running, same branch: warned on the list and in the import; another branch is never named.
    [PostgresFact]
    public async Task OtherCampaigns_AreNamedOnlyWithinTheBranch()
    {
        await AddLeadAsync("CIF-A", CampaignContactStatus.NotContacted, WorkStatus.New);
        await AddLeadAsync("CIF-B", CampaignContactStatus.NotContacted, WorkStatus.New);
        var near = await AddCampaignAsync("Near", _department);
        var remote = await AddCampaignAsync("Remote", _far.DepartmentId);
        var ended = await AddCampaignAsync("Ended", _department, BusinessCampaignStatus.Completed);
        await AddLeadAsync("CIF-A", CampaignContactStatus.Called, WorkStatus.New, campaign: near);
        await AddLeadAsync("CIF-B", CampaignContactStatus.Called, WorkStatus.New, campaign: remote);
        await AddLeadAsync("CIF-B", CampaignContactStatus.Called, WorkStatus.New, campaign: ended);
        await AddLeadAsync("CIF-NEW", CampaignContactStatus.Called, WorkStatus.New, campaign: near);

        var list = await new CampaignCustomerService(_db, Clock, CampaignTestAccess.All(_db))
            .ListAsync(_campaign.Id, null, null, null, false, 1, 20, _checkerAccount);
        Assert.Equal(["Near"], list.Page.Items.Single(c => c.CustomerCif == "CIF-A").OtherCampaigns!);
        Assert.Empty(list.Page.Items.Single(c => c.CustomerCif == "CIF-B").OtherCampaigns ?? []);

        using var book = new XLWorkbook();
        book.AddWorksheet("Data").Cell(1, 1).InsertData(ImportRows);
        using var file = new MemoryStream();
        book.SaveAs(file);
        file.Position = 0;
        var preview = await new CampaignCustomerImportService(
                new UnitOfWork(_db), _db, new ClosedXmlSheetReader(), Options.Create(new SystemParametersOptions()), CampaignTestAccess.All(_db))
            .PreviewAsync(_campaign.Id, "data.xlsx", file, _checkerAccount, default);
        var row = Assert.Single(preview.Rows);
        Assert.Equal("CREATE", row.Action);
        var warning = Assert.Single(row.Warnings!);
        Assert.Equal(ErrorCodes.CustomerInOtherCampaign, warning.Code);
        Assert.Contains("Near", warning.Message, StringComparison.Ordinal);
    }

    private static readonly IComparer<string?> NullsLast =
        Comparer<string?>.Create((a, b) => a is null ? (b is null ? 0 : 1) : b is null ? -1 : string.CompareOrdinal(a, b));

    private async Task<IReadOnlyList<string?>> MineAsync(MyCustomerFilterDto filter) =>
        (await Works("Own").GetMyCustomersAsync(_makerAccount, filter)).Page.Items.Select(c => c.CustomerCif).ToList();

    private WorkService Works(string scope) => new(
        _db, new UnitOfWork(_db), NullLogger<WorkService>.Instance, Clock, new FakePermissionService(scope), new RecordingNotifier(),
        Options.Create(new SystemParametersOptions()));

    private async Task SeedBaseAsync()
    {
        var (work, _) = await SeedAsync(_db);
        _maker = await _db.Employees.SingleAsync(e => e.Id == work.AssigneeEmployeeId);
        _checker = await _db.Employees.SingleAsync(e => e.EmployeeCode == "checker");
        _checkerAccount = await _db.Accounts.Select(a => a.Id).SingleAsync();
        _makerAccount = Guid.NewGuid();
        _workType = work.WorkTypeId!.Value;
        _department = _maker.DepartmentId;
        var now = Clock.GetUtcNow();
        var branch = new Department
        {
            Id = Guid.NewGuid(),
            Code = "B2",
            Name = "B2",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        _far = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "far",
            FullName = "far",
            Email = "far@x.test",
            DepartmentId = branch.Id,
            JobPositionId = _maker.JobPositionId,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        };
        var objective = new BusinessObjective
        {
            Id = Guid.NewGuid(),
            Code = "O",
            Name = "O",
            StartDate = new(2026, 1, 1),
            EndDate = new(2027, 12, 31),
            Status = BusinessObjectiveStatus.Active,
            UpdatedAt = now,
        };
        _db.Accounts.Add(new Account { Id = _makerAccount, EmployeeId = _maker.Id, Username = "maker", PasswordHash = "h", LastSyncAt = now, UpdatedAt = now });
        _db.AddRange(branch, _far, objective);
        await _db.SaveChangesAsync();
        await _db.Works.ExecuteDeleteAsync();
        _db.ChangeTracker.Clear();
        _campaign = await AddCampaignAsync("Main", _department);
    }

    private async Task<BusinessCampaign> AddCampaignAsync(
        string name, Guid ownerDepartment, BusinessCampaignStatus status = BusinessCampaignStatus.Running)
    {
        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            BusinessObjectiveId = await _db.BusinessObjectives.Select(o => o.Id).SingleAsync(),
            Code = $"CMP-{name}",
            Name = name,
            StartDate = new(2026, 12, 28),
            EndDate = new(2027, 1, 31),
            Status = status,
            OwnerDepartmentId = ownerDepartment,
            UpdatedAt = Clock.GetUtcNow(),
        };
        _db.BusinessCampaigns.Add(campaign);
        _db.CampaignWorkTypes.Add(new CampaignWorkType
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaign.Id,
            WorkTypeId = _workType,
            UpdatedAt = Clock.GetUtcNow(),
        });
        await _db.SaveChangesAsync();
        return campaign;
    }

    private async Task<Work> AddWorkAsync(
        string? cif,
        WorkStatus status,
        Employee? assignee = null,
        string? outcome = null,
        string? phone = null,
        DateOnly? plannedEnd = null,
        Guid? campaignId = null)
    {
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = $"SCR-{++_codes}",
            Title = $"Việc {_codes}",
            WorkTypeId = _workType,
            BusinessCampaignId = campaignId,
            AssigneeEmployeeId = (assignee ?? _maker).Id,
            CreatedBy = _checker.Id,
            Status = status,
            Outcome = outcome,
            Priority = WorkPriority.Medium,
            CustomerCif = cif,
            CustomerName = $"Khách {cif ?? phone}",
            CustomerPhone = phone,
            PlannedEndDate = plannedEnd,
            UpdatedAt = Clock.GetUtcNow(),
        };
        _db.Works.Add(work);
        await _db.SaveChangesAsync();
        return work;
    }

    private async Task<CampaignCustomer> AddLeadAsync(
        string? cif,
        CampaignContactStatus contact,
        WorkStatus status,
        bool? answered = null,
        string? phone = null,
        BusinessCampaign? campaign = null)
    {
        var campaignId = (campaign ?? _campaign).Id;
        var work = await AddWorkAsync(cif, status, phone: phone, campaignId: campaignId);
        var lead = new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaignId,
            CustomerCif = cif,
            CustomerName = work.CustomerName!,
            Phone = phone,
            AssigneeEmployeeId = _maker.Id,
            ContactStatus = contact,
            CallAnswered = answered,
            WorkId = work.Id,
            UpdatedAt = Clock.GetUtcNow(),
        };
        _db.CampaignCustomers.Add(lead);
        await _db.SaveChangesAsync();
        return lead;
    }

    private async Task AddContactAsync(Guid workId, string result, DateOnly day, bool undone = false)
    {
        var at = new DateTimeOffset(day.ToDateTime(new(9, 0)), TimeSpan.FromHours(7)).ToUniversalTime().AddSeconds(++_codes);
        _db.WorkActivities.Add(new WorkActivity
        {
            Id = Guid.NewGuid(),
            WorkId = workId,
            ActorEmployeeId = _maker.Id,
            Action = "CONTACT",
            Message = "Liên hệ",
            Channel = ContactChannel.Call,
            ContactResult = result,
            CreatedAt = at,
            UndoneAt = undone ? at.AddMinutes(1) : null,
        });
        await _db.SaveChangesAsync();
    }

    private async Task AddCodeAsync(Guid workId, string code, string status)
    {
        _db.WorkTransactions.Add(new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = workId,
            TransactionCode = code,
            Status = status,
            CreatedAt = Clock.GetUtcNow(),
            UpdatedAt = Clock.GetUtcNow(),
        });
        await _db.SaveChangesAsync();
    }
}
