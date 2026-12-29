using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Work;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

/// <summary>Recording and taking back contacts (docs/api/WORK_CONTRACT.md §3.7). Business time starts at 10:00 on Monday 04/01/2027.</summary>
public sealed class WorkContactServiceTests : IDisposable
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);
    private static readonly DateTimeOffset Start = new(2027, 1, 4, 10, 0, 0, Vietnam);

    private readonly MovingClock _clock = new() { Now = Start };
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Employee _rm = NewEmployee("NV-01");
    private readonly Employee _other = NewEmployee("NV-02");
    private readonly WorkContactService _service;

    public WorkContactServiceTests()
    {
        _service = new WorkContactService(_db, new WorkTransactionService(_db, _clock), _clock);
    }

    public void Dispose() => _db.Dispose();

    private sealed class MovingClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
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

    private Work NewWork(WorkStatus status = WorkStatus.New) => new()
    {
        Id = Guid.NewGuid(),
        Code = Guid.NewGuid().ToString("N")[..10],
        Title = "Gọi khách",
        Description = "Mã KH: chưa có CIF, Tên KH: Khách A.",
        AssigneeEmployeeId = _rm.Id,
        CreatedBy = _rm.Id,
        Status = status,
    };

    private async Task<(Work Work, CampaignCustomer Customer)> SeedLeadAsync(string? cif = null)
    {
        var type = new WorkType { Id = Guid.NewGuid(), Code = "WT", Name = "Tiết kiệm", Status = RecordStatus.Active };
        var campaign = new BusinessCampaign { Id = Guid.NewGuid(), Code = "CD", Name = "Chiến dịch", Status = BusinessCampaignStatus.Running };
        var work = NewWork();
        work.BusinessCampaignId = campaign.Id;
        work.WorkTypeId = type.Id;
        work.CustomerCif = cif;
        var customer = new CampaignCustomer
        {
            Id = Guid.NewGuid(),
            BusinessCampaignId = campaign.Id,
            CustomerName = "Khách A",
            CustomerCif = cif,
            Phone = "0901234567",
            AssigneeEmployeeId = _rm.Id,
            WorkId = work.Id,
        };
        _db.AddRange(_rm, _other, type, campaign, work, customer,
            new CampaignWorkType { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, WorkTypeId = type.Id },
            new Participant { Id = Guid.NewGuid(), BusinessCampaignId = campaign.Id, EmployeeId = _rm.Id });
        await _db.SaveChangesAsync();
        return (work, customer);
    }

    private Task<WorkContactDto> RecordAsync(
        Work work, string channel, string result, WorkContactNextStepDto? next = null, string? note = null, string? lostReason = null)
    {
        _clock.Now += TimeSpan.FromSeconds(1);
        return _service.RecordAsync(work.Id, _rm.Id, new RecordWorkContactDto
        {
            Channel = channel,
            Result = result,
            NextStep = next,
            Note = note,
            LostReason = lostReason,
        });
    }

    private static WorkContactNextStepDto Meet(int day, int hour, int minute = 0) =>
        new("APPOINTMENT", new DateTimeOffset(2027, 1, day, hour, minute, 0, Vietnam));

    [Fact]
    public async Task ThreeMissedCalls_AreThreeEntries_AndThreeMissed()
    {
        var (work, customer) = await SeedLeadAsync();

        for (var i = 0; i < 3; i++)
        {
            await RecordAsync(work, "CALL", "NO_ANSWER");
        }

        Assert.Equal((CampaignContactStatus.Called, 3, false), (customer.ContactStatus, customer.MissedCallCount, customer.CallAnswered));
        Assert.Equal(WorkStatus.InProgress, work.Status);
        Assert.Equal(3, await _db.WorkActivities.CountAsync(a => a.WorkId == work.Id && a.Channel == "CALL" && a.ContactResult == "NO_ANSWER"));
    }

    [Fact]
    public async Task CustomerWhoWasMet_StaysMet()
    {
        var (work, customer) = await SeedLeadAsync();
        await RecordAsync(work, "MEETING", "TALKED");

        await RecordAsync(work, "CALL", "NO_ANSWER");
        Assert.Equal(CampaignContactStatus.Met, customer.ContactStatus);
        await RecordAsync(work, "CALL", "TALKED", Meet(6, 9));

        Assert.Equal(CampaignContactStatus.Met, customer.ContactStatus);
        Assert.Equal(("APPOINTMENT", Start.AddDays(2).AddHours(-1)), (work.NextStepType, work.NextStepAt));
    }

    [Fact]
    public async Task Appointment_LastsWhileItIsPlanned()
    {
        var (work, customer) = await SeedLeadAsync();
        Assert.Equal("APPOINTMENT_SET", (await RecordAsync(work, "CALL", "TALKED", Meet(5, 9))).ContactStatus);

        // Kept when nothing else is asked, also after a missed call.
        Assert.Equal("APPOINTMENT_SET", (await RecordAsync(work, "CALL", "NO_ANSWER")).ContactStatus);
        // Dropped on request.
        var dropped = await RecordAsync(work, "CALL", "TALKED", new WorkContactNextStepDto("NONE"));
        Assert.Equal(("CALLED", null), (dropped.ContactStatus, dropped.NextStepType));
        Assert.Null(customer.AppointmentAt);

        // Overdue: the next contact without a new meeting takes the customer back to called.
        await RecordAsync(work, "CALL", "TALKED", Meet(5, 9));
        _clock.Now = Start.AddDays(2);
        Assert.Equal(CampaignContactStatus.AppointmentSet, customer.ContactStatus);
        Assert.Equal("CALLED", (await RecordAsync(work, "CALL", "NO_ANSWER")).ContactStatus);
    }

    [Fact]
    public async Task Meeting_EndsThePlannedAppointment_ButNotACallBack()
    {
        var (work, _) = await SeedLeadAsync();
        await RecordAsync(work, "CALL", "TALKED", Meet(5, 9));
        Assert.Null((await RecordAsync(work, "MEETING", "TALKED")).NextStepType);

        await RecordAsync(work, "CALL", "TALKED", new("CALL_BACK", Start.AddDays(1)));
        Assert.Equal("CALL_BACK", (await RecordAsync(work, "MEETING", "TALKED")).NextStepType);
    }

    [Theory]
    [InlineData(5, 10, 15)] // not on the half hour
    [InlineData(5, 21, 0)] // after the last slot
    [InlineData(5, 6, 30)] // before the first slot
    [InlineData(3, 9, 0)] // yesterday
    [InlineData(4, 10, 0)] // right now
    public async Task Appointment_NeedsAFutureSlot(int day, int hour, int minute)
    {
        var (work, customer) = await SeedLeadAsync();

        await Assert.ThrowsAsync<ValidationException>(() => RecordAsync(work, "CALL", "TALKED", Meet(day, hour, minute)));

        Assert.Equal(CampaignContactStatus.NotContacted, customer.ContactStatus);
        Assert.Empty(_db.WorkActivities);
    }

    [Theory]
    [InlineData(7, 0)]
    [InlineData(20, 30)]
    public async Task Appointment_AcceptsTheFirstAndLastSlot(int hour, int minute)
    {
        var (work, _) = await SeedLeadAsync();
        Assert.Equal("APPOINTMENT_SET", (await RecordAsync(work, "MESSAGE", "TALKED", Meet(5, hour, minute))).ContactStatus);
    }

    [Theory]
    [InlineData("FAX", "TALKED", null, null)]
    [InlineData("CALL", "MAYBE", null, null)]
    [InlineData("CALL", "TALKED", "VISIT", null)]
    [InlineData("CALL", "NO_ANSWER", "APPOINTMENT", null)]
    [InlineData("CALL", "AGREED", "CALL_BACK", null)]
    [InlineData("CALL", "LOST", null, null)]
    [InlineData("CALL", "LOST", null, "OTHER")] // OTHER needs a note
    [InlineData("CALL", "TALKED", null, "REFUSED")]
    public async Task InvalidContact_IsRefused(string channel, string result, string? next, string? lostReason)
    {
        var (work, _) = await SeedLeadAsync();
        var step = next is null ? null : new WorkContactNextStepDto(next, Start.AddDays(1));
        await Assert.ThrowsAsync<ValidationException>(() => RecordAsync(work, channel, result, step, lostReason: lostReason));
    }

    [Fact]
    public async Task Agreed_WithoutCif_ThenTheFirstCodeNeedsOne()
    {
        var (work, customer) = await SeedLeadAsync();
        var agreed = await RecordAsync(work, "CALL", "AGREED");
        Assert.Equal(("CLOSED", "IN_PROGRESS"), (agreed.ContactStatus, agreed.WorkStatus));

        var transactions = new WorkTransactionService(_db, _clock);
        await Assert.ThrowsAsync<ValidationException>(() => transactions.AddAsync(work.Id, _rm.Id, new(["TX1"])));
        Assert.Empty(_db.WorkTransactions);

        var added = await transactions.AddAsync(work.Id, _rm.Id, new AddWorkTransactionsRequestDto(["TX1"], " kh-9 "));
        Assert.Equal("SUBMITTED", added.WorkStatus);
        Assert.Equal(("KH-9", "KH-9"), (customer.CustomerCif, work.CustomerCif));
        Assert.Equal((await _db.Customers.SingleAsync()).Id, work.CustomerId);
        Assert.Contains("Mã KH: KH-9,", work.Description, StringComparison.Ordinal);

        // With a code the customer can no longer be lost; without it they can.
        var refused = await Assert.ThrowsAsync<BusinessRuleException>(() => RecordAsync(work, "CALL", "LOST", lostReason: "REFUSED"));
        Assert.Equal(ErrorCodes.CampaignCustomerClosed, refused.ErrorCode);
        Assert.Equal("IN_PROGRESS", (await transactions.RemoveAsync(work.Id, added.Items[0].Id, _rm.Id)).WorkStatus);
        Assert.Equal(("LOST", "DONE"), await LostAsync());

        async Task<(string?, string)> LostAsync()
        {
            var lost = await RecordAsync(work, "CALL", "LOST", lostReason: "REFUSED");
            return (lost.ContactStatus, lost.WorkStatus);
        }
    }

    [Fact]
    public async Task AgreedCustomer_TakesNoOtherContact()
    {
        var (work, _) = await SeedLeadAsync("KH-1");
        await RecordAsync(work, "CALL", "AGREED");

        foreach (var result in new[] { "TALKED", "NO_ANSWER", "AGREED" })
        {
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => RecordAsync(work, "CALL", result));
            Assert.Equal((ErrorCodes.CampaignCustomerClosed, 409), (ex.ErrorCode, ex.StatusCode));
        }
    }

    [Theory]
    [InlineData("NO_ANSWER", null)]
    [InlineData("TALKED", null)]
    [InlineData("AGREED", null)]
    [InlineData("LOST", "UNREACHABLE")]
    public async Task Undo_RestoresEverything_OnlyOnce(string result, string? lostReason)
    {
        var (work, customer) = await SeedLeadAsync();
        await RecordAsync(work, "CALL", "NO_ANSWER");
        await RecordAsync(work, "CALL", "TALKED", Meet(5, 9));
        var before = Snapshot();

        var contact = await RecordAsync(
            work, "CALL", result, result == "TALKED" ? new WorkContactNextStepDto("NONE") : null, "Ghi chú", lostReason);
        Assert.NotEqual(before, Snapshot());
        _clock.Now += TimeSpan.FromMinutes(4);
        var undone = await _service.UndoAsync(work.Id, contact.ContactId, _rm.Id);

        Assert.Equal(before, Snapshot());
        Assert.Equal(("APPOINTMENT_SET", null), (undone.ContactStatus, undone.UndoUntil));
        Assert.NotNull((await _db.WorkActivities.SingleAsync(a => a.Id == contact.ContactId)).UndoneAt);
        Assert.Equal(1, await _db.WorkActivities.CountAsync(a => a.Action == "CONTACT_UNDONE"));
        await AssertNotUndoableAsync(work, contact.ContactId);

        object Snapshot() => (
            (work.Status, work.Outcome, work.CompletedAt, work.Description, work.NextStepType, work.NextStepAt),
            (customer.ContactStatus, customer.CallAnswered, customer.MissedCallCount, customer.AppointmentAt),
            (customer.MetAt, customer.ClosedWorkTypeId, customer.LostReason, customer.LostNote));
    }

    [Fact]
    public async Task Undo_IsForTheLatestOwnContact_WithinFiveMinutes()
    {
        var (work, _) = await SeedLeadAsync();
        var first = await RecordAsync(work, "CALL", "NO_ANSWER");
        var second = await RecordAsync(work, "CALL", "NO_ANSWER");

        await AssertNotUndoableAsync(work, first.ContactId);
        await Assert.ThrowsAsync<NotFoundException>(() => _service.UndoAsync(work.Id, second.ContactId, _other.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => _service.UndoAsync(work.Id, Guid.NewGuid(), _rm.Id));
        _clock.Now += TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1);
        await AssertNotUndoableAsync(work, second.ContactId);
    }

    [Fact]
    public async Task Undo_IsRefusedOnceACodeOrAResultExists()
    {
        var (work, _) = await SeedLeadAsync("KH-1");
        var agreed = await RecordAsync(work, "CALL", "AGREED");
        await new WorkTransactionService(_db, _clock).AddAsync(work.Id, _rm.Id, new(["TX1"]));

        await AssertNotUndoableAsync(work, agreed.ContactId);
    }

    [Fact]
    public async Task WorkOutsideACampaign_OnlyStarts()
    {
        var work = NewWork();
        _db.AddRange(_rm, _other, work);
        await _db.SaveChangesAsync();

        var contact = await RecordAsync(work, "CALL", "TALKED", new("SEND_DOCUMENTS", Start.AddDays(1)));
        Assert.Equal(("IN_PROGRESS", null, "SEND_DOCUMENTS"), (contact.WorkStatus, contact.ContactStatus, contact.NextStepType));
        await Assert.ThrowsAsync<ValidationException>(() => RecordAsync(work, "CALL", "AGREED"));
        await Assert.ThrowsAsync<ValidationException>(() => RecordAsync(work, "CALL", "LOST", lostReason: "REFUSED"));

        Assert.Equal("NEW", (await _service.UndoAsync(work.Id, contact.ContactId, _rm.Id)).WorkStatus);
        work.Status = WorkStatus.Done;
        await _db.SaveChangesAsync();
        Assert.Equal(ErrorCodes.WorkInvalidState, (await Assert.ThrowsAsync<BusinessRuleException>(() => RecordAsync(work, "CALL", "TALKED"))).ErrorCode);
    }

    [Fact]
    public async Task AnotherEmployeesWork_IsNotFound()
    {
        var (lead, _) = await SeedLeadAsync();
        var plain = NewWork();
        _db.Add(plain);
        await _db.SaveChangesAsync();

        foreach (var work in new[] { lead, plain })
        {
            await Assert.ThrowsAsync<NotFoundException>(
                () => _service.RecordAsync(work.Id, _other.Id, new RecordWorkContactDto { Channel = "CALL", Result = "TALKED" }));
        }
    }

    private async Task AssertNotUndoableAsync(Work work, Guid contactId)
    {
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => _service.UndoAsync(work.Id, contactId, _rm.Id));
        Assert.Equal((ErrorCodes.ContactUndoUnavailable, 409), (ex.ErrorCode, ex.StatusCode));
    }
}
