using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Dtos.Customer;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace G54.BLL.Services;

/// <summary>
/// Employee-side campaign customer operations ("My campaigns"): list my campaigns, list my customers in a
/// campaign, and update a customer's contact status. Contract: docs/api/CAMPAIGN_CONTRACT.md §5.
/// Reuses <see cref="CampaignCustomerService.ToDto"/> / <see cref="CampaignCustomerResultText.Compute"/> so the
/// employee view renders the same <c>resultText</c> as the manager list, and
/// <see cref="WorkContactService"/> so both routes that record a contact follow the same rules.
/// </summary>
public sealed class MyCampaignService(AppDbContext db, IWorkTransactionService workTransactionService, TimeProvider? time = null) : IMyCampaignService
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly WorkContactService _contacts = new(db, workTransactionService, time ?? TimeProvider.System);
    private readonly CustomerContactService _customerContacts = new(db, time ?? TimeProvider.System);

    private const int MaxReopenReasonLength = 500;

    public async Task<IReadOnlyList<MyCampaignSummaryDto>> GetMyCampaignsAsync(
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(currentUserId, cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

        var campaignIds = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.AssigneeEmployeeId == employee.Id)
            .Select(c => c.BusinessCampaignId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (campaignIds.Count == 0)
        {
            return [];
        }

        var campaigns = await db.BusinessCampaigns.AsNoTracking()
            .Where(c => campaignIds.Contains(c.Id))
            .OrderBy(c => c.Code)
            .ToListAsync(cancellationToken);

        var rows = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.AssigneeEmployeeId == employee.Id && campaignIds.Contains(c.BusinessCampaignId))
            .Select(c => new { c.BusinessCampaignId, c.ContactStatus })
            .ToListAsync(cancellationToken);

        var handled = await db.CampaignCustomers.AsNoTracking()
            .Where(c => c.AssigneeEmployeeId == employee.Id && campaignIds.Contains(c.BusinessCampaignId))
            .Where(CampaignService.IsHandled)
            .GroupBy(c => c.BusinessCampaignId)
            .Select(g => new { CampaignId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CampaignId, x => x.Count, cancellationToken);

        var byCampaign = rows.GroupBy(r => r.BusinessCampaignId).ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<MyCampaignSummaryDto>(campaigns.Count);
        foreach (var campaign in campaigns)
        {
            var myRows = byCampaign.GetValueOrDefault(campaign.Id, []);
            var figures = await CampaignCustomerService.LoadFiguresAsync(
                db,
                db.CampaignCustomers.AsNoTracking().Where(c => c.BusinessCampaignId == campaign.Id && c.AssigneeEmployeeId == employee.Id),
                cancellationToken);
            var byStatus = Enum.GetValues<CampaignContactStatus>()
                .Select(s => new CampaignCustomerStatusCountDto(s.ToEnumString(), myRows.Count(r => r.ContactStatus == s)))
                .ToList();

            result.Add(new MyCampaignSummaryDto(
                campaign.Id,
                campaign.Code,
                campaign.Name,
                campaign.Status.ToString().ToUpperInvariant(),
                campaign.StartDate,
                campaign.EndDate,
                myRows.Count,
                handled.GetValueOrDefault(campaign.Id),
                myRows.Count(r => r.ContactStatus == CampaignContactStatus.Closed),
                byStatus,
                figures.ByGroup,
                figures.WaitingCore,
                figures.CoreConfirmed));
        }

        return result;
    }

    public async Task<PagedResult<CampaignCustomerDto>> GetMyCustomersAsync(
        Guid campaignId,
        Guid currentUserId,
        string? search,
        string? status,
        int page,
        int pageSize,
        string? group = null,
        CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(currentUserId, cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

        var safePage = Math.Max(page, 1);
        var safePageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.CampaignCustomers.AsNoTracking()
            .Where(c => c.BusinessCampaignId == campaignId && c.AssigneeEmployeeId == employee.Id);
        if (!await query.AnyAsync(cancellationToken))
        {
            throw new NotFoundException("Chiến dịch", campaignId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = LikePattern.Contains(search.Trim());
            query = query.Where(c =>
                (c.CustomerCif != null && EF.Functions.ILike(c.CustomerCif, pattern, LikePattern.Escape)) ||
                EF.Functions.ILike(c.CustomerName, pattern, LikePattern.Escape) ||
                (c.Phone != null && EF.Functions.ILike(c.Phone, pattern, LikePattern.Escape)));
        }

        var parsedStatus = CampaignCustomerService.TryParseStatus(status);
        if (parsedStatus.HasValue)
        {
            query = query.Where(c => c.ContactStatus == parsedStatus.Value);
        }

        if (CustomerGroups.Parse(group) is { } customerGroup)
        {
            query = query.Where(CustomerGroups.IsIn(customerGroup));
        }

        var total = await query.CountAsync(cancellationToken);

        // Needs-action rows first (NOT_CONTACTED, CALLED, APPOINTMENT_SET, MET, in that order), CLOSED and LOST last,
        // then by CIF. The enum's declared order already matches that sequence.
        var items = await query
            .Include(c => c.ClosedWorkType)
            .Include(c => c.Work)
            .OrderBy(c => c.ContactStatus)
            .ThenBy(c => c.CustomerCif)
            .ThenBy(c => c.Phone)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);

        var canReopen = await db.BusinessCampaigns.AnyAsync(
            c => c.Id == campaignId && c.Status == BusinessCampaignStatus.Running && c.Participants.Any(p => p.EmployeeId == employee.Id),
            cancellationToken);
        var overlaps = await CampaignOverlap.LoadAsync(db, campaignId, items.Select(c => c.CustomerCif), cancellationToken);
        var dtos = items
            .Select(c => CampaignCustomerService.ToDto(c, employee, c.ClosedWorkType, canReopen) with
            {
                OtherCampaigns = CampaignCustomerService.OtherCampaignsOf(c, overlaps),
            })
            .ToList();

        return new PagedResult<CampaignCustomerDto>(dtos, total, safePage, safePageSize);
    }

    public async Task<CampaignCustomerDto> UpdateContactAsync(
        Guid campaignId,
        Guid customerId,
        Guid currentUserId,
        UpdateCampaignCustomerContactRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var entry = ToEntry(request);
        if (await FindWithoutWorkAsync(campaignId, customerId, currentUserId, cancellationToken) is { } lead)
        {
            return await RecordWithoutWorkAsync(lead, currentUserId, entry, cancellationToken);
        }

        var (customer, _, employee) = await _contacts.RecordForCustomerAsync(campaignId, customerId, currentUserId, entry, cancellationToken);
        var closedWorkType = customer.ClosedWorkTypeId is null ? null : customer.Work?.WorkType;
        return CampaignCustomerService.ToDto(customer, employee, closedWorkType, viewerCanReopen: true);
    }

    /// <summary>The caller's open invitation that has no Work to record the contact on; the other cases are answered by <see cref="WorkContactService"/>.</summary>
    private Task<CampaignCustomer?> FindWithoutWorkAsync(Guid campaignId, Guid customerId, Guid userId, CancellationToken cancellationToken) =>
        db.CampaignCustomers.AsNoTracking().Include(c => c.BusinessCampaign).FirstOrDefaultAsync(
            c => c.Id == customerId && c.BusinessCampaignId == campaignId
                && (c.AssigneeEmployeeId == userId || c.AssigneeEmployee!.Account!.Id == userId)
                && c.BusinessCampaign.Status == BusinessCampaignStatus.Running
                && c.ContactStatus != CampaignContactStatus.Closed && c.ContactStatus != CampaignContactStatus.Lost
                && c.WorkId == null && c.CustomerId != null,
            cancellationToken);

    /// <summary>
    /// Until "My customers" has its screen, this screen records the contact on the customer (CUSTOMER_CARE_CONTRACT.md §4.4). It
    /// does not ask for a deadline, so the Work of a customer who agrees is due when the campaign ends.
    /// </summary>
    private async Task<CampaignCustomerDto> RecordWithoutWorkAsync(
        CampaignCustomer lead, Guid userId, WorkContactService.Entry entry, CancellationToken cancellationToken)
    {
        if (entry.TransactionCodes.Count > 0 && lead.CustomerCif is null && string.IsNullOrWhiteSpace(entry.CustomerCif))
        {
            throw new ValidationException("Trường customerCif là bắt buộc khi nhập mã giao dịch cho khách hàng chưa có CIF.");
        }

        var today = _time.GetBusinessToday();
        var hasAgreed = entry.Result == ContactResult.Agreed;
        var contact = new RecordCustomerContactDto
        {
            Channel = entry.Channel ?? ContactChannel.Call,
            Note = entry.Note,
            Results = [new(lead.Id, entry.Result, entry.LostReason)],
            Works = hasAgreed ? [new(lead.Id, null, lead.BusinessCampaign.EndDate > today ? lead.BusinessCampaign.EndDate : today)] : null,
            NextStep = entry.NextStepType is null ? null : new(entry.NextStepType, entry.NextStepAt),
            CustomerCif = hasAgreed && entry.TransactionCodes.Count > 0 && lead.CustomerCif is null ? entry.CustomerCif : null,
        };
        await _customerContacts.RecordAsync(lead.CustomerId!.Value, userId, contact, SaveRestAsync, cancellationToken);

        var saved = await LoadAsync();
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        return CampaignCustomerService.ToDto(saved, employee, saved.ClosedWorkTypeId is null ? null : saved.Work?.WorkType, viewerCanReopen: true);

        Task<CampaignCustomer> LoadAsync() => db.CampaignCustomers
            .Include(c => c.Work!.WorkType!.WorkTypeKpis).ThenInclude(k => k.KpiDefinition)
            .FirstAsync(c => c.Id == lead.Id, cancellationToken);

        async Task SaveRestAsync()
        {
            var current = await LoadAsync();
            if (entry.MetAt is { } metAt)
            {
                current.MetAt = metAt.ToUniversalTime();
                await db.SaveChangesAsync(cancellationToken);
            }

            if (entry.TransactionCodes.Count > 0)
            {
                await workTransactionService.AddForLeadCloseAsync(current.Work!, entry.TransactionCodes, cancellationToken);
            }
        }
    }

    /// <summary>The older request names a contact status; the contact it stands for goes through the same rules as a new one.</summary>
    private static WorkContactService.Entry ToEntry(UpdateCampaignCustomerContactRequestDto request)
    {
        var status = CampaignCustomerService.TryParseStatus(request.Status)
            ?? throw new ValidationException("Trạng thái liên hệ không hợp lệ.");
        if (status != CampaignContactStatus.Lost && request.MistakenTransactionIds is { Count: > 0 })
        {
            throw new ValidationException("mistakenTransactionIds chỉ dùng khi trạng thái là LOST.");
        }

        return status switch
        {
            CampaignContactStatus.Called when request.CallAnswered is { } answered =>
                new(answered ? ContactResult.Talked : ContactResult.NoAnswer, ContactChannel.Call),
            CampaignContactStatus.Called =>
                throw new ValidationException("Trường callAnswered là bắt buộc khi trạng thái là CALLED."),
            CampaignContactStatus.AppointmentSet when request.AppointmentAt is not null =>
                new(ContactResult.Talked) { NextStepType = ContactNextStep.Appointment, NextStepAt = request.AppointmentAt },
            CampaignContactStatus.AppointmentSet =>
                throw new ValidationException("Trường appointmentAt là bắt buộc khi trạng thái là APPOINTMENT_SET."),
            CampaignContactStatus.Met when request.MetAt is not null =>
                new(ContactResult.Talked, ContactChannel.Meeting) { MetAt = request.MetAt },
            CampaignContactStatus.Met =>
                throw new ValidationException("Trường metAt là bắt buộc khi trạng thái là MET."),
            CampaignContactStatus.Closed =>
                new(ContactResult.Agreed, Note: request.Note) { TransactionCodes = request.TransactionCodes ?? [], CustomerCif = request.CustomerCif },
            CampaignContactStatus.Lost =>
                new(ContactResult.Lost, Note: request.Note) { LostReason = request.LostReason, MistakenTransactionIds = request.MistakenTransactionIds ?? [] },
            _ => throw new ValidationException("Khách đã liên hệ thì không quay về chưa liên hệ."),
        };
    }

    public async Task<CampaignCustomerDto> ReopenAsync(
        Guid campaignId,
        Guid customerId,
        Guid currentUserId,
        ReopenCampaignCustomerRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(currentUserId, cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

        var reason = request.Reason?.Trim();
        if (!WorkService.CampaignReopenReasons.Contains(request.ReasonCode) || reason is null or { Length: 0 or > MaxReopenReasonLength })
        {
            throw new ValidationException(
                $"Mở lại cần reasonCode ({string.Join(", ", WorkService.CampaignReopenReasons)}) và lý do tối đa {MaxReopenReasonLength} ký tự.");
        }

        // Locked before it is read: of two requests to reopen the same customer the second one is refused.
        await using var transaction = await CampaignCustomerService.LockAsync(db, customerId, cancellationToken);

        // Another employee's customer, or one of another campaign, is not found (IDOR).
        var customer = await db.CampaignCustomers
            .Include(c => c.BusinessCampaign)
            .Include(c => c.Work)
            .FirstOrDefaultAsync(
                c => c.Id == customerId && c.BusinessCampaignId == campaignId && c.AssigneeEmployeeId == employee.Id,
                cancellationToken)
            ?? throw new NotFoundException("Khách hàng chiến dịch", customerId);

        if (customer.BusinessCampaign.Status != BusinessCampaignStatus.Running)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignNotRunning, null, 409);
        }

        if (customer.ContactStatus != CampaignContactStatus.Lost)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignCustomerNotLost, null, 409);
        }

        await CampaignCustomerService.EnsureActiveParticipantAsync(db, campaignId, employee.Id, cancellationToken);

        var now = _time.GetUtcNow();
        customer.ContactStatus = customer switch
        {
            { MetAt: not null } => CampaignContactStatus.Met,
            { AppointmentAt: not null } => CampaignContactStatus.AppointmentSet,
            { CallAnswered: not null } => CampaignContactStatus.Called,
            _ => CampaignContactStatus.NotContacted,
        };

        if (customer.Work is { } work)
        {
            if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Resume, out _))
            {
                throw new BusinessRuleException(ErrorCodes.WorkInvalidState, null, 409);
            }

            db.WorkActivities.Add(WorkService.ReopenedActivity(
                work.Id,
                employee.Id,
                reason,
                new { outcome = work.Outcome, reasonCode = request.ReasonCode, reason, lostReason = customer.LostReason, lostNote = customer.LostNote },
                now));
            work.Status = customer.ContactStatus == CampaignContactStatus.NotContacted ? WorkStatus.New : WorkStatus.InProgress;
            work.NextStepAt = customer.AppointmentAt > _time.GetBusinessNow() ? customer.AppointmentAt : null;
            work.NextStepType = work.NextStepAt is null ? null : ContactNextStep.Appointment;
            work.Outcome = null;
            work.ExclusionConfirmedBy = null;
            work.ExclusionConfirmedAt = null;
            work.CompletedAt = null;
            work.UpdatedAt = now;
        }

        customer.LostReason = null;
        customer.LostNote = null;
        customer.UpdatedAt = now;
        customer.UpdatedBy = currentUserId;
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return CampaignCustomerService.ToDto(customer, employee, null);
    }

    private Task<Employee?> ResolveEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        CampaignCustomerService.ResolveEmployeeAsync(db, userId, cancellationToken);
}
