using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Submission;
using G54.BLL.Dtos.Work;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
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

    // CUSTOMER_CARE_CONTRACT §7 · a Work created by mistake is in no list or count, unless its manager still has to confirm it.
    [PostgresFact]
    public async Task WorksCreatedByMistake_AreHidden_UntilOneNeedsConfirmation()
    {
        await AddWorkAsync("CIF-A", WorkStatus.Cancelled, outcome: WorkOutcome.CreatedByMistake);
        var late = await AddWorkAsync("CIF-B", WorkStatus.Cancelled, outcome: WorkOutcome.CreatedByMistake, plannedEnd: Today.AddDays(-1));
        var open = await AddWorkAsync("CIF-C", WorkStatus.New);
        var service = Works("Dept");

        async Task<(HashSet<Guid> Ids, int Counted)> ReadAsync() => (
            (await service.GetWorksAsync(_checkerAccount, new WorkFilterDto())).Items.Select(w => w.Id).ToHashSet(),
            (await service.GetSummaryAsync(_checkerAccount, new WorkFilterDto())).ByStatus.Sum(s => s.Count));

        var before = await ReadAsync();
        await _db.Works.Where(w => w.Id == late.Id).ExecuteUpdateAsync(s => s.SetProperty(w => w.ExclusionConfirmedAt, Clock.GetUtcNow()));
        var after = await ReadAsync();

        Assert.Equal([late.Id, open.Id], before.Ids);
        Assert.Equal([open.Id], after.Ids);
        Assert.Equal((2, 1), (before.Counted, after.Counted));
    }

    // §3.1a · tabs, groups and board columns come from one rule, so the rows of a tab always match its count.
    [PostgresFact]
    public async Task TabsGroupsAndColumns_MatchTheirCounts()
    {
        var late = await AddWorkAsync("T1", WorkStatus.New, plannedEnd: Today.AddDays(-2));
        var today = await AddWorkAsync("T2", WorkStatus.InProgress, plannedEnd: Today);
        var next = await AddWorkAsync("T3", WorkStatus.New, plannedEnd: Today.AddDays(5));
        var noDate = await AddWorkAsync("T4", WorkStatus.New);
        var returned = await AddWorkAsync("T5", WorkStatus.InProgress, plannedEnd: Today.AddDays(-9));
        await AddSubmissionAsync(returned, 1, SubmissionStatus.UnderReview, "Thiếu chữ ký");
        var waiting = await AddWorkAsync("T6", WorkStatus.Submitted, plannedEnd: Today.AddDays(-1));
        await AddSubmissionAsync(waiting, 1, SubmissionStatus.Submitted);
        var wrong = await AddWorkAsync("T7", WorkStatus.Submitted, plannedEnd: Today.AddDays(30));
        await AddSubmissionAsync(wrong, 1, SubmissionStatus.Submitted);
        await AddCodeAsync(wrong.Id, "FT-WRONG", WorkTransactionStatus.NotMatched, "PRODUCT_MISMATCH");
        var resent = await AddWorkAsync("T8", WorkStatus.Submitted);
        await AddSubmissionAsync(resent, 1, SubmissionStatus.UnderReview, "Bổ sung");
        await AddSubmissionAsync(resent, 2, SubmissionStatus.Submitted);
        var won = await AddWorkAsync("T9", WorkStatus.Done, outcome: WorkOutcome.Success);
        var refused = await AddWorkAsync("T10", WorkStatus.Done, outcome: WorkOutcome.Refused);
        var service = Works("Dept");
        async Task<Guid[]> IdsAsync(WorkFilterDto filter) =>
            (await service.GetWorksAsync(_checkerAccount, filter)).Items.Select(w => w.Id).ToArray();

        var action = (await service.GetWorksAsync(_checkerAccount, new WorkFilterDto { Tab = "action" })).Items;
        Assert.Equal([returned.Id, wrong.Id, late.Id, today.Id, next.Id, noDate.Id], action.Select(w => w.Id));
        Assert.Equal(["FIX", "FIX", "LATE", "TODAY", "NEXT", "NEXT"], action.Select(w => w.Group));
        Assert.Equal(("UNDER_REVIEW", "Thiếu chữ ký"), (action[0].LatestSubmission!.Status, action[0].LatestSubmission!.ReturnReason));
        Assert.Equal(new WorkWrongCodeDto("FT-WRONG", "PRODUCT_MISMATCH"), action[1].WrongCode);

        var inReview = (await service.GetWorksAsync(_checkerAccount, new WorkFilterDto { Tab = "WAITING" })).Items;
        Assert.Equal([waiting.Id, resent.Id], inReview.Select(w => w.Id));
        Assert.Null(inReview[1].LatestSubmission!.ReturnReason);
        Assert.Equal([won.Id, refused.Id], await IdsAsync(new WorkFilterDto { Tab = "CLOSED" }));
        Assert.Equal([returned.Id, today.Id, wrong.Id], await IdsAsync(new WorkFilterDto { Column = "DOING" }));
        Assert.Equal([returned.Id, late.Id, won.Id, refused.Id], (await IdsAsync(new WorkFilterDto { Due = "LATE", Sort = "URGENCY" }))
            .OrderBy(id => Array.IndexOf([returned.Id, late.Id, won.Id, refused.Id], id)));
        Assert.Equal([returned.Id, late.Id], (await IdsAsync(new WorkFilterDto { Sort = "URGENCY" })).Take(2));

        var summary = await service.GetSummaryAsync(_checkerAccount, new WorkFilterDto());
        Assert.Equal(new WorkTabCountsDto(6, 2, 2, 10), summary.Tabs);
        Assert.Equal((2, 1, 1, 2, 1, 1), (summary.Groups["FIX"], summary.Groups["LATE"], summary.Groups["TODAY"], summary.Groups["NEXT"],
            summary.Groups["WON"], summary.Groups["LOST"]));
        Assert.Equal(new WorkColumnCountDto("NEW", 3, 1, 0, 1, 1), summary.Columns[0]);
        Assert.Equal(new WorkColumnCountDto("DOING", 3, 1, 1, 1, 0), summary.Columns[1]);
        Assert.Equal([resent.Id, wrong.Id, waiting.Id, returned.Id], await IdsAsync(new WorkFilterDto { Tab = "SUBMITTED", CompletedTo = Today }));
        Assert.Equal((4, 2), (summary.Output.Submitted, summary.Output.WaitingReview));
    }

    // §3.1a · works of customers still being invited belong to the customer screen, unless a result already hangs on them.
    [PostgresFact]
    public async Task SourceStageAndKeyword_NarrowTheList()
    {
        var own = await AddWorkAsync("K1", WorkStatus.New, phone: "0900000111");
        var agreed = (await AddLeadAsync("K2", CampaignContactStatus.Closed, WorkStatus.InProgress)).WorkId!.Value;
        var invited = (await AddLeadAsync("K3", CampaignContactStatus.Called, WorkStatus.New)).WorkId!.Value;
        var withCode = (await AddLeadAsync("K4", CampaignContactStatus.Met, WorkStatus.InProgress)).WorkId!.Value;
        await AddCodeAsync(withCode, "FT-KEEP", WorkTransactionStatus.Matched);
        var refused = (await AddLeadAsync(null, CampaignContactStatus.Lost, WorkStatus.Done, phone: "0900000222")).WorkId!.Value;
        var service = Works("Dept");
        async Task<HashSet<Guid>> IdsAsync(Action<WorkFilterDto> change)
        {
            var filter = new WorkFilterDto { IncludeCampaignCustomers = true };
            change(filter);
            return (await service.GetWorksAsync(_checkerAccount, filter)).Items.Select(w => w.Id).ToHashSet();
        }

        Assert.Equal([own.Id, agreed, withCode], await IdsAsync(f => f.CustomerStage = "AGREED"));
        Assert.Equal([own.Id, agreed, withCode, refused], await IdsAsync(f => f.CustomerStage = "SETTLED"));
        Assert.Equal([own.Id], await IdsAsync(f => f.Source = "OTHER"));
        Assert.Equal([refused], await IdsAsync(f => f.NewCustomers = true));
        Assert.Equal([withCode], await IdsAsync(f => f.Keyword = "ft-keep"));
        Assert.Equal([own.Id], await IdsAsync(f => f.Keyword = "0900000111"));
        Assert.Equal([invited], await IdsAsync(f => f.Keyword = "khách k3"));
        Assert.Equal(new WorkSourceCountsDto(4, 1),
            (await service.GetSummaryAsync(_checkerAccount, new WorkFilterDto { IncludeCampaignCustomers = true, Source = "OTHER" })).Sources);
        await Assert.ThrowsAsync<ValidationException>(() => IdsAsync(f => f.Tab = "LATER"));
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
        var manager = new CampaignCustomerService(_db, CampaignTestAccess.All(_db), Clock, Options.Create(new SystemParametersOptions()));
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

    // Campaign §3.6, §5.10 · a customer without a Work: weeks, reached, late and unattended; only branch scope compares departments.
    [PostgresFact]
    public async Task CampaignDetail_CountsCustomersByTheirContacts()
    {
        var talked = await AddInvitedAsync("CIF-A", CampaignContactStatus.Called, answered: false);
        await AddCustomerContactAsync(talked, ContactResult.Talked, new(2026, 12, 28));
        var unreachable = await AddInvitedAsync("CIF-B", CampaignContactStatus.Lost, lostReason: "UNREACHABLE");
        await AddCustomerContactAsync(unreachable, ContactResult.Lost, Today);
        var planned = await AddInvitedAsync("CIF-C", CampaignContactStatus.NotContacted);
        (planned.NextStepType, planned.NextStepAt) = (ContactNextStep.CallBack, Clock.GetUtcNow().AddDays(-2));
        var waiting = await AddInvitedAsync("CIF-D", CampaignContactStatus.NotContacted);
        waiting.AssigneeEmployeeId = null;
        var agreed = await AddLeadAsync("CIF-E", CampaignContactStatus.Closed, WorkStatus.InProgress);
        await _db.SaveChangesAsync();
        await AddSubmissionAsync(await _db.Works.SingleAsync(w => w.Id == agreed.WorkId), 1, SubmissionStatus.Submitted);
        var campaigns = new CampaignService(_db, NullLogger<CampaignService>.Instance, Clock, CampaignTestAccess.All(_db));

        var weeks = await campaigns.GetWeeklyProgressAsync(_campaign.Id, _checkerAccount);
        Assert.Equal((5, 4, 1), (weeks.CustomerTotal, weeks.CustomerAssigned, weeks.CustomersWithoutHistory));
        Assert.Equal([(1, 1), (1, 1)], weeks.Weeks.Select(w => (w.Contacts, w.Reached)));

        var detail = await campaigns.GetCampaignByIdAsync(_campaign.Id, _checkerAccount);
        Assert.Equal(
            (5, 4, 2, 2),
            (detail.Metrics.CustomerTotal, detail.Metrics.CustomerAssigned, detail.Metrics.CustomerReached, detail.Metrics.CustomerHandled));
        Assert.True(detail.CanManage);
        var department = Assert.Single(detail.ByDepartment!);
        Assert.Equal((_department, 4, 2, 1), (department.DepartmentId, department.Assigned, department.Reached, department.Closed));
        var asManager = await new CampaignService(
                _db, NullLogger<CampaignService>.Instance, Clock, CampaignTestAccess.Dept(_db))
            .GetCampaignByIdAsync(_campaign.Id, _makerAccount);
        Assert.Null(asManager.ByDepartment);
        Assert.Equal(4, asManager.Metrics.CustomerAssigned);

        var service = new CampaignCustomerService(_db, CampaignTestAccess.All(_db), Clock, Options.Create(new SystemParametersOptions()));
        var list = await service.ListAsync(_campaign.Id, null, null, null, false, 1, 20, _checkerAccount, CustomerGroups.NotContacted);
        Assert.Equal("CIF-C", Assert.Single(list.Page.Items).CustomerCif);
        Assert.Equal((5, 4), (list.Summary.Filtered!.Total, list.Summary.Filtered.ByGroup.Sum(g => g.Count)));
        var person = Assert.Single(list.Summary.ByAssignee);
        Assert.Equal((_department, 2, 1, 1), (person.DepartmentId, person.Reached, person.AppointmentLate, person.Unattended));

        var all = (await service.ListAsync(_campaign.Id, null, null, null, false, 1, 20, _checkerAccount)).Page.Items.ToDictionary(c => c.CustomerCif!);
        Assert.Equal(new DateOnly(2026, 12, 28), DateOnly.FromDateTime(all["CIF-A"].LastContactAt!.Value.UtcDateTime));
        Assert.Equal((true, false, false), (all["CIF-A"].CanReassign, all["CIF-B"].CanReassign, all["CIF-D"].CanReassign));
        Assert.Equal((false, "SUBMISSION_PENDING"), (all["CIF-E"].CanReassign, all["CIF-E"].ReassignBlock));
        Assert.NotNull(all["CIF-E"].PendingSubmissionId);
        Assert.NotNull(all["CIF-E"].WorkCode);

        var lost = await service.ListAsync(
            _campaign.Id, null, null, null, false, 1, 20, _checkerAccount, departmentId: _department, lostReason: "UNREACHABLE");
        Assert.Equal("CIF-B", Assert.Single(lost.Page.Items).CustomerCif);
        Assert.Empty((await service.ListAsync(_campaign.Id, null, null, null, false, 1, 20, _checkerAccount, departmentId: _far.DepartmentId)).Page.Items);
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

        var list = await new CampaignCustomerService(_db, CampaignTestAccess.All(_db), Clock, Options.Create(new SystemParametersOptions()))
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

    // §4 · the panel of a work: codes for anyone who may open it, who ended it and why, risks only with risk_event:read.
    [PostgresFact]
    public async Task Detail_ShowsCodesClosingAndRisksByPermission()
    {
        var work = await AddWorkAsync("CIF-A", WorkStatus.Cancelled, outcome: WorkOutcome.Discontinued);
        await AddCodeAsync(work.Id, "GD-1", WorkTransactionStatus.NotMatched, "PRODUCT_MISMATCH");
        var now = Clock.GetUtcNow();
        _db.WorkActivities.Add(new WorkActivity
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            ActorEmployeeId = _maker.Id,
            Action = "STOPPED",
            Message = "Ngừng công việc",
            Detail = """{"outcome":"DISCONTINUED","reason":"Khách đổi kế hoạch"}""",
            CreatedAt = now,
        });
        foreach (var status in new[] { RiskEventStatus.Confirmed, RiskEventStatus.Dismissed })
        {
            _db.RiskEvents.Add(new RiskEvent
            {
                Id = Guid.NewGuid(),
                Code = $"R-{status}",
                EventType = "LATE",
                Description = "Trễ hạn",
                EmployeeId = _maker.Id,
                RecordedBy = _checker.Id,
                WorkId = work.Id,
                OccurredAt = now,
                RecordedAt = now,
                UpdatedAt = now,
                Severity = RiskEventSeverity.Low,
                Status = status,
                ConfirmedAt = status == RiskEventStatus.Confirmed ? now : null,
                ConfirmedPenalty = status == RiskEventStatus.Confirmed ? 1 : null,
                PenaltySource = status == RiskEventStatus.Confirmed ? "EVENT" : null,
            });
        }

        await _db.SaveChangesAsync();

        var own = (await Works(PermissionScopes.Own).GetByIdAsync(work.Id, _makerAccount))!;
        Assert.Equal("maker", own.Closing!.ByName);
        Assert.Equal("Khách đổi kế hoạch", own.Closing.Reason);
        var code = Assert.Single(own.Transactions!);
        Assert.Equal(("GD-1", "PRODUCT_MISMATCH", null), (code.TransactionCode, code.Reason, code.CoreWorkTypeName));
        Assert.Null(own.RiskEvents);

        var team = (await Works(PermissionScopes.Dept, new UserPermissionDto("risk_event", "read", "Dept")).GetByIdAsync(work.Id, _checkerAccount))!;
        Assert.Single(team.Transactions!);
        var risk = Assert.Single(team.RiskEvents!);
        Assert.Equal(("CONFIRMED", 1m), (risk.Status, risk.PenaltyPoints));
    }

    private static readonly IComparer<string?> NullsLast =
        Comparer<string?>.Create((a, b) => a is null ? (b is null ? 0 : 1) : b is null ? -1 : string.CompareOrdinal(a, b));

    private async Task<IReadOnlyList<string?>> MineAsync(MyCustomerFilterDto filter) =>
        (await Works("Own").GetMyCustomersAsync(_makerAccount, filter)).Page.Items.Select(c => c.CustomerCif).ToList();

    private WorkService Works(string scope, params UserPermissionDto[] grants) => new(
        _db, new UnitOfWork(_db), NullLogger<WorkService>.Instance, Clock, new FakePermissionService(scope, grants), new RecordingNotifier(),
        Options.Create(new SystemParametersOptions()));

    [PostgresFact]
    public async Task SubmittingWithCodesOnly_IsAllOrNothing_AndGivesTheLeadItsCif()
    {
        var other = await AddWorkAsync("CIF-Z", WorkStatus.InProgress);
        await AddCodeAsync(other.Id, "GD-TAKEN", WorkTransactionStatus.InReview);
        var lead = await AddLeadAsync(null, CampaignContactStatus.Closed, WorkStatus.InProgress, phone: "0900000009");
        var workId = lead.WorkId!.Value;

        await Assert.ThrowsAsync<BusinessRuleException>(() => SubmitCodesAsync(workId, "CIF-NEW", "GD-TAKEN"));
        Assert.False(await _db.ResultSubmissions.AnyAsync(s => s.WorkId == workId));
        Assert.Null((await _db.CampaignCustomers.AsNoTracking().SingleAsync(c => c.Id == lead.Id)).CustomerCif);

        await SubmitCodesAsync(workId, "CIF-NEW", "GD-NEW", " ");

        var work = await _db.Works.AsNoTracking().SingleAsync(w => w.Id == workId);
        Assert.Equal((WorkStatus.Submitted, "CIF-NEW"), (work.Status, work.CustomerCif));
        Assert.Equal("GD-NEW", (await _db.WorkTransactions.AsNoTracking().SingleAsync(c => c.WorkId == workId)).TransactionCode);
        Assert.Equal(1, await _db.ResultSubmissions.CountAsync(s => s.WorkId == workId));
    }

    private async Task SubmitCodesAsync(Guid workId, string? cif, params string[] codes)
    {
        _db.ChangeTracker.Clear();
        var metrics = await _db.WorkTypeKpis.Where(k => k.WorkTypeId == _workType)
            .Select(k => new SubmissionMetricInputDto(k.KpiDefinitionId, 1, null)).ToListAsync();
        var unitOfWork = new UnitOfWork(_db);
        var storage = new StorageService(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:EvidencePath"] = Path.GetTempPath() })
                .Build(),
            NullLogger<StorageService>.Instance);
        await new ResultSubmissionService(
            unitOfWork,
            storage,
            new WorkSubmissionValidator(unitOfWork, Clock),
            new EventBus(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), NullLogger<EventBus>.Instance),
            NullLogger<ResultSubmissionService>.Instance,
            Clock,
            new FakePermissionService(null),
            new WorkTransactionService(_db, Clock)).CreateSubmissionAsync(
                workId, _makerAccount, new CreateWorkSubmissionRequestDto { MetricItems = metrics, TransactionCodes = [.. codes], CustomerCif = cif });
        _db.ChangeTracker.Clear();
    }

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

    /// <summary>A customer still without a Work, held by "maker".</summary>
    private async Task<CampaignCustomer> AddInvitedAsync(
        string cif, CampaignContactStatus contact, bool? answered = null, string? lostReason = null)
    {
        var customer = new Customer { Id = Guid.NewGuid(), Cif = cif, FullName = $"Khách {cif}", CreatedAt = Clock.GetUtcNow(), UpdatedAt = Clock.GetUtcNow() };
        var lead = new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = _campaign.Id,
            CustomerId = customer.Id,
            CustomerCif = cif,
            CustomerName = customer.FullName,
            AssigneeEmployeeId = _maker.Id,
            AssignedAt = Clock.GetUtcNow(),
            ContactStatus = contact,
            CallAnswered = answered,
            LostReason = lostReason,
            UpdatedAt = Clock.GetUtcNow(),
        };
        _db.AddRange(customer, lead);
        await _db.SaveChangesAsync();
        return lead;
    }

    private async Task AddCustomerContactAsync(CampaignCustomer lead, string result, DateOnly day)
    {
        _db.CustomerContacts.Add(new CustomerContact
        {
            Id = Guid.NewGuid(),
            CustomerId = lead.CustomerId!.Value,
            EmployeeId = _maker.Id,
            Channel = ContactChannel.Call,
            ContactedAt = new DateTimeOffset(day.ToDateTime(new(9, 0)), TimeSpan.FromHours(7)).ToUniversalTime(),
            Results = [new CustomerContactResult { Id = Guid.NewGuid(), CampaignCustomerId = lead.Id, Result = result, LostReason = lead.LostReason }],
        });
        await _db.SaveChangesAsync();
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

    private async Task AddSubmissionAsync(Work work, int number, SubmissionStatus status, string? returnedFor = null)
    {
        var at = Clock.GetUtcNow().AddMinutes(++_codes);
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmitterEmployeeId = _maker.Id,
            SubmissionNo = number,
            SubmittedAt = at,
            UpdatedAt = at,
            Status = status,
        };
        if (returnedFor is not null)
        {
            submission.Verifications.Add(new Verification
            {
                Id = Guid.NewGuid(),
                VerifierEmployeeId = _checker.Id,
                RoundNo = 1,
                Comment = returnedFor,
                VerifiedAt = at,
                UpdatedAt = at,
                Decision = VerificationDecision.NeedMoreInfo,
            });
        }

        _db.ResultSubmissions.Add(submission);
        await _db.SaveChangesAsync();
    }

    private async Task AddCodeAsync(Guid workId, string code, string status, string? reason = null)
    {
        _db.WorkTransactions.Add(new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = workId,
            TransactionCode = code,
            Status = status,
            Reason = reason,
            CreatedAt = Clock.GetUtcNow(),
            UpdatedAt = Clock.GetUtcNow(),
        });
        await _db.SaveChangesAsync();
    }
}
