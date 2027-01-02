using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Work;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>Contacts with a customer (docs/api/CUSTOMER_CARE_CONTRACT.md §4.4-§5). Business time starts at 10:00 on Monday 04/01/2027.</summary>
public sealed class CustomerContactServiceTests : IDisposable
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 10, 0, 0, Vietnam);
    private static readonly DateTimeOffset Tomorrow = new(2027, 1, 5, 9, 0, 0, Vietnam);
    private static readonly DateOnly Due = new(2027, 1, 29);

    private readonly MovingClock _clock = new() { Now = Start };
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Employee _rm = NewEmployee("NV-01");
    private readonly Employee _other = NewEmployee("NV-02");
    private readonly Customer _customer = new() { Id = Guid.NewGuid(), FullName = "Khách A", Phone = "0901234567" };
    private readonly WorkType _deposit = NewType("WT_TERM_DEPOSIT", "Gửi tiết kiệm");
    private readonly WorkType _card = NewType("WT_CARD", "Mở thẻ");
    private readonly WorkType _support = NewType("WT_SUPPORT", "Hỗ trợ khách hàng");
    private readonly CustomerContactService _service;

    public CustomerContactServiceTests()
    {
        _service = new CustomerContactService(_db, _clock);
        _other.JobPositionId = _rm.JobPositionId;
        _db.AddRange(_rm, _other, _customer, _deposit, _card, _support);
        _db.AddRange(new[] { _deposit, _card, _support }.Select(t => new JobPositionWorkType { JobPositionId = _rm.JobPositionId, WorkTypeId = t.Id }));
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    // §1, §4.4 · one save: the invitation closes, its work and the card work are created with their own deadlines.
    [Fact]
    public async Task Agreed_CreatesOneWorkPerService_OnlyTheInvitedOneInTheCampaign()
    {
        var lead = await LeadAsync();

        var saved = await RecordAsync(new()
        {
            Channel = "CALL",
            Results = [new(lead.Id, "AGREED")],
            Works = [new(lead.Id, null, Due), new(null, _card.Id, Due.AddDays(7))],
        });

        Assert.Equal("CLOSED", Assert.Single(saved.Invitations).ContactStatus);
        Assert.Equal(Start.AddMinutes(5), saved.UndoUntil);
        var invited = await _db.Works.SingleAsync(w => w.WorkTypeId == _deposit.Id);
        Assert.Equal(lead.BusinessCampaignId, invited.BusinessCampaignId);
        Assert.Equal(invited.Id, lead.WorkId);
        Assert.Equal((WorkStatus.InProgress, Due), (invited.Status, invited.PlannedEndDate));
        var card = await _db.Works.SingleAsync(w => w.WorkTypeId == _card.Id);
        Assert.Equal((null, WorkStatus.New, Due.AddDays(7)), (card.BusinessCampaignId, card.Status, card.PlannedEndDate));
        Assert.All(new[] { invited, card }, w => Assert.Equal((_customer.Id, saved.ContactId), (w.CustomerId, w.SourceContactId)));
        Assert.Equal(_rm.Id, _customer.OwnerEmployeeId);
    }

    // §5 · the steps, as the backend refuses them.
    [Theory]
    [InlineData(CampaignContactStatus.NotContacted, "MEETING", "TALKED", ContactSteps.MeetingNeedsAppointment)]
    [InlineData(CampaignContactStatus.Called, "MEETING", "AGREED", ContactSteps.MeetingNeedsAppointment)]
    [InlineData(CampaignContactStatus.NotContacted, "MESSAGE", "AGREED", ContactSteps.AgreeNeedsTalk)]
    public async Task SkippedStep_IsRefused_AndNothingIsSaved(CampaignContactStatus status, string channel, string result, string reason)
    {
        var lead = await LeadAsync(status);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => RecordAsync(new()
        {
            Channel = channel,
            Results = [new(lead.Id, result)],
            Works = result == "AGREED" ? [new(lead.Id, null, Due)] : null,
        }));

        Assert.Equal((ErrorCodes.ContactStepNotAllowed, 409), (ex.ErrorCode, ex.StatusCode));
        Assert.Equal($"{lead.Id}: {reason}", Assert.Single(ex.Errors!));
        Assert.Empty(_db.CustomerContacts);
    }

    // §5 · the steps that really happened in one contact are saved together; a phone agreement needs no meeting.
    [Fact]
    public async Task CallThenMeeting_MovesThroughTheSteps()
    {
        var lead = await LeadAsync();

        await RecordAsync(new() { Channel = "CALL", Results = [new(lead.Id, "TALKED")], NextStep = new("APPOINTMENT", Tomorrow) });
        Assert.Equal((CampaignContactStatus.AppointmentSet, Tomorrow.ToUniversalTime()), (lead.ContactStatus, lead.AppointmentAt));

        _clock.Now = Tomorrow.AddMinutes(30);
        await RecordAsync(new() { Channel = "MEETING", Results = [new(lead.Id, "TALKED")] });
        Assert.Equal((CampaignContactStatus.Met, null), (lead.ContactStatus, lead.NextStepType));
    }

    // §2.2 · two invitations: one contact in the history, a result for each.
    [Fact]
    public async Task TwoInvitations_ShareOneContact_WithTheirOwnResults()
    {
        var first = await LeadAsync();
        var second = await LeadAsync(type: _card);

        await RecordAsync(new()
        {
            Channel = "CALL",
            Results = [new(first.Id, "TALKED"), new(second.Id, "LOST", "REFUSED")],
            NextStep = new("CALL_BACK", Tomorrow),
        });

        Assert.Equal(2, (await _db.CustomerContacts.Include(c => c.Results).SingleAsync()).Results.Count);
        Assert.Equal((CampaignContactStatus.Called, "CALL_BACK"), (first.ContactStatus, first.NextStepType));
        Assert.Equal((CampaignContactStatus.Lost, "REFUSED", null), (second.ContactStatus, second.LostReason, second.NextStepType));
    }

    // §3 · someone else's customer and someone else's invitation are both a 404.
    [Fact]
    public async Task AnotherEmployee_SeesNeitherTheCustomerNorTheInvitation()
    {
        var lead = await LeadAsync();
        RecordCustomerContactDto request = new() { Channel = "CALL", Results = [new(lead.Id, "TALKED")] };

        await Assert.ThrowsAsync<NotFoundException>(() => _service.RecordAsync(_customer.Id, _other.Id, request));
        _customer.OwnerEmployeeId = _other.Id;
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => _service.RecordAsync(_customer.Id, _other.Id, request));
        Assert.Empty(_db.CustomerContacts);
    }

    [Fact]
    public async Task SecondSaveAfterAgreed_IsRefused()
    {
        var lead = await LeadAsync();
        RecordCustomerContactDto agreed = new() { Channel = "CALL", Results = [new(lead.Id, "AGREED")], Works = [new(lead.Id, null, Due)] };
        await RecordAsync(agreed);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => RecordAsync(agreed));

        Assert.Equal(ErrorCodes.CampaignCustomerClosed, ex.ErrorCode);
        Assert.Equal(1, await _db.Works.CountAsync());
    }

    // §4.5 · everything goes back; the created work is hidden as created by mistake, not deleted.
    [Fact]
    public async Task Undo_RestoresTheInvitation_AndClosesTheCreatedWork()
    {
        var lead = await LeadAsync(CampaignContactStatus.Called);
        await _service.SetNextStepAsync(_customer.Id, _rm.Id, new("CALL_BACK", Tomorrow));
        var saved = await RecordAsync(new()
        {
            Channel = "CALL",
            Results = [new(lead.Id, "AGREED")],
            Works = [new(lead.Id, null, Due)],
            CustomerCif = "1000001",
        });
        Assert.Equal(("1000001", "1000001"), (_customer.Cif, lead.CustomerCif));

        _clock.Now = Start.AddMinutes(5);
        await _service.UndoAsync(_customer.Id, saved.ContactId, _rm.Id);

        Assert.Equal((CampaignContactStatus.Called, "CALL_BACK", null), (lead.ContactStatus, lead.NextStepType, lead.WorkId));
        Assert.Equal((null, null), (_customer.Cif, lead.CustomerCif));
        var work = await _db.Works.SingleAsync();
        Assert.Equal((WorkStatus.Cancelled, WorkOutcome.CreatedByMistake), (work.Status, work.Outcome));
        Assert.NotNull((await _db.CustomerContacts.SingleAsync()).UndoneAt);
        await AssertNoUndoAsync(saved);
    }

    // §4.5 · the CIF belongs to a customer on record: everything moves there, and back again.
    [Fact]
    public async Task CifOfAKnownCustomer_MovesEverythingThere_AndUndoMovesItBack()
    {
        var known = new Customer { Id = Guid.NewGuid(), Cif = "1000002", FullName = "Khách A" };
        _db.Add(known);
        var lead = await LeadAsync();
        await RecordAsync(new() { Channel = "CALL", Results = [new(lead.Id, "TALKED")] });
        _clock.Now = Start.AddMinutes(1);

        var saved = await RecordAsync(new()
        {
            Channel = "CALL",
            Results = [new(lead.Id, "AGREED")],
            Works = [new(lead.Id, null, Due)],
            CustomerCif = "1000002",
        });
        Assert.Equal((known.Id, known.Id), (saved.CustomerId, lead.CustomerId));
        Assert.Equal(2, await _db.CustomerContacts.CountAsync(c => c.CustomerId == known.Id));

        await _service.UndoAsync(known.Id, saved.ContactId, _rm.Id);
        Assert.Equal((_customer.Id, null), (lead.CustomerId, lead.CustomerCif));
        Assert.Equal(2, await _db.CustomerContacts.CountAsync(c => c.CustomerId == _customer.Id));
    }

    [Fact]
    public async Task Undo_IsRefused_WhenLateOrTheWorkHasMoved()
    {
        var lead = await LeadAsync();
        var saved = await RecordAsync(new() { Channel = "CALL", Results = [new(lead.Id, "AGREED")], Works = [new(lead.Id, null, Due)] });

        var work = await _db.Works.SingleAsync();
        work.UpdatedAt = Start.AddMinutes(1);
        await _db.SaveChangesAsync();
        await AssertNoUndoAsync(saved);

        work.UpdatedAt = Start;
        await _db.SaveChangesAsync();
        _clock.Now = Start.AddMinutes(5).AddSeconds(1);
        await AssertNoUndoAsync(saved);
        Assert.Equal(WorkStatus.InProgress, work.Status);
    }

    // §5 · changing their mind ends the work; agreeing again goes on with the same one and a new deadline.
    [Fact]
    public async Task LostAfterAgreed_EndsTheWork_AndAgreeingAgainReopensIt()
    {
        var lead = await LeadAsync();
        await RecordAsync(new() { Channel = "CALL", Results = [new(lead.Id, "AGREED")], Works = [new(lead.Id, null, Due)] });
        await RecordAsync(new() { Channel = "CALL", Results = [new(lead.Id, "LOST", "REFUSED")] });
        var work = await _db.Works.SingleAsync();
        Assert.Equal((WorkStatus.Done, WorkOutcome.Refused), (work.Status, work.Outcome));

        lead.ContactStatus = CampaignContactStatus.Called;
        await _db.SaveChangesAsync();
        var again = await RecordAsync(new() { Channel = "CALL", Results = [new(lead.Id, "AGREED")], Works = [new(lead.Id, null, Due.AddDays(3))] });

        Assert.False(Assert.Single(again.Works).Created);
        Assert.Equal((WorkStatus.InProgress, null, Due.AddDays(3)), (work.Status, work.Outcome, work.PlannedEndDate));
    }

    // §4.4 · the services in use: help creates a support work once, outside campaigns; the open one is joined the next time.
    [Fact]
    public async Task NeedsSupport_CreatesOneSupportWork_ThenJoinsIt()
    {
        _customer.OwnerEmployeeId = _rm.Id;
        await _db.SaveChangesAsync();
        RecordCustomerContactDto request = new() { Channel = "CALL", Results = [new(null, "NEEDS_SUPPORT")], Works = [new(null, _support.Id, Due)] };

        Assert.True(Assert.Single((await RecordAsync(request)).Works).Created);
        Assert.False(Assert.Single((await RecordAsync(request)).Works).Created);

        Assert.Null((await _db.Works.SingleAsync()).BusinessCampaignId);
    }

    [Fact]
    public async Task ServiceOfAnOpenInvitation_IsRefusedAsAnotherService()
    {
        var lead = await LeadAsync();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => RecordAsync(new()
        {
            Channel = "CALL",
            Results = [new(lead.Id, "TALKED"), new(null, "WANTS_MORE")],
            Works = [new(null, _deposit.Id, Due)],
        }));

        Assert.Equal(ErrorCodes.CustomerServiceInvited, ex.ErrorCode);
    }

    // §4.6 · planning is not a contact; a meeting needs a call first.
    [Fact]
    public async Task NextStep_KeepsNotContacted_AndRefusesAMeeting()
    {
        var lead = await LeadAsync();

        await _service.SetNextStepAsync(_customer.Id, _rm.Id, new("CALL_BACK", Tomorrow));
        Assert.Equal((CampaignContactStatus.NotContacted, "CALL_BACK"), (lead.ContactStatus, lead.NextStepType));

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => _service.SetNextStepAsync(_customer.Id, _rm.Id, new("APPOINTMENT", Tomorrow)));
        Assert.Contains(ContactSteps.AppointmentNeedsCall, Assert.Single(ex.Errors!), StringComparison.Ordinal);

        await _service.SetNextStepAsync(_customer.Id, _rm.Id, new("NONE"));
        Assert.Null(lead.NextStepType);
    }

    public static TheoryData<RecordCustomerContactDto> InvalidRequests()
    {
        var lead = Guid.NewGuid();
        var type = Guid.NewGuid();
        return new()
        {
            new() { Channel = "FAX", Results = [new(null, "TALKED")] },
            new() { Channel = "CALL", Results = [] },
            new() { Channel = "CALL", Results = [new(null, "TALKED"), new(null, "NO_ANSWER")] },
            new() { Channel = "CALL", Results = [new(null, "AGREED")] },
            new() { Channel = "CALL", Results = [new(lead, "COMPLAINT")] },
            new() { Channel = "CALL", Results = [new(lead, "LOST")] },
            new() { Channel = "CALL", Results = [new(lead, "LOST", "OTHER")] },
            new() { Channel = "CALL", Results = [new(lead, "AGREED")] },
            new() { Channel = "CALL", Results = [new(lead, "AGREED")], Works = [new(lead, type, Due)] },
            new() { Channel = "CALL", Results = [new(null, "WANTS_MORE")], NextStep = new WorkContactNextStepDto("CALL_BACK", Tomorrow) },
            new() { Channel = "CALL", Results = [new(null, "TALKED")], CustomerCif = "1000001" },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task InvalidRequest_IsRefused(RecordCustomerContactDto request) =>
        await Assert.ThrowsAsync<ValidationException>(() => RecordAsync(request));

    [Fact]
    public async Task DueDateBeforeToday_IsRefused()
    {
        var lead = await LeadAsync();

        await Assert.ThrowsAsync<ValidationException>(() => RecordAsync(new()
        {
            Channel = "CALL",
            Results = [new(lead.Id, "AGREED")],
            Works = [new(lead.Id, null, new DateOnly(2027, 1, 3))],
        }));
    }

    private Task<CustomerContactDto> RecordAsync(RecordCustomerContactDto request) => _service.RecordAsync(_customer.Id, _rm.Id, request);

    private async Task AssertNoUndoAsync(CustomerContactDto saved)
    {
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _service.UndoAsync(saved.CustomerId, saved.ContactId, _rm.Id));
        Assert.Equal((ErrorCodes.ContactUndoUnavailable, 409), (ex.ErrorCode, ex.StatusCode));
    }

    private async Task<CampaignCustomer> LeadAsync(CampaignContactStatus status = CampaignContactStatus.NotContacted, WorkType? type = null)
    {
        var campaign = new BusinessCampaign
        {
            Id = Guid.NewGuid(),
            Code = $"CD-{(type ?? _deposit).Code}",
            Name = "Chiến dịch",
            Status = BusinessCampaignStatus.Running,
        };
        var lead = new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaign.Id,
            CustomerId = _customer.Id,
            CustomerName = "Khách A",
            Phone = _customer.Phone,
            AssigneeEmployeeId = _rm.Id,
            ContactStatus = status,
        };
        _db.AddRange(
            campaign,
            lead,
            new CampaignWorkType { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, WorkTypeId = (type ?? _deposit).Id },
            new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = _rm.Id });
        await _db.SaveChangesAsync();
        return lead;
    }

    private static Employee NewEmployee(string code) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code}@g54.test",
        DepartmentId = Guid.NewGuid(),
        JobPositionId = Guid.NewGuid(),
        Status = EmployeeStatus.Active,
    };

    private static WorkType NewType(string code, string name) => new() { Id = Guid.NewGuid(), Code = code, Name = name, Status = RecordStatus.Active };

    private sealed class MovingClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }
}
