using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>Reading customers (docs/api/CUSTOMER_CARE_CONTRACT.md §3, §4.1-§4.3, §4.7). Today is Monday 18/01/2027.</summary>
public sealed class CustomerCareServiceTests : IDisposable
{
    private static readonly DateOnly Today = new(2027, 1, 18);

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Department _branch = NewDepartment("CN", DepartmentLevelType.Branch);
    private readonly Department _otherBranch = NewDepartment("CN-2", DepartmentLevelType.Branch);
    private readonly Employee _rm;
    private readonly Employee _colleague;
    private readonly Employee _stranger;
    private readonly WorkType _deposit = NewType("WT_TERM_DEPOSIT", "Gửi tiết kiệm");
    private readonly WorkType _card = NewType("WT_CARD", "Mở thẻ");
    private readonly BusinessCampaign _campaign;
    private readonly CustomerCareService _service;

    public CustomerCareServiceTests()
    {
        var room = NewDepartment("PKD", DepartmentLevelType.Department, _branch.Id);
        (_rm, _colleague, _stranger) = (NewEmployee("NV-01", room), NewEmployee("NV-02", room), NewEmployee("NV-03", _otherBranch));
        _campaign = NewCampaign("CD-01", BusinessCampaignStatus.Running);
        _db.AddRange(_branch, _otherBranch, room, _rm, _colleague, _stranger, _deposit, _card, _campaign);
        _db.Add(new CampaignWorkType { BusinessCampaignId = _campaign.Id, WorkTypeId = _deposit.Id });
        _service = Service("Own");
    }

    public void Dispose() => _db.Dispose();

    // §3 · the three ways a customer is mine; a closed invitation or work of someone else's customer is not one of them.
    [Fact]
    public async Task Mine_IsOwnedOrHasAnOpenInvitationOrAnOpenWork()
    {
        var owned = AddCustomer("Phụ trách", _rm);
        var invited = AddCustomer("Đang mời", _colleague);
        AddLead(invited, _rm);
        var working = AddCustomer("Có việc", _colleague);
        AddWork(working, _rm, WorkStatus.InProgress);
        var closed = AddCustomer("Đã xong", _colleague);
        AddLead(closed, _rm, CampaignContactStatus.Lost);
        AddWork(closed, _rm, WorkStatus.Done, WorkOutcome.Success);
        var ended = AddCustomer("Chiến dịch đã kết thúc", _colleague);
        AddLead(ended, _rm, campaign: AddCampaign("CD-00", BusinessCampaignStatus.Completed));

        var list = await ListAsync(CustomerCareViews.Everyone);

        Assert.Equal(new[] { owned.Id, invited.Id, working.Id }.Order(), list.Page.Items.Select(c => c.Id).Order());
    }

    // §4.1 · each reason, in order of urgency; N = 7 days means the reminder starts on day 8.
    [Fact]
    public async Task Today_GivesTheReason_MostUrgentFirst()
    {
        var silent = AddCustomer("D im lặng", _rm);
        AddLead(silent, _rm, CampaignContactStatus.Called);
        AddContact(silent, _rm, Today.AddDays(-8));
        var forgotten = AddCustomer("C chưa gọi", _rm);
        AddLead(forgotten, _rm, assigned: Today.AddDays(-10));
        var due = AddCustomer("B hẹn hôm nay", _rm);
        (due.NextStepType, due.NextStepAt) = (ContactNextStep.CallBack, At(Today, 20));
        var late = AddCustomer("A quá hẹn", _rm);
        var lead = AddLead(late, _rm, CampaignContactStatus.AppointmentSet);
        (lead.NextStepType, lead.NextStepAt) = (ContactNextStep.Appointment, At(Today.AddDays(-2), 9));
        var atLimit = AddCustomer("E đúng 7 ngày", _rm);
        AddLead(atLimit, _rm, assigned: Today.AddDays(-7));
        var planned = AddCustomer("F đã có lịch", _rm);
        AddLead(planned, _rm, assigned: Today.AddDays(-20));
        (planned.NextStepType, planned.NextStepAt) = (ContactNextStep.CallBack, At(Today.AddDays(1), 9));

        var list = await ListAsync();

        Assert.Equal(
            [(late.Id, "APPOINTMENT_LATE", 2), (due.Id, "APPOINTMENT_TODAY", 0), (forgotten.Id, "NOT_CONTACTED", 10), (silent.Id, "NO_FOLLOW_UP", 8)],
            list.Page.Items.Select(c => (c.Id, Assert.Single(c.Reasons).Code, c.Reasons[0].Days)));
        Assert.Equal(
            new Dictionary<string, int> { ["TODAY"] = 4, ["LATE"] = 1, ["DUE"] = 1, ["NEVER"] = 3, ["INVITING"] = 5, ["USING"] = 0, ["ALL"] = 6 },
            list.Counts);
    }

    // §3 · a colleague of the same branch: when, how and the result, not the note. Another branch: nothing. Undone: never.
    [Fact]
    public async Task LastContact_HidesTheNoteOfOthers_AndContactsOfOtherBranches()
    {
        var customer = AddCustomer("Khách A", _rm);
        AddContact(customer, _rm, Today.AddDays(-5), note: "Của tôi");
        AddContact(customer, _stranger, Today.AddDays(-1), note: "Chi nhánh khác");
        AddContact(customer, _rm, Today, note: "Ghi nhầm").UndoneAt = At(Today, 10);

        Assert.Equal("Của tôi", (await ListAsync(CustomerCareViews.Everyone)).Page.Items[0].LastContact!.Note);

        AddContact(customer, _colleague, Today.AddDays(-2), note: "Của đồng nghiệp", results: [ContactResult.NoAnswer, ContactResult.Agreed]);
        var last = (await ListAsync(CustomerCareViews.Everyone)).Page.Items[0].LastContact!;

        Assert.Equal((At(Today.AddDays(-2), 9), "CALL", "AGREED", null), (last.At, last.Channel, last.Result, last.Note));
    }

    // §4.1 · one row for a customer with an invitation, the work waiting for it, another work and a used service.
    [Fact]
    public async Task Row_ShowsInvitationsOpenWorksAndUsedServices()
    {
        var customer = AddCustomer("Khách A", _rm, "1000001");
        var lead = AddLead(customer, _rm, CampaignContactStatus.Called);
        lead.WorkId = AddWork(customer, _rm, WorkStatus.New, campaign: _campaign).Id;
        var card = AddWork(customer, _rm, WorkStatus.InProgress, type: _card);
        AddWork(customer, _colleague, WorkStatus.Submitted);
        AddWork(customer, _colleague, WorkStatus.Verified, type: _card);
        AddWork(customer, _rm, WorkStatus.Cancelled, WorkOutcome.CreatedByMistake);

        var row = Assert.Single((await ListAsync(CustomerCareViews.Using)).Page.Items);

        var invitation = Assert.Single(row.Invitations);
        Assert.Equal(
            (lead.Id, "CD-01", "Gửi tiết kiệm", "CALLED", "UNREACHED"),
            (invitation.CampaignCustomerId, invitation.CampaignCode, invitation.WorkTypeName, invitation.ContactStatus, invitation.Group));
        Assert.Equal(
            new[] { ((Guid?)card.Id, "NV-01"), (null, "NV-02") }.ToHashSet(), row.OpenWorks.Select(w => (w.WorkId, w.AssigneeName)).ToHashSet());
        Assert.Equal(["Mở thẻ"], row.UsedServices);
    }

    // §4.1 · filters: source, group, new and search. Counts follow them, sources do not.
    [Fact]
    public async Task Filters_ApplyToCounts_NotToSources()
    {
        var invited = AddCustomer("Khách A", _rm, "1000001");
        AddLead(invited, _rm, CampaignContactStatus.Called);
        var agreed = AddCustomer("Khách B", _rm, "1000002");
        AddLead(agreed, _rm, CampaignContactStatus.Closed);
        var outside = AddCustomer("Khách C", _rm);
        outside.Phone = "0901234567";

        var inCampaign = await FilterAsync(new() { View = "ALL", CampaignId = _campaign.Id });
        Assert.Equal((2, 2), (inCampaign.Page.TotalCount, inCampaign.Counts["ALL"]));
        Assert.Equal((13, false), (inCampaign.Campaign!.DaysLeft, inCampaign.Campaign.Ended));
        Assert.Equal(1, inCampaign.Campaign.ByGroup.Single(g => g.Status == "AGREED").Count);
        Assert.Equal((1, 2), (inCampaign.Sources.Outside, Assert.Single(inCampaign.Sources.Campaigns).Count));

        Assert.Equal(agreed.Id, Assert.Single((await FilterAsync(new() { View = "ALL", CampaignId = _campaign.Id, Group = "AGREED" })).Page.Items).Id);
        Assert.Equal(outside.Id, Assert.Single((await FilterAsync(new() { View = "ALL", OutsideCampaigns = true })).Page.Items).Id);
        Assert.Equal(outside.Id, Assert.Single((await FilterAsync(new() { View = "ALL", NewOnly = true })).Page.Items).Id);
        Assert.Equal(outside.Id, Assert.Single((await FilterAsync(new() { View = "ALL", Search = "0901 234" })).Page.Items).Id);
        Assert.Equal(invited.Id, Assert.Single((await FilterAsync(new() { View = "ALL", Search = "khách a" })).Page.Items).Id);
    }

    [Fact]
    public async Task InvalidFilters_AreRefused()
    {
        foreach (var filter in new CustomerCareFilterDto[]
        {
            new() { View = "SOON" }, new() { CampaignId = _campaign.Id, OutsideCampaigns = true }, new() { Group = "AGREED" },
        })
        {
            await Assert.ThrowsAsync<ValidationException>(() => FilterAsync(filter));
        }
    }

    // §3, §4.2 · someone else's customer is a 404 for an employee; the manager of the department reads it but cannot record a contact.
    [Fact]
    public async Task Detail_FollowsTheReadScope()
    {
        var customer = AddCustomer("Khách A", _colleague);
        AddLead(customer, _colleague);
        var far = AddCustomer("Chi nhánh khác", _stranger);
        await _db.SaveChangesAsync();

        foreach (var read in new Func<Task>[]
        {
            () => _service.GetAsync(customer.Id, _rm.Id),
            () => _service.GetTimelineAsync(customer.Id, _rm.Id, 1, 10),
            () => _service.GetServiceHistoryAsync(customer.Id, _rm.Id),
            () => _service.GetContactFormAsync(customer.Id, _rm.Id),
            () => Service("Dept").GetContactFormAsync(customer.Id, _rm.Id),
            () => Service("Branch").GetAsync(far.Id, _rm.Id),
            () => Service("Branch").GetAsync(Guid.NewGuid(), _rm.Id),
        })
        {
            await Assert.ThrowsAsync<NotFoundException>(read);
        }

        var seen = await Service("Dept").GetAsync(customer.Id, _rm.Id);
        Assert.Equal((_colleague.Id, "NV-02", false), (seen.Owner!.EmployeeId, seen.Owner.Name, seen.CanContact));
        Assert.Single(seen.Invitations);
        Assert.Equal("CD-01", Assert.Single(seen.Sources.Campaigns).Code);
        Assert.True((await _service.GetAsync(customer.Id, _colleague.Id)).CanContact);
    }

    // §3 · sharing a customer: the other employee's invitation stays theirs, and so do the id of their work and its code.
    [Fact]
    public async Task SharedCustomer_DoesNotShowTheInvitationOrTheWorkIdOfTheOther()
    {
        var customer = AddCustomer("Khách A", _rm, "1000001");
        AddLead(customer, _colleague);
        var theirs = AddWork(customer, _colleague, WorkStatus.InProgress, type: _card);
        _db.Add(new WorkTransaction { Id = Guid.NewGuid(), WorkId = theirs.Id, TransactionCode = "GD-1" });
        await _db.SaveChangesAsync();

        var detail = await _service.GetAsync(customer.Id, _rm.Id);
        Assert.Empty(detail.Invitations);
        Assert.Equal((null, "Mở thẻ", "NV-02"), (detail.OpenWorks[0].WorkId, detail.OpenWorks[0].WorkTypeName, detail.OpenWorks[0].AssigneeName));

        var service = Assert.Single((await _service.GetServiceHistoryAsync(customer.Id, _rm.Id)).Items);
        Assert.Equal(("Mở thẻ", "NV-02"), (service.WorkTypeName, service.HandledBy));
        Assert.Equal((null, null, null), (service.WorkId, service.TransactionCodes, service.Kpi));
    }

    // §4.2 · the latest first, in pages; undone contacts, prepared works and drafts are not events.
    [Fact]
    public async Task Timeline_MergesContactsWorksAndSubmissions()
    {
        var customer = AddCustomer("Khách A", _rm);
        var lead = AddLead(customer, _rm);
        lead.WorkId = AddWork(customer, _rm, WorkStatus.New, campaign: _campaign).Id;
        var card = AddWork(customer, _rm, WorkStatus.Submitted, type: _card);
        foreach (var (status, day) in new[] { (SubmissionStatus.Submitted, -1), (SubmissionStatus.Draft, 0) })
        {
            _db.Add(new ResultSubmission { Id = Guid.NewGuid(), WorkId = card.Id, SubmitterEmployeeId = _rm.Id, Status = status, SubmittedAt = At(Today.AddDays(day), 8) });
        }

        AddContact(customer, _rm, Today.AddDays(-2), note: "Của tôi").Results.First().CampaignCustomerId = lead.Id;
        AddContact(customer, _colleague, Today.AddDays(-4), note: "Của đồng nghiệp");
        AddContact(customer, _stranger, Today.AddDays(-5));
        AddContact(customer, _rm, Today).UndoneAt = At(Today, 10);
        await _db.SaveChangesAsync();

        var all = await _service.GetTimelineAsync(customer.Id, _rm.Id, 1, 10);
        Assert.Equal(
            [("RESULT_SUBMITTED", "NV-01", null), ("CONTACT", "NV-01", "Của tôi"), ("WORK_CREATED", "NV-01", null), ("CONTACT", "NV-02", null)],
            all.Items.Select(i => (i.Kind, i.EmployeeName, i.Note)));
        Assert.Equal(new CustomerTimelineResultDto("TALKED", "CD-01"), Assert.Single(all.Items[1].Results!));

        var second = await _service.GetTimelineAsync(customer.Id, _rm.Id, 2, 3);
        Assert.Equal((4, "NV-02"), (second.TotalCount, Assert.Single(second.Items).EmployeeName));
    }

    // §4.3, §5 · the form gives the locks the backend enforces, the services of my position, and only my open works.
    [Fact]
    public async Task ContactForm_GivesLocksServicesAndOpenWorks()
    {
        var customer = AddCustomer("Khách A", _rm);
        var lead = AddLead(customer, _rm);
        (lead.Note, lead.NextStepType, lead.NextStepAt) = ("Có sổ tiết kiệm", ContactNextStep.CallBack, At(Today.AddDays(1), 9));
        lead.WorkId = AddWork(customer, _rm, WorkStatus.New, campaign: _campaign).Id;
        var card = AddWork(customer, _rm, WorkStatus.InProgress, type: _card);
        AddWork(customer, _colleague, WorkStatus.Done, WorkOutcome.Success);
        _db.Add(new JobPositionWorkType { JobPositionId = _rm.JobPositionId, WorkTypeId = _card.Id });
        foreach (var day in Enumerable.Range(1, 4))
        {
            AddContact(customer, _rm, Today.AddDays(-day));
        }

        await _db.SaveChangesAsync();
        var form = await _service.GetContactFormAsync(customer.Id, _rm.Id);

        var invitation = Assert.Single(form.Invitations);
        Assert.Equal((lead.Id, "Có sổ tiết kiệm"), (invitation.Invitation.CampaignCustomerId, invitation.Note));
        string? Lock(string channel, string result) => invitation.Options.Single(o => o.Channel == channel && o.Result == result).LockReason;
        Assert.Equal(
            (null, "AGREE_NEEDS_TALK", "MEETING_NEEDS_APPOINTMENT"), (Lock("CALL", "AGREED"), Lock("MESSAGE", "AGREED"), Lock("MEETING", "TALKED")));
        Assert.Equal((3, true, "CALL_BACK"), (form.RecentContacts.Count, form.HasUsedServices, form.NextStep!.Type));
        Assert.Equal("WT_CARD", Assert.Single(form.WorkTypes).Code);
        Assert.Equal(card.Id, Assert.Single(form.OpenWorks).WorkId);
    }

    // §4.7 · the owner's name only within the branch; a phone shared with a CIF customer finds the one without.
    [Fact]
    public async Task Lookup_NamesTheOwnerOnlyWithinTheBranch()
    {
        AddCustomer("Của tôi", _rm, "MINE");
        AddCustomer("Đồng nghiệp", _colleague, "NEAR").Phone = "0912345678";
        AddCustomer("Chi nhánh khác", _stranger, "FAR");
        AddCustomer("Chưa có CIF", _rm).Phone = "0912345678";
        await _db.SaveChangesAsync();

        async Task<CustomerLookupResultDto> Find(string? cif, string? phone = null) => await _service.LookupAsync(_rm.Id, new(cif, phone));
        Assert.Equal(new(true, "NV-01", true), await Find(" mine "));
        Assert.Equal(new(true, "NV-02", false), await Find("NEAR"));
        Assert.Equal(new(true, null, false), await Find("FAR"));
        Assert.Equal(new(false, null, false), await Find("NONE"));
        Assert.Equal(new(true, "NV-01", true), await Find(null, "+84 912 345 678"));
        await Assert.ThrowsAsync<ValidationException>(() => Find(" "));
    }

    private CustomerCareService Service(string customerScope) => new(
        _db,
        new BusinessClockTimeProvider(Today),
        Options.Create(new SystemParametersOptions()),
        new FakePermissionService(
            "Own",
            new UserPermissionDto("customer", "read", customerScope, "CUSTOMER_READ"),
            new UserPermissionDto("customer", "contact", "Own", "CUSTOMER_CONTACT")));

    private Task<CustomerCareListDto> ListAsync(string? view = null) => FilterAsync(new CustomerCareFilterDto { View = view });

    private async Task<CustomerCareListDto> FilterAsync(CustomerCareFilterDto filter)
    {
        await _db.SaveChangesAsync();
        return await _service.GetMyCustomersAsync(_rm.Id, filter);
    }

    private Customer AddCustomer(string name, Employee? owner, string? cif = null)
    {
        var customer = new Customer { Id = Guid.NewGuid(), FullName = name, Cif = cif, Phone = cif is null ? $"09{_db.Customers.Local.Count:D8}" : null, OwnerEmployeeId = owner?.Id };
        _db.Add(customer);
        return customer;
    }

    private CampaignCustomer AddLead(
        Customer customer,
        Employee assignee,
        CampaignContactStatus status = CampaignContactStatus.NotContacted,
        DateOnly? assigned = null,
        BusinessCampaign? campaign = null)
    {
        var lead = new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = (campaign ?? _campaign).Id,
            CustomerId = customer.Id,
            CustomerName = customer.FullName!,
            AssigneeEmployeeId = assignee.Id,
            AssignedAt = At(assigned ?? Today.AddDays(-1), 9),
            ContactStatus = status,
        };
        _db.Add(lead);
        return lead;
    }

    private Work AddWork(
        Customer customer, Employee assignee, WorkStatus status, string? outcome = null, WorkType? type = null, BusinessCampaign? campaign = null)
    {
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = $"WRK-{_db.Works.Local.Count:D4}",
            Title = "Việc",
            WorkTypeId = (type ?? _deposit).Id,
            BusinessCampaignId = campaign?.Id,
            CustomerId = customer.Id,
            AssigneeEmployeeId = assignee.Id,
            CreatedBy = assignee.Id,
            Status = status,
            Outcome = outcome,
            AssignedAt = At(Today.AddDays(-3), 9),
        };
        _db.Add(work);
        return work;
    }

    private CustomerContact AddContact(Customer customer, Employee employee, DateOnly day, string? note = null, string[]? results = null)
    {
        var contact = new CustomerContact
        {
            Id = Guid.NewGuid(),
            CustomerId = customer.Id,
            EmployeeId = employee.Id,
            Channel = ContactChannel.Call,
            Note = note,
            ContactedAt = At(day, 9),
            Results = [.. (results ?? [ContactResult.Talked]).Select(r => new CustomerContactResult { Id = Guid.NewGuid(), Result = r })],
        };
        _db.Add(contact);
        return contact;
    }

    private BusinessCampaign AddCampaign(string code, BusinessCampaignStatus status)
    {
        var campaign = NewCampaign(code, status);
        _db.Add(campaign);
        return campaign;
    }

    private static BusinessCampaign NewCampaign(string code, BusinessCampaignStatus status) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = $"Chiến dịch {code}",
        Status = status,
        EndDate = new DateOnly(2027, 1, 31),
    };

    private static DateTimeOffset At(DateOnly day, int hour) => new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.FromHours(7)).ToUniversalTime();

    private static Department NewDepartment(string code, DepartmentLevelType level, Guid? parent = null) =>
        new() { Id = Guid.NewGuid(), Code = code, Name = code, LevelType = level, ParentDepartmentId = parent, Status = RecordStatus.Active };

    private static Employee NewEmployee(string code, Department department) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code}@g54.test",
        DepartmentId = department.Id,
        JobPositionId = Guid.NewGuid(),
        Status = EmployeeStatus.Active,
    };

    private static WorkType NewType(string code, string name) => new() { Id = Guid.NewGuid(), Code = code, Name = name, Status = RecordStatus.Active };
}
