using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Work;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace G54.BLL.Services;

/// <summary>
/// One contact with a customer: a result per invitation, and a Work per service the customer agreed to or asked for, all saved
/// together. The status of an invitation follows <see cref="ContactFlow"/>; <see cref="ContactSteps"/> refuses a skipped step.
/// </summary>
public sealed partial class CustomerContactService(AppDbContext db, TimeProvider time) : ICustomerContactService
{
    private const string SupportTypeCode = "WT_SUPPORT";
    private const string ComplaintTypeCode = "WT_COMPLAINT";
    private const int MaxNoteLength = 500;
    private const int MaxCifLength = 50;

    internal static readonly string[] Channels = [ContactChannel.Call, ContactChannel.Message, ContactChannel.Meeting];
    internal static readonly string[] InvitationResults = [ContactResult.NoAnswer, ContactResult.Talked, ContactResult.Agreed, ContactResult.Lost];
    private static readonly string[] ServiceResults =
        [ContactResult.NoAnswer, ContactResult.Talked, ContactResult.WantsMore, ContactResult.NeedsSupport, ContactResult.Complaint];

    public Task<CustomerContactDto> RecordAsync(
        Guid customerId, Guid userId, RecordCustomerContactDto dto, CancellationToken cancellationToken = default) =>
        RecordAsync(customerId, userId, dto, null, cancellationToken);

    /// <param name="beforeCommit">What else has to be saved with the contact, or nothing is.</param>
    internal async Task<CustomerContactDto> RecordAsync(
        Guid customerId, Guid userId, RecordCustomerContactDto dto, Func<Task>? beforeCommit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var results = ValidateRequest(dto);
        var note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note.Trim();
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);

        await using var transaction = await LockAsync(customerId, cancellationToken);
        var loaded = await LoadAsync(customerId, employee.Id, cancellationToken);
        var (customer, leads, works) = loaded;
        var before = Capture(customer, leads, works);

        // PostgreSQL keeps microseconds; the undo compares these times with what was stored.
        var utcNow = time.GetUtcNow();
        var now = utcNow.AddTicks(-(utcNow.Ticks % TimeSpan.TicksPerMicrosecond));
        var contact = new CustomerContact
        {
            Id = Guid.NewGuid(),
            CustomerId = customer.Id,
            EmployeeId = employee.Id,
            Channel = dto.Channel,
            Note = note,
            ContactedAt = now,
        };

        ContactFlow.Plan? plan = null;
        foreach (var line in results)
        {
            contact.Results.Add(new CustomerContactResult
            {
                Id = Guid.NewGuid(),
                CampaignCustomerId = line.CampaignCustomerId,
                Result = line.Result!,
                LostReason = line.LostReason,
            });
            if (line.CampaignCustomerId is not { } leadId)
            {
                // The plan of a contact about an invitation belongs to that invitation.
                if (!results.Any(r => r.CampaignCustomerId is not null && IsOpenResult(r.Result!)))
                {
                    plan = NextPlan(customer.NextStepType, customer.NextStepAt, dto, IsOpenResult(line.Result!) ? line.Result! : ContactResult.Talked);
                    (customer.NextStepType, customer.NextStepAt) = (plan?.Type, plan?.At);
                }

                continue;
            }

            var lead = leads.Find(l => l.Id == leadId && l.AssigneeEmployeeId == employee.Id)
                ?? throw new NotFoundException("Lời mời", leadId);
            var leadPlan = await ApplyResultAsync(lead, works, line, dto, note, employee.Id, now, cancellationToken);
            plan ??= leadPlan;
            (lead.UpdatedAt, lead.UpdatedBy) = (now, userId);
        }

        (contact.NextStepType, contact.NextStepAt) = (plan?.Type, plan?.At);
        List<Guid> movedContacts = [];
        if (!string.IsNullOrWhiteSpace(dto.CustomerCif))
        {
            (customer, movedContacts) = await AssignCifAsync(customer, leads, works, dto.CustomerCif, cancellationToken);
            contact.CustomerId = customer.Id;
        }

        db.CustomerContacts.Add(contact);
        var saved = await CreateWorksAsync(loaded with { Customer = customer }, results, dto.Works ?? [], contact, employee, now, cancellationToken);
        customer.OwnerEmployeeId ??= employee.Id;
        contact.UndoState = SerializeUndo(before, Capture(customer, leads, works), customerId, movedContacts, saved);
        await SaveAsync(transaction, cancellationToken, beforeCommit);

        return new CustomerContactDto(
            customer.Id, contact.Id, now + WorkContactService.UndoWindow, StatusesOf(leads, results), saved, ToDto(plan));
    }

    public async Task<CustomerNextStepDto> SetNextStepAsync(
        Guid customerId, Guid userId, SetCustomerNextStepDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (dto.Type is null)
        {
            throw new ValidationException("type là bắt buộc.");
        }

        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        await using var transaction = await LockAsync(customerId, cancellationToken);
        var (customer, leads, _) = await LoadAsync(customerId, employee.Id, cancellationToken);
        var open = leads.FindAll(l => IsOpenInvitation(l) && l.AssigneeEmployeeId == employee.Id);
        if (dto.CampaignCustomerIds is { Count: > 0 } ids)
        {
            var missing = ids.Where(id => !open.Exists(l => l.Id == id)).ToList();
            if (missing.Count > 0)
            {
                throw new NotFoundException("Lời mời", missing[0]);
            }

            open = open.FindAll(l => ids.Contains(l.Id));
        }

        var plan = ContactFlow.NextPlan(null, null, ContactResult.Talked, dto.Type, dto.At, time.GetBusinessNow());
        var now = time.GetUtcNow();
        foreach (var lead in open)
        {
            await CampaignCustomerService.EnsureActiveParticipantAsync(db, lead.BusinessCampaignId, employee.Id, cancellationToken);
            if (lead.ContactStatus == CampaignContactStatus.NotContacted && plan?.Type == ContactNextStep.Appointment)
            {
                throw StepNotAllowed(lead.Id, ContactSteps.AppointmentNeedsCall);
            }

            // Planning is not a contact: a customer nobody has contacted yet stays so.
            lead.ContactStatus = lead.ContactStatus == CampaignContactStatus.NotContacted
                ? lead.ContactStatus
                : ContactFlow.NextStatus(lead.ContactStatus, null, ContactResult.Talked, plan);
            SetPlan(lead, plan);
            (lead.UpdatedAt, lead.UpdatedBy) = (now, userId);
        }

        if (open.Count == 0)
        {
            (customer.NextStepType, customer.NextStepAt, customer.UpdatedAt) = (plan?.Type, plan?.At, now);
        }

        await SaveAsync(transaction, cancellationToken);
        return new CustomerNextStepDto(
            customer.Id, ToDto(plan), open.ConvertAll(l => new CustomerInvitationStatusDto(l.Id, l.ContactStatus.ToEnumString())));
    }

    private async Task<ContactFlow.Plan?> ApplyResultAsync(
        CampaignCustomer lead,
        List<Work> works,
        CustomerContactResultDto line,
        RecordCustomerContactDto dto,
        string? note,
        Guid employeeId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var (result, channel) = (line.Result!, dto.Channel!);
        if (lead.BusinessCampaign.Status != BusinessCampaignStatus.Running)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignNotRunning, null, 409);
        }

        var work = works.Find(w => w.Id == lead.WorkId);

        // The one way out of a final result: a customer who agreed but has no transaction yet may still change their mind.
        var changesMind = result == ContactResult.Lost && lead.ContactStatus == CampaignContactStatus.Closed && work is not null
            && !await db.WorkTransactions.AnyAsync(
                t => t.WorkId == work.Id && t.Reason != WorkTransactionReason.EnteredByMistake, cancellationToken);
        if (CampaignCustomerService.IsFinal(lead.ContactStatus) && !changesMind)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignCustomerClosed, null, 409);
        }

        await CampaignCustomerService.EnsureActiveParticipantAsync(db, lead.BusinessCampaignId, employeeId, cancellationToken);
        var hasTalked = await HasTalkedAsync(db, lead, cancellationToken);
        if (ContactSteps.LockReason(lead.ContactStatus, channel, result, dto.NextStep?.Type, hasTalked) is { } reason)
        {
            throw StepNotAllowed(lead.Id, reason);
        }

        var plan = IsOpenResult(result) ? NextPlan(lead.NextStepType, lead.NextStepAt, dto, result) : null;
        lead.ContactStatus = ContactFlow.NextStatus(lead.ContactStatus, channel, result, plan);
        SetPlan(lead, plan);
        if (result == ContactResult.Lost)
        {
            (lead.LostReason, lead.LostNote, lead.ClosedWorkTypeId) = (line.LostReason, note, null);
            if (work is not null && IsOpenWork(work))
            {
                db.WorkActivities.Add(WorkContactService.EndLostWork(work, lead, employeeId, now));
            }
        }
        else if (IsOpenResult(result))
        {
            lead.CallAnswered = result == ContactResult.Talked;
            lead.MissedCallCount += result == ContactResult.NoAnswer && channel == ContactChannel.Call ? 1 : 0;
            lead.MetAt = result == ContactResult.Talked && channel == ContactChannel.Meeting ? now : lead.MetAt;
        }

        return plan;
    }

    private async Task<List<CustomerContactCreatedWorkDto>> CreateWorksAsync(
        Loaded loaded,
        IReadOnlyList<CustomerContactResultDto> results,
        IReadOnlyList<CustomerContactWorkDto> lines,
        CustomerContact contact,
        Employee employee,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var (customer, leads, works) = loaded;
        var today = time.GetBusinessToday();
        if (lines.Any(l => l.DueDate is not { } due || due < today))
        {
            throw new ValidationException("Mỗi công việc cần hạn hoàn thành (dueDate), không trước hôm nay.");
        }

        var typeIds = lines.Where(l => l.WorkTypeId is not null).Select(l => l.WorkTypeId!.Value).ToList();
        var types = await db.WorkTypes.Where(t => typeIds.Contains(t.Id) && t.Status == RecordStatus.Active
                && db.JobPositionWorkTypes.Any(p => p.WorkTypeId == t.Id && p.JobPositionId == employee.JobPositionId))
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        if (types.Count != typeIds.Count)
        {
            throw new ValidationException("Loại công việc bị trùng, không còn dùng hoặc không hợp lệ với chức danh của bạn.");
        }

        ValidateWorkTypes(results, types.Values);

        // An invitation that was open when the contact was saved takes its own product; the same service is never added twice.
        var campaignIds = leads.Where(l => l.AssigneeEmployeeId == employee.Id
                && (IsOpenInvitation(l) || results.Any(r => r.CampaignCustomerId == l.Id && r.Result == ContactResult.Agreed)))
            .Select(l => l.BusinessCampaignId).ToList();
        if (await db.CampaignWorkTypes.AnyAsync(c => campaignIds.Contains(c.BusinessCampaignId) && typeIds.Contains(c.WorkTypeId), cancellationToken))
        {
            throw new BusinessRuleException(ErrorCodes.CustomerServiceInvited, null, 409);
        }

        List<CustomerContactCreatedWorkDto> saved = [];
        foreach (var line in lines)
        {
            var lead = line.CampaignCustomerId is { } leadId ? leads.Find(l => l.Id == leadId) : null;
            var type = lead is null
                ? types[line.WorkTypeId!.Value]
                : await CampaignCustomerService.LoadActiveWorkTypeAsync(db, lead.BusinessCampaignId, cancellationToken);
            var work = lead?.WorkId is { } ownId ? works.Find(w => w.Id == ownId) : null;
            work ??= works.Find(w => w.WorkTypeId == type.Id && w.AssigneeEmployeeId == employee.Id && IsOpenWork(w)
                && !leads.Exists(l => l.WorkId == w.Id));
            var isNew = work is null;
            if (work is null)
            {
                work = await BuildAsync(lead, type, customer, employee.Id, today, now, cancellationToken);
                (work.PlannedEndDate, work.SourceContactId) = (line.DueDate, contact.Id);
                db.Works.Add(work);
                db.WorkActivities.Add(new WorkActivity
                {
                    Id = Guid.NewGuid(),
                    WorkId = work.Id,
                    ActorEmployeeId = employee.Id,
                    Action = "ASSIGNED",
                    Message = "Tạo từ lần liên hệ với khách",
                    CreatedAt = now,
                });
            }
            else if (!IsOpenWork(work))
            {
                // The customer agrees again after changing their mind: the same work goes on, with a new deadline.
                (work.Outcome, work.CompletedAt, work.PlannedEndDate) = (null, null, line.DueDate);
                (work.ExclusionConfirmedBy, work.ExclusionConfirmedAt) = (null, null);
                work.Status = WorkStatus.InProgress;
            }

            if (lead is not null)
            {
                work.Status = work.Status == WorkStatus.New ? WorkStatus.InProgress : work.Status;
                work.PlannedEndDate ??= line.DueDate;
                work.BusinessCampaignId ??= lead.BusinessCampaignId;
                work.Description = CampaignLeadWork.Description(lead.BusinessCampaign, lead, type, contact.Note);
                (lead.WorkId, lead.ClosedWorkTypeId) = (work.Id, type.Id);
            }

            work.UpdatedAt = now;
            saved.Add(new(work.Id, work.Code, type.Name, work.PlannedEndDate, isNew));
        }

        return saved;
    }

    private async Task<Work> BuildAsync(
        CampaignCustomer? lead, WorkType type, Customer customer, Guid employeeId, DateOnly today, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (lead is not null)
        {
            var prefix = CampaignWorkCode.PrefixFor(lead.BusinessCampaign, today);
            var codes = await CampaignWorkCode.NextCodesAsync(db.Works, prefix, 1, cancellationToken);
            return CampaignLeadWork.Build(lead.BusinessCampaign, type, lead, employeeId, codes[0], today, now);
        }

        return new Work
        {
            Id = Guid.NewGuid(),
            Code = await WorkService.NewWorkCodeAsync(db.Works, today, cancellationToken),
            Title = $"{type.Name} - {customer.FullName ?? customer.Cif ?? customer.Phone}",
            WorkTypeId = type.Id,
            AssigneeEmployeeId = employeeId,
            CreatedBy = employeeId,
            CustomerId = customer.Id,
            CustomerCif = customer.Cif,
            CustomerName = customer.FullName,
            CustomerPhone = customer.Phone,
            Status = WorkStatus.New,
            Priority = WorkPriority.Medium,
            PlannedStartDate = today,
            AssignedAt = now,
            CreationSource = WorkCreationSource.Self,
        };
    }

    /// <summary>
    /// Gives the customer the CIF. When another customer already has it, everything moves to that customer and the old record
    /// stays behind without an owner, so that the contact can still be taken back.
    /// </summary>
    private async Task<(Customer Customer, List<Guid> MovedContacts)> AssignCifAsync(
        Customer customer, List<CampaignCustomer> leads, List<Work> works, string requestedCif, CancellationToken cancellationToken)
    {
        var cif = requestedCif.Trim().ToUpperInvariant();
        if (customer.Cif is not null || cif.Length > MaxCifLength)
        {
            throw new ValidationException($"customerCif chỉ nhận khi khách chưa có CIF, tối đa {MaxCifLength} ký tự.");
        }

        var campaignIds = leads.ConvertAll(l => l.BusinessCampaignId);
        if (await db.CampaignCustomers.AnyAsync(
            c => campaignIds.Contains(c.BusinessCampaignId) && c.CustomerCif == cif && c.CustomerId != customer.Id, cancellationToken))
        {
            throw CampaignLeadWork.CifTaken();
        }

        List<Guid> moved = [];
        if (await db.Customers.FirstOrDefaultAsync(c => c.Cif == cif, cancellationToken) is { } known)
        {
            var contacts = await db.CustomerContacts.Where(c => c.CustomerId == customer.Id).ToListAsync(cancellationToken);
            contacts.ForEach(c => c.CustomerId = known.Id);
            moved = contacts.ConvertAll(c => c.Id);
            known.OwnerEmployeeId ??= customer.OwnerEmployeeId;
            customer.OwnerEmployeeId = null;
            customer = known;
        }
        else
        {
            customer.Cif = cif;
        }

        leads.ForEach(l => (l.CustomerId, l.CustomerCif) = (customer.Id, cif));
        works.ForEach(w => (w.CustomerId, w.CustomerCif) = (customer.Id, cif));
        return (customer, moved);
    }

    private static List<CustomerContactResultDto> ValidateRequest(RecordCustomerContactDto dto)
    {
        if (dto.Channel is null || !Channels.Contains(dto.Channel))
        {
            throw new ValidationException($"channel phải là một trong: {string.Join(", ", Channels)}.");
        }

        if (dto.Note?.Trim().Length > MaxNoteLength)
        {
            throw new ValidationException($"Trường note tối đa {MaxNoteLength} ký tự.");
        }

        var results = dto.Results?.ToList() ?? [];
        if (results.Count == 0 || results.DistinctBy(r => r.CampaignCustomerId).Count() != results.Count)
        {
            throw new ValidationException("results cần ít nhất một dòng, mỗi lời mời tối đa một dòng.");
        }

        foreach (var line in results)
        {
            var allowed = line.CampaignCustomerId is null ? ServiceResults : InvitationResults;
            if (!allowed.Contains(line.Result))
            {
                throw new ValidationException($"result phải là một trong: {string.Join(", ", allowed)}.");
            }

            if (line.Result == ContactResult.Lost
                ? !CampaignCustomerService.LostReasons.Contains(line.LostReason ?? string.Empty)
                : line.LostReason is not null)
            {
                throw new ValidationException("lostReason là bắt buộc khi result là LOST, và chỉ dùng khi đó.");
            }

            if (line.LostReason == "OTHER" && string.IsNullOrWhiteSpace(dto.Note))
            {
                throw new ValidationException("Trường note là bắt buộc khi lostReason là OTHER.");
            }
        }

        if (dto.NextStep is not null && (dto.NextStep.Type is null || !results.Exists(r => IsOpenResult(r.Result!))))
        {
            throw new ValidationException("nextStep cần type, và chỉ dùng khi có kết quả NO_ANSWER hoặc TALKED.");
        }

        var agreed = results.Where(r => r.Result == ContactResult.Agreed).Select(r => r.CampaignCustomerId!.Value).Order().ToList();
        var lines = dto.Works ?? [];
        if (lines.Any(l => l.CampaignCustomerId is null == l.WorkTypeId is null)
            || !agreed.SequenceEqual(lines.Where(l => l.CampaignCustomerId is not null).Select(l => l.CampaignCustomerId!.Value).Order()))
        {
            throw new ValidationException("Mỗi lời mời AGREED cần đúng một dòng trong works; dịch vụ khác gửi workTypeId.");
        }

        if (dto.CustomerCif is not null && agreed.Count == 0)
        {
            throw new ValidationException("customerCif chỉ dùng khi có kết quả AGREED.");
        }

        return results;
    }

    private static void ValidateWorkTypes(IReadOnlyList<CustomerContactResultDto> results, IReadOnlyCollection<WorkType> types)
    {
        var service = results.FirstOrDefault(r => r.CampaignCustomerId is null)?.Result;
        var hasSupport = types.Any(t => t.Code == SupportTypeCode);
        var hasComplaint = types.Any(t => t.Code == ComplaintTypeCode);
        var hasOther = types.Any(t => t.Code is not SupportTypeCode and not ComplaintTypeCode);
        var mayAdd = service == ContactResult.WantsMore || results.Any(r => r.Result == ContactResult.Agreed);
        if (hasSupport != (service == ContactResult.NeedsSupport)
            || hasComplaint != (service == ContactResult.Complaint)
            || (service == ContactResult.WantsMore && !hasOther)
            || (hasOther && !mayAdd))
        {
            throw new ValidationException(
                "works phải khớp kết quả: NEEDS_SUPPORT cần việc hỗ trợ, COMPLAINT cần việc khiếu nại, WANTS_MORE cần ít nhất một dịch vụ.");
        }
    }

    internal static async Task<bool> HasTalkedAsync(AppDbContext db, CampaignCustomer lead, CancellationToken cancellationToken) =>
        lead.CallAnswered == true || lead.MetAt is not null || await db.CustomerContactResults.AnyAsync(
            r => r.CampaignCustomerId == lead.Id && r.Result == ContactResult.Talked && r.Contact.UndoneAt == null, cancellationToken);

    private ContactFlow.Plan? NextPlan(string? type, DateTimeOffset? at, RecordCustomerContactDto dto, string result) => ContactFlow.NextPlan(
        type is not null && at is { } pending ? new ContactFlow.Plan(type, pending) : null,
        dto.Channel, result, dto.NextStep?.Type, dto.NextStep?.At, time.GetBusinessNow());

    private static void SetPlan(CampaignCustomer lead, ContactFlow.Plan? plan)
    {
        (lead.NextStepType, lead.NextStepAt) = (plan?.Type, plan?.At);
        lead.AppointmentAt = plan?.Type == ContactNextStep.Appointment ? plan.Value.At : null;
    }

    private static bool IsOpenResult(string result) => result is ContactResult.NoAnswer or ContactResult.Talked;

    private static bool IsOpenInvitation(CampaignCustomer lead) =>
        lead.BusinessCampaign.Status == BusinessCampaignStatus.Running && !CampaignCustomerService.IsFinal(lead.ContactStatus);

    private static bool IsOpenWork(Work work) => work.Status is not (WorkStatus.Verified or WorkStatus.Done or WorkStatus.Cancelled);

    private static WorkContactNextStepDto? ToDto(ContactFlow.Plan? plan) => plan is { } next ? new(next.Type, next.At) : null;

    private static List<CustomerInvitationStatusDto> StatusesOf(List<CampaignCustomer> leads, IEnumerable<CustomerContactResultDto> results) =>
        [.. results.Where(r => r.CampaignCustomerId is not null)
            .Select(r => new CustomerInvitationStatusDto(
                r.CampaignCustomerId!.Value, leads.Find(l => l.Id == r.CampaignCustomerId)!.ContactStatus.ToEnumString()))];

    private static BusinessRuleException StepNotAllowed(Guid leadId, string reason) =>
        new(ErrorCodes.ContactStepNotAllowed, null, 409, [$"{leadId}: {reason}"]);

    // Customer, then its invitations, then its works: every contact takes them in this order.
    private async Task<IDbContextTransaction?> LockAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var transaction = await RowLock.BeginAsync(db, $"SELECT 1 FROM customer WHERE id = {customerId} FOR UPDATE", cancellationToken);
        if (transaction is not null)
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM campaign_customer WHERE customer_id = {customerId} ORDER BY id FOR UPDATE", cancellationToken);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM work WHERE customer_id = {customerId} ORDER BY id FOR UPDATE", cancellationToken);
        }

        return transaction;
    }

    private async Task<Loaded> LoadAsync(Guid customerId, Guid employeeId, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
        var leads = await db.CampaignCustomers.Include(c => c.BusinessCampaign).Where(c => c.CustomerId == customerId).ToListAsync(cancellationToken);
        var works = await db.Works.Where(w => w.CustomerId == customerId).ToListAsync(cancellationToken);
        var isMine = customer is not null && (customer.OwnerEmployeeId == employeeId
            || leads.Exists(l => l.AssigneeEmployeeId == employeeId && IsOpenInvitation(l))
            || works.Exists(w => w.AssigneeEmployeeId == employeeId && IsOpenWork(w)));
        return isMine ? new Loaded(customer!, leads, works) : throw new NotFoundException("Khách hàng", customerId);
    }

    private async Task SaveAsync(IDbContextTransaction? transaction, CancellationToken cancellationToken, Func<Task>? beforeCommit = null)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { ConstraintName: "uq_campaign_customer_cif" or "uq_campaign_customer_customer" or "uq_customer_cif" })
        {
            throw CampaignLeadWork.CifTaken();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "uq_work_code" })
        {
            throw new ConflictException("Có một lượt tạo công việc khác đang chạy, vui lòng thử lại.");
        }

        if (beforeCommit is not null)
        {
            await beforeCommit();
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private async Task<Employee> ResolveEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        await CampaignCustomerService.ResolveEmployeeAsync(db, userId, cancellationToken)
        ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

    private sealed record Loaded(Customer Customer, List<CampaignCustomer> Leads, List<Work> Works);
}
