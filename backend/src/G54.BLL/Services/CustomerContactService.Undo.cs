using System.Text.Json;
using System.Text.Json.Serialization;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Work;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// Taking a contact back (docs/api/CUSTOMER_CARE_CONTRACT.md §4.5): all of it or nothing.
public sealed partial class CustomerContactService
{
    private static readonly JsonSerializerOptions StateJson = new() { Converters = { new JsonStringEnumConverter() } };

    public async Task<CustomerContactDto> UndoAsync(Guid customerId, Guid contactId, Guid userId, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        await using var transaction = await LockAsync(customerId, cancellationToken);
        var contact = await db.CustomerContacts.Include(c => c.Results)
            .FirstOrDefaultAsync(c => c.Id == contactId && c.CustomerId == customerId && c.EmployeeId == employee.Id, cancellationToken)
            ?? throw new NotFoundException("Lần liên hệ", contactId);
        var now = time.GetUtcNow();
        var undo = contact.UndoState is null ? null : JsonSerializer.Deserialize<UndoState>(contact.UndoState, StateJson);
        if (undo is null || contact.UndoneAt is not null || now - contact.ContactedAt > WorkContactService.UndoWindow
            || await db.CustomerContacts.AnyAsync(
                c => c.CustomerId == customerId && c.Id != contactId && c.UndoneAt == null && c.ContactedAt > contact.ContactedAt, cancellationToken))
        {
            throw UndoUnavailable();
        }

        var customer = await db.Customers.FirstAsync(c => c.Id == customerId, cancellationToken);
        var leads = await db.CampaignCustomers.Include(c => c.BusinessCampaign).Where(c => c.CustomerId == customerId).ToListAsync(cancellationToken);
        var works = await db.Works.Where(w => w.CustomerId == customerId).ToListAsync(cancellationToken);
        var created = works.FindAll(w => w.SourceContactId == contactId);
        await EnsureUntouchedAsync(contact, undo, Capture(customer, leads, works.FindAll(w => !created.Contains(w))), created, cancellationToken);

        foreach (var state in undo.Before.Leads)
        {
            RestoreLead(leads.Find(l => l.Id == state.Id)!, state);
        }

        foreach (var state in undo.Before.Works)
        {
            var work = works.Find(w => w.Id == state.Id)!;
            (work.Status, work.Outcome, work.CompletedAt, work.PlannedEndDate) = (state.Status, state.Outcome, state.CompletedAt, state.PlannedEndDate);
            (work.Description, work.BusinessCampaignId) = (state.Description, state.BusinessCampaignId);
            (work.CustomerId, work.CustomerCif, work.UpdatedAt) = (state.CustomerId, state.CustomerCif, now);
        }

        foreach (var work in created)
        {
            (work.Status, work.Outcome, work.CompletedAt, work.UpdatedAt) = (WorkStatus.Cancelled, WorkOutcome.CreatedByMistake, now, now);
            db.WorkActivities.Add(WorkService.EndedActivity(work, employee.Id, null, "Hoàn tác lần liên hệ", null, now));
        }

        await RestoreCustomerAsync(customer, contact, undo, cancellationToken);
        foreach (var lead in leads.Where(l => contact.Results.Any(r => r.CampaignCustomerId == l.Id)))
        {
            (lead.UpdatedAt, lead.UpdatedBy) = (now, userId);
        }

        contact.UndoneAt = now;
        await SaveAsync(transaction, cancellationToken);
        return new CustomerContactDto(
            contact.CustomerId,
            contact.Id,
            null,
            [.. contact.Results.Where(r => r.CampaignCustomerId is not null)
                .Select(r => new CustomerInvitationStatusDto(
                    r.CampaignCustomerId!.Value, leads.Find(l => l.Id == r.CampaignCustomerId)!.ContactStatus.ToEnumString()))],
            [],
            undo.Before.Customer is { NextStepType: { } type, NextStepAt: { } at } ? new WorkContactNextStepDto(type, at) : null);
    }

    private async Task EnsureUntouchedAsync(
        CustomerContact contact, UndoState undo, State current, List<Work> created, CancellationToken cancellationToken)
    {
        var createdIds = undo.CreatedWorkIds;
        var workIds = undo.After.Works.Select(w => w.Id).Concat(createdIds).ToList();
        var isChanged = undo.After.Customer != current.Customer
            || undo.After.Leads.Any(l => !current.Leads.Contains(l))
            || undo.After.Works.Any(w => !current.Works.Contains(w))
            || created.Count != createdIds.Count
            || created.Exists(w => w.UpdatedAt > contact.ContactedAt || !IsOpenWork(w))
            || await db.WorkTransactions.AnyAsync(t => workIds.Contains(t.WorkId) && t.UpdatedAt >= contact.ContactedAt, cancellationToken)
            || await db.ResultSubmissions.AnyAsync(s => workIds.Contains(s.WorkId) && s.UpdatedAt >= contact.ContactedAt, cancellationToken);
        if (isChanged)
        {
            throw UndoUnavailable();
        }
    }

    private async Task RestoreCustomerAsync(Customer customer, CustomerContact contact, UndoState undo, CancellationToken cancellationToken)
    {
        var before = undo.Before.Customer;
        if (undo.RequestedCustomerId == customer.Id)
        {
            (customer.Cif, customer.OwnerEmployeeId) = (before.Cif, before.OwnerEmployeeId);
            (customer.NextStepType, customer.NextStepAt) = (before.NextStepType, before.NextStepAt);
            return;
        }

        // The CIF had moved everything to the customer who has it; the record left behind takes its contacts back.
        var original = await db.Customers.FirstAsync(c => c.Id == undo.RequestedCustomerId, cancellationToken);
        original.OwnerEmployeeId = before.OwnerEmployeeId;
        (original.NextStepType, original.NextStepAt) = (before.NextStepType, before.NextStepAt);
        var moved = await db.CustomerContacts.Where(c => undo.MovedContactIds.Contains(c.Id)).ToListAsync(cancellationToken);
        moved.ForEach(c => c.CustomerId = original.Id);
        contact.CustomerId = original.Id;
    }

    private static void RestoreLead(CampaignCustomer lead, LeadState state)
    {
        (lead.ContactStatus, lead.CallAnswered, lead.MissedCallCount) = (state.ContactStatus, state.CallAnswered, state.MissedCallCount);
        (lead.AppointmentAt, lead.MetAt, lead.WorkId) = (state.AppointmentAt, state.MetAt, state.WorkId);
        (lead.ClosedWorkTypeId, lead.LostReason, lead.LostNote) = (state.ClosedWorkTypeId, state.LostReason, state.LostNote);
        (lead.NextStepType, lead.NextStepAt) = (state.NextStepType, state.NextStepAt);
        (lead.CustomerId, lead.CustomerCif) = (state.CustomerId, state.CustomerCif);
    }

    private static State Capture(Customer customer, List<CampaignCustomer> leads, List<Work> works) => new(
        new CustomerState(customer.Id, customer.Cif, customer.OwnerEmployeeId, customer.NextStepType, customer.NextStepAt),
        leads.ConvertAll(l => new LeadState(
            l.Id, l.ContactStatus, l.CallAnswered, l.MissedCallCount, l.AppointmentAt, l.MetAt, l.WorkId, l.ClosedWorkTypeId,
            l.LostReason, l.LostNote, l.NextStepType, l.NextStepAt, l.CustomerId, l.CustomerCif)),
        works.ConvertAll(w => new WorkState(
            w.Id, w.Status, w.Outcome, w.CompletedAt, w.PlannedEndDate, w.Description, w.BusinessCampaignId, w.CustomerId, w.CustomerCif)));

    /// <summary>Keeps only the rows the contact changed, so that what others do with this customer does not block the undo.</summary>
    private static string SerializeUndo(
        State before, State after, Guid requestedCustomerId, List<Guid> movedContactIds, List<CustomerContactCreatedWorkDto> works)
    {
        var leads = after.Leads.Except(before.Leads).ToList();
        var changedWorks = after.Works.Except(before.Works).ToList();
        return JsonSerializer.Serialize(
            new UndoState(
                before with
                {
                    Leads = before.Leads.FindAll(l => leads.Exists(a => a.Id == l.Id)),
                    Works = before.Works.FindAll(w => changedWorks.Exists(a => a.Id == w.Id)),
                },
                after with { Leads = leads, Works = changedWorks },
                requestedCustomerId,
                movedContactIds,
                [.. works.Where(w => w.Created).Select(w => w.WorkId)]),
            StateJson);
    }

    private static BusinessRuleException UndoUnavailable() => new(ErrorCodes.ContactUndoUnavailable, null, 409);

    private sealed record UndoState(State Before, State After, Guid RequestedCustomerId, List<Guid> MovedContactIds, List<Guid> CreatedWorkIds);

    private sealed record State(CustomerState Customer, List<LeadState> Leads, List<WorkState> Works);

    private sealed record CustomerState(Guid Id, string? Cif, Guid? OwnerEmployeeId, string? NextStepType, DateTimeOffset? NextStepAt);

    private sealed record LeadState(
        Guid Id, CampaignContactStatus ContactStatus, bool? CallAnswered, int MissedCallCount, DateTimeOffset? AppointmentAt,
        DateTimeOffset? MetAt, Guid? WorkId, Guid? ClosedWorkTypeId, string? LostReason, string? LostNote, string? NextStepType,
        DateTimeOffset? NextStepAt, Guid? CustomerId, string? CustomerCif);

    private sealed record WorkState(
        Guid Id, WorkStatus Status, string? Outcome, DateTimeOffset? CompletedAt, DateOnly? PlannedEndDate, string? Description,
        Guid? BusinessCampaignId, Guid? CustomerId, string? CustomerCif);
}
