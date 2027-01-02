using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Work;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace G54.BLL.Services;

/// <summary>
/// Records what happened when an employee contacted the customer of a work (docs/api/WORK_CONTRACT.md §3.7). Every contact adds
/// one entry to the activity log; the status of a campaign customer follows <see cref="ContactFlow"/>. The older
/// <c>PATCH /my-campaigns/.../contact</c> goes through <see cref="RecordForCustomerAsync"/> too.
/// </summary>
public sealed class WorkContactService(AppDbContext db, IWorkTransactionService transactions, TimeProvider time) : IWorkContactService
{
    internal static readonly TimeSpan UndoWindow = TimeSpan.FromMinutes(5);

    private const string ContactedAction = "CONTACTED";
    private const string UndoneAction = "CONTACT_UNDONE";
    private const string BeforeKey = "before";
    private const string AfterKey = "after";
    private const int MaxNoteLength = 1000;

    private static readonly JsonSerializerOptions StateJson = new() { Converters = { new JsonStringEnumConverter() } };

    private static readonly Dictionary<string, string> Channels = new(StringComparer.Ordinal)
    {
        [ContactChannel.Call] = "Gọi điện",
        [ContactChannel.Message] = "Nhắn tin",
        [ContactChannel.Meeting] = "Gặp trực tiếp",
    };

    private static readonly Dictionary<string, string> Results = new(StringComparer.Ordinal)
    {
        [ContactResult.NoAnswer] = "chưa liên lạc được",
        [ContactResult.Talked] = "đã trao đổi",
        [ContactResult.Agreed] = "khách đồng ý",
        [ContactResult.Lost] = "không thành công",
    };

    private static readonly Dictionary<string, string> NextSteps = new(StringComparer.Ordinal)
    {
        [ContactNextStep.CallBack] = "Gọi lại",
        [ContactNextStep.Appointment] = "Hẹn gặp",
        [ContactNextStep.SendDocuments] = "Gửi hồ sơ",
    };

    // How the Work of a lost customer ends (WORK_LIFECYCLE_CONTRACT.md §6): done when the customer gave an answer, stopped otherwise.
    private static readonly Dictionary<string, (WorkStatus Status, string Outcome)> LostOutcomes = new(StringComparer.Ordinal)
    {
        ["REFUSED"] = (WorkStatus.Done, WorkOutcome.Refused),
        ["ALREADY_HAS_PRODUCT"] = (WorkStatus.Done, WorkOutcome.Refused),
        ["UNREACHABLE"] = (WorkStatus.Cancelled, WorkOutcome.Unreachable),
        ["NOT_ELIGIBLE"] = (WorkStatus.Cancelled, WorkOutcome.NotEligible),
        ["OTHER"] = (WorkStatus.Cancelled, WorkOutcome.Discontinued),
    };

    /// <summary>One contact as reported. The codes, the CIF and the meeting time only come from the older route.</summary>
    internal sealed record Entry(string Result, string? Channel = null, string? Note = null)
    {
        public string? NextStepType { get; init; }

        public DateTimeOffset? NextStepAt { get; init; }

        public DateTimeOffset? MetAt { get; init; }

        public string? LostReason { get; init; }

        public IReadOnlyList<Guid> MistakenTransactionIds { get; init; } = [];

        public IReadOnlyList<string> TransactionCodes { get; init; } = [];

        public string? CustomerCif { get; init; }
    }

    /// <summary>Everything a contact may change, kept in the log entry so that it can be taken back.</summary>
    private sealed record State(
        WorkStatus WorkStatus,
        string? Outcome,
        DateTimeOffset? CompletedAt,
        string? Description,
        string? NextStepType,
        DateTimeOffset? NextStepAt,
        CampaignContactStatus? ContactStatus,
        bool? CallAnswered,
        int MissedCallCount,
        DateTimeOffset? AppointmentAt,
        DateTimeOffset? MetAt,
        Guid? ClosedWorkTypeId,
        string? LostReason,
        string? LostNote);

    public async Task<WorkContactDto> RecordAsync(
        Guid workId, Guid userId, RecordWorkContactDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (dto.Channel is null || !Channels.ContainsKey(dto.Channel))
        {
            throw new ValidationException($"channel phải là một trong: {string.Join(", ", Channels.Keys)}.");
        }

        if (dto.Result is null || !Results.ContainsKey(dto.Result))
        {
            throw new ValidationException($"result phải là một trong: {string.Join(", ", Results.Keys)}.");
        }

        if (dto.LostReason is not null && dto.Result != ContactResult.Lost)
        {
            throw new ValidationException("lostReason chỉ dùng khi result là LOST.");
        }

        if (dto.NextStep is { Type: null })
        {
            throw new ValidationException("nextStep.type là bắt buộc khi gửi nextStep.");
        }

        var entry = new Entry(dto.Result, dto.Channel, dto.Note)
        {
            NextStepType = dto.NextStep?.Type,
            NextStepAt = dto.NextStep?.At,
            LostReason = dto.LostReason,
        };
        var lead = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.WorkId == workId)
            .Select(c => new { c.Id, c.BusinessCampaignId })
            .FirstOrDefaultAsync(cancellationToken);
        if (lead is null)
        {
            return await RecordForWorkAsync(workId, userId, entry, cancellationToken);
        }

        var (customer, contact, _) = await RecordForCustomerAsync(lead.BusinessCampaignId, lead.Id, userId, entry, cancellationToken);
        return ToDto(contact!, customer.Work!, customer);
    }

    /// <summary>Records the contact on a campaign customer and its Work; the log entry is null only for a customer without a Work.</summary>
    internal async Task<(CampaignCustomer Customer, WorkActivity? Contact, Employee Employee)> RecordForCustomerAsync(
        Guid campaignId, Guid customerId, Guid userId, Entry entry, CancellationToken cancellationToken)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        var campaign = await db.BusinessCampaigns.FirstOrDefaultAsync(c => c.Id == campaignId, cancellationToken)
            ?? throw new NotFoundException("Chiến dịch", campaignId);

        // Locked before it is read, so a reassignment or another update of the same customer is seen here, not overwritten.
        await using var transaction = await CampaignCustomerService.LockAsync(db, customerId, cancellationToken);
        await LockWorkOfAsync(customerId, transaction is not null, cancellationToken);

        // Filter on campaign id, customer id and assignee together: a row from another campaign, or another
        // employee's row, must 404 rather than leak into this one (IDOR). Closing reconciles the codes, which reads
        // the product and the KPIs of the Work's type.
        var customer = await db.CampaignCustomers
            .Include(c => c.Work!.WorkType!.WorkTypeKpis).ThenInclude(k => k.KpiDefinition)
            .FirstOrDefaultAsync(
                c => c.Id == customerId && c.BusinessCampaignId == campaignId && c.AssigneeEmployeeId == employee.Id,
                cancellationToken)
            ?? throw new NotFoundException("Khách hàng chiến dịch", customerId);
        await EnsureCanContactAsync(campaign, customer, employee.Id, entry.Result, cancellationToken);

        var now = time.GetUtcNow();
        var note = NormalizeNote(entry);
        var work = customer.Work;
        var before = work is null ? null : Capture(work, customer);
        var plan = ContactFlow.NextPlan(PendingPlan(work), entry.Channel, entry.Result, entry.NextStepType, entry.NextStepAt, time.GetBusinessNow());
        var status = ContactFlow.NextStatus(customer.ContactStatus, entry.Channel, entry.Result, plan);

        WorkActivity? contact = null;
        if (entry.Result == ContactResult.Agreed)
        {
            await AgreeAsync(campaign, customer, entry, note, now, cancellationToken);
        }
        else if (entry.Result == ContactResult.Lost)
        {
            customer.LostReason = entry.LostReason;
            customer.LostNote = note;
            customer.ClosedWorkTypeId = null;
            contact = work is null ? null : await EndLeadWorkAsync(work, customer, employee.Id, entry.MistakenTransactionIds, now, cancellationToken);
        }
        else
        {
            customer.CallAnswered = entry.Result != ContactResult.NoAnswer;
            customer.MissedCallCount += entry is { Result: ContactResult.NoAnswer, Channel: ContactChannel.Call } ? 1 : 0;
            customer.AppointmentAt = plan is { Type: ContactNextStep.Appointment } meeting ? meeting.At : null;
            customer.MetAt = entry is { Result: ContactResult.Talked, Channel: ContactChannel.Meeting } ? entry.MetAt ?? time.GetBusinessNow().ToUniversalTime() : customer.MetAt;
        }

        customer.ContactStatus = status;
        customer.UpdatedAt = now;
        customer.UpdatedBy = userId;
        if (work is not null)
        {
            work.Status = status == CampaignContactStatus.Lost ? work.Status : WorkStatus.InProgress;
            contact = LogContact(contact, work, customer, employee.Id, entry, note, plan, before!, now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (entry.TransactionCodes.Count > 0)
            {
                await transactions.AddForLeadCloseAsync(work!, entry.TransactionCodes, cancellationToken);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "uq_campaign_customer_cif" })
        {
            throw CampaignLeadWork.CifTaken();
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return (customer, contact, employee);
    }

    public async Task<WorkContactDto> UndoAsync(Guid workId, Guid contactId, Guid userId, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);

        // Customer row before work row, the order recording a contact takes them in.
        await using var transaction = await RowLock.BeginAsync(
            db, $"SELECT 1 FROM campaign_customer WHERE work_id = {workId} FOR UPDATE", cancellationToken);
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work WHERE id = {workId} FOR UPDATE", cancellationToken);
        }

        var contact = await db.WorkActivities.Include(a => a.Work).FirstOrDefaultAsync(
            a => a.Id == contactId && a.WorkId == workId && a.ContactResult != null
                && a.ActorEmployeeId == employee.Id && a.Work.AssigneeEmployeeId == employee.Id,
            cancellationToken)
            ?? throw new NotFoundException("Lần liên hệ", contactId);
        var work = contact.Work;
        var customer = await db.CampaignCustomers.Include(c => c.BusinessCampaign).FirstOrDefaultAsync(c => c.WorkId == workId, cancellationToken);
        if (customer is not null)
        {
            EnsureRunning(customer.BusinessCampaign);
            await CampaignCustomerService.EnsureActiveParticipantAsync(db, customer.BusinessCampaignId, employee.Id, cancellationToken);
        }

        var now = time.GetUtcNow();
        if (await UndoableStateAsync(db, contact, work, customer?.ContactStatus, now, cancellationToken) is not { } before)
        {
            throw new BusinessRuleException(ErrorCodes.ContactUndoUnavailable, null, 409);
        }

        Restore(before, contact, work, customer);
        work.UpdatedAt = now;
        if (customer is not null)
        {
            customer.UpdatedAt = now;
            customer.UpdatedBy = userId;
        }

        contact.UndoneAt = now;
        db.WorkActivities.Add(new WorkActivity
        {
            Id = Guid.NewGuid(),
            WorkId = workId,
            ActorEmployeeId = employee.Id,
            Action = UndoneAction,
            Message = $"Hoàn tác lần liên hệ: {Results[contact.ContactResult!]}",
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return ToDto(contact, work, customer);
    }

    // Outside a campaign a contact only starts the work: how the work ends is decided when it is closed.
    private async Task<WorkContactDto> RecordForWorkAsync(Guid workId, Guid userId, Entry entry, CancellationToken cancellationToken)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        await using var transaction = await RowLock.BeginAsync(db, $"SELECT 1 FROM work WHERE id = {workId} FOR UPDATE", cancellationToken);
        var work = await db.Works.FirstOrDefaultAsync(w => w.Id == workId && w.AssigneeEmployeeId == employee.Id, cancellationToken)
            ?? throw new NotFoundException("Công việc", workId);
        if (entry.Result is ContactResult.Agreed or ContactResult.Lost)
        {
            throw new ValidationException("Công việc ngoài chiến dịch kết thúc bằng thao tác đóng công việc, không ghi AGREED hoặc LOST.");
        }

        if (work.Status is WorkStatus.Verified or WorkStatus.Done or WorkStatus.Cancelled)
        {
            throw new BusinessRuleException(ErrorCodes.WorkInvalidState, null, 409);
        }

        var now = time.GetUtcNow();
        var note = NormalizeNote(entry);
        var before = Capture(work, null);
        var plan = ContactFlow.NextPlan(PendingPlan(work), entry.Channel, entry.Result, entry.NextStepType, entry.NextStepAt, time.GetBusinessNow());
        work.Status = work.Status == WorkStatus.New ? WorkStatus.InProgress : work.Status;
        var contact = LogContact(null, work, null, employee.Id, entry, note, plan, before, now);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return ToDto(contact, work, null);
    }

    private async Task EnsureCanContactAsync(
        BusinessCampaign campaign, CampaignCustomer customer, Guid employeeId, string result, CancellationToken cancellationToken)
    {
        EnsureRunning(campaign);

        // The one way out of a final result: a customer who agreed but has no transaction yet may still change their mind.
        var canStillBeLost = result == ContactResult.Lost
            && customer is { ContactStatus: CampaignContactStatus.Closed, WorkId: { } workId }
            && !await db.WorkTransactions.AnyAsync(t => t.WorkId == workId && t.Reason != WorkTransactionReason.EnteredByMistake, cancellationToken);
        if (CampaignCustomerService.IsFinal(customer.ContactStatus) && !canStillBeLost)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignCustomerClosed, null, 409);
        }

        await CampaignCustomerService.EnsureActiveParticipantAsync(db, campaign.Id, employeeId, cancellationToken);
    }

    private async Task AgreeAsync(
        BusinessCampaign campaign, CampaignCustomer customer, Entry entry, string? note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var workType = await CampaignCustomerService.LoadActiveWorkTypeAsync(db, campaign.Id, cancellationToken);
        var work = customer.Work ?? throw new NotFoundException("Công việc của khách hàng chiến dịch", customer.Id);
        if (entry.TransactionCodes.Count > 0 && customer.CustomerCif is null)
        {
            await CampaignLeadWork.AssignCifAsync(db, customer, work, entry.CustomerCif, cancellationToken);
        }

        customer.ClosedWorkTypeId = workType.Id;
        work.Description = CampaignLeadWork.Description(campaign, customer, workType, note);
        work.UpdatedAt = now;
    }

    private async Task<WorkActivity> EndLeadWorkAsync(
        Work work,
        CampaignCustomer customer,
        Guid actorId,
        IReadOnlyList<Guid> mistakenTransactionIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var ended = EndLostWork(work, customer, actorId, now, mistakenTransactionIds);
        await WorkService.MarkMistakenAsync(db, work.Id, mistakenTransactionIds, now, cancellationToken);
        return ended;
    }

    /// <summary>Ends the Work of a customer who is lost, as the reason says; refused while a submitted result is open.</summary>
    internal static WorkActivity EndLostWork(
        Work work, CampaignCustomer customer, Guid actorId, DateTimeOffset now, IReadOnlyList<Guid>? mistakenTransactionIds = null)
    {
        // The rule of Cancel, not of Close or Stop: a submitted result has to be settled first.
        if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Cancel, out _))
        {
            throw new BusinessRuleException(ErrorCodes.WorkInvalidState, null, 409);
        }

        (work.Status, work.Outcome) = LostOutcomes[customer.LostReason!];
        work.CompletedAt = now;
        return WorkService.EndedActivity(work, actorId, customer.LostReason, customer.LostNote, mistakenTransactionIds ?? [], now);
    }

    /// <summary>Stores the plan on the work and adds the log entry: <paramref name="ended"/> when the contact ended the work, a plain one otherwise.</summary>
    private WorkActivity LogContact(
        WorkActivity? ended,
        Work work,
        CampaignCustomer? customer,
        Guid actorId,
        Entry entry,
        string? note,
        ContactFlow.Plan? plan,
        State before,
        DateTimeOffset now)
    {
        work.NextStepType = plan?.Type;
        work.NextStepAt = plan?.At;
        work.UpdatedAt = now;

        var contact = ended ?? new WorkActivity
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            ActorEmployeeId = actorId,
            Action = ContactedAction,
            Message = Describe(entry, note, plan),
            CreatedAt = now,
        };
        contact.Channel = entry.Channel;
        contact.ContactResult = entry.Result;
        contact.NextAppointmentAt = plan is { Type: ContactNextStep.Appointment } meeting ? meeting.At : null;

        var detail = contact.Detail is null ? [] : JsonNode.Parse(contact.Detail)!.AsObject();
        detail[BeforeKey] = JsonSerializer.SerializeToNode(before, StateJson);
        detail[AfterKey] = JsonSerializer.SerializeToNode(Capture(work, customer), StateJson);
        contact.Detail = detail.ToJsonString();
        db.WorkActivities.Add(contact);
        return contact;
    }

    /// <summary>Whether the author may still take <paramref name="contact"/> back, as shown on the work detail.</summary>
    internal static async Task<bool> IsUndoableAsync(
        AppDbContext db, WorkActivity contact, Work work, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var contactStatus = await CampaignLeadWork.LeadStatusAsync(db.CampaignCustomers, work.Id, cancellationToken);
        return await UndoableStateAsync(db, contact, work, contactStatus, now, cancellationToken) is not null;
    }

    /// <summary>The state to go back to, or null when the contact can no longer be taken back.</summary>
    private static async Task<State?> UndoableStateAsync(
        AppDbContext db, WorkActivity contact, Work work, CampaignContactStatus? contactStatus, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (contact.UndoneAt is not null || now - contact.CreatedAt > UndoWindow || contact.Detail is null)
        {
            return null;
        }

        var detail = JsonNode.Parse(contact.Detail)!;
        var before = detail[BeforeKey].Deserialize<State>(StateJson);
        var after = detail[AfterKey].Deserialize<State>(StateJson);
        if (after is null || after.WorkStatus != work.Status || after.Outcome != work.Outcome || after.ContactStatus != contactStatus)
        {
            return null;
        }

        var hasLaterChange =
            await db.WorkActivities.AnyAsync(a => a.WorkId == work.Id && a.ContactResult != null && a.CreatedAt > contact.CreatedAt, cancellationToken)
            || await db.WorkTransactions.AnyAsync(t => t.WorkId == work.Id && t.UpdatedAt >= contact.CreatedAt, cancellationToken)
            || await db.ResultSubmissions.AnyAsync(s => s.WorkId == work.Id && s.UpdatedAt >= contact.CreatedAt, cancellationToken);
        return hasLaterChange ? null : before;
    }

    private static void Restore(State before, WorkActivity contact, Work work, CampaignCustomer? customer)
    {
        work.Status = before.WorkStatus;
        work.Outcome = before.Outcome;
        work.CompletedAt = before.CompletedAt;
        work.NextStepType = before.NextStepType;
        work.NextStepAt = before.NextStepAt;
        if (contact.ContactResult == ContactResult.Agreed)
        {
            work.Description = before.Description;
        }

        if (customer is null)
        {
            return;
        }

        customer.ContactStatus = before.ContactStatus!.Value;
        customer.CallAnswered = before.CallAnswered;
        customer.MissedCallCount = before.MissedCallCount;
        customer.AppointmentAt = before.AppointmentAt;
        customer.MetAt = before.MetAt;
        customer.ClosedWorkTypeId = before.ClosedWorkTypeId;
        customer.LostReason = before.LostReason;
        customer.LostNote = before.LostNote;
    }

    private static State Capture(Work work, CampaignCustomer? customer) => new(
        work.Status,
        work.Outcome,
        work.CompletedAt,
        work.Description,
        work.NextStepType,
        work.NextStepAt,
        customer?.ContactStatus,
        customer?.CallAnswered,
        customer?.MissedCallCount ?? 0,
        customer?.AppointmentAt,
        customer?.MetAt,
        customer?.ClosedWorkTypeId,
        customer?.LostReason,
        customer?.LostNote);

    private static ContactFlow.Plan? PendingPlan(Work? work) =>
        work is { NextStepType: { } type, NextStepAt: { } at } ? new ContactFlow.Plan(type, at) : null;

    private static string? NormalizeNote(Entry entry)
    {
        var note = string.IsNullOrWhiteSpace(entry.Note) ? null : entry.Note.Trim();
        if (note?.Length > MaxNoteLength)
        {
            throw new ValidationException($"Trường note tối đa {MaxNoteLength} ký tự.");
        }

        if (entry.Result == ContactResult.Lost)
        {
            if (!CampaignCustomerService.LostReasons.Contains(entry.LostReason ?? string.Empty))
            {
                throw new ValidationException("Trường lostReason là bắt buộc và phải hợp lệ khi trạng thái là LOST.");
            }

            if (note is null && entry.LostReason == "OTHER")
            {
                throw new ValidationException("Trường note là bắt buộc khi lostReason là OTHER.");
            }
        }

        return note;
    }

    private static string Describe(Entry entry, string? note, ContactFlow.Plan? plan)
    {
        var message = entry.Channel is null ? $"Liên hệ: {Results[entry.Result]}" : $"{Channels[entry.Channel]}: {Results[entry.Result]}";
        if (plan is { } next)
        {
            var at = next.At.ToOffset(TimeProviderExtensions.BusinessUtcOffset).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
            message += $". {NextSteps[next.Type]} {at}";
        }

        return note is null ? message : $"{message}. {note}";
    }

    private static void EnsureRunning(BusinessCampaign campaign)
    {
        if (campaign.Status != BusinessCampaignStatus.Running)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignNotRunning, null, 409);
        }
    }

    // After the customer row, so a code added to the Work at the same moment is either seen here or refused there.
    private async Task LockWorkOfAsync(Guid customerId, bool isRelational, CancellationToken cancellationToken)
    {
        if (isRelational)
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM work WHERE id = (SELECT work_id FROM campaign_customer WHERE id = {customerId}) FOR UPDATE", cancellationToken);
        }
    }

    private async Task<Employee> ResolveEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        await CampaignCustomerService.ResolveEmployeeAsync(db, userId, cancellationToken)
        ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

    private static WorkContactDto ToDto(WorkActivity contact, Work work, CampaignCustomer? customer) => new(
        contact.Id,
        work.Id,
        work.Status.ToEnumString(),
        customer?.ContactStatus.ToEnumString(),
        customer?.MissedCallCount,
        work.NextStepType,
        work.NextStepAt,
        contact.UndoneAt is null ? contact.CreatedAt + UndoWindow : null);
}
