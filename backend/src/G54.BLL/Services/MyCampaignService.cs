using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.CampaignCustomer;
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
/// <see cref="IWorkTransactionService.AddForLeadCloseAsync"/> so closing a customer records its transaction codes
/// through the same core as <c>WorkTransactionService.AddAsync</c>.
/// </summary>
public sealed class MyCampaignService(AppDbContext db, IWorkTransactionService workTransactionService) : IMyCampaignService
{
    private const int MaxLostNoteLength = 1000;
    private const int MaxReopenReasonLength = 500;

    // How the Work of a lost customer ends (WORK_LIFECYCLE_CONTRACT.md §6): done when the customer gave an answer, stopped otherwise.
    private static readonly Dictionary<string, (WorkStatus Status, string Outcome)> LostOutcomes = new(StringComparer.Ordinal)
    {
        ["REFUSED"] = (WorkStatus.Done, WorkOutcome.Refused),
        ["ALREADY_HAS_PRODUCT"] = (WorkStatus.Done, WorkOutcome.Refused),
        ["UNREACHABLE"] = (WorkStatus.Cancelled, WorkOutcome.Unreachable),
        ["NOT_ELIGIBLE"] = (WorkStatus.Cancelled, WorkOutcome.NotEligible),
        ["OTHER"] = (WorkStatus.Cancelled, WorkOutcome.Discontinued),
    };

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
                byStatus));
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
        var dtos = items.Select(c => CampaignCustomerService.ToDto(c, employee, c.ClosedWorkType, canReopen)).ToList();

        return new PagedResult<CampaignCustomerDto>(dtos, total, safePage, safePageSize);
    }

    public async Task<CampaignCustomerDto> UpdateContactAsync(
        Guid campaignId,
        Guid customerId,
        Guid currentUserId,
        UpdateCampaignCustomerContactRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(currentUserId, cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");

        var campaign = await db.BusinessCampaigns.FirstOrDefaultAsync(c => c.Id == campaignId, cancellationToken);
        if (campaign is null)
        {
            throw new NotFoundException("Chiến dịch", campaignId);
        }

        // Locked before it is read, so a reassignment or another update of the same customer is seen here, not overwritten.
        await using var transaction = await CampaignCustomerService.LockAsync(db, customerId, cancellationToken);

        // Filter on campaign id, customer id and assignee together: a row from another campaign, or another
        // employee's row, must 404 rather than leak into this one (IDOR). Closing reconciles the codes, which reads
        // the product and the KPIs of the Work's type.
        var customer = await db.CampaignCustomers
            .Include(c => c.Work!.WorkType!.WorkTypeKpis).ThenInclude(k => k.KpiDefinition)
            .FirstOrDefaultAsync(
                c => c.Id == customerId && c.BusinessCampaignId == campaignId && c.AssigneeEmployeeId == employee.Id,
                cancellationToken);
        if (customer is null)
        {
            throw new NotFoundException("Khách hàng chiến dịch", customerId);
        }

        if (campaign.Status != BusinessCampaignStatus.Running)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignNotRunning, null, 409);
        }

        if (CampaignCustomerService.IsFinal(customer.ContactStatus))
        {
            throw new BusinessRuleException(ErrorCodes.CampaignCustomerClosed, null, 409);
        }

        await CampaignCustomerService.EnsureActiveParticipantAsync(db, campaignId, employee.Id, cancellationToken);

        var status = CampaignCustomerService.TryParseStatus(request.Status)
            ?? throw new ValidationException("Trạng thái liên hệ không hợp lệ.");

        if (status != CampaignContactStatus.Lost && request.MistakenTransactionIds is { Count: > 0 })
        {
            throw new ValidationException("mistakenTransactionIds chỉ dùng khi trạng thái là LOST.");
        }

        var now = DateTimeOffset.UtcNow;
        WorkType? closedWorkType = null;

        switch (status)
        {
            case CampaignContactStatus.Called:
                if (request.CallAnswered is null)
                {
                    throw new ValidationException("Trường callAnswered là bắt buộc khi trạng thái là CALLED.");
                }

                customer.CallAnswered = request.CallAnswered;
                if (request.CallAnswered == false)
                {
                    customer.MissedCallCount++;
                }

                break;

            case CampaignContactStatus.AppointmentSet:
                if (request.AppointmentAt is null)
                {
                    throw new ValidationException("Trường appointmentAt là bắt buộc khi trạng thái là APPOINTMENT_SET.");
                }

                customer.AppointmentAt = request.AppointmentAt;
                break;

            case CampaignContactStatus.Met:
                if (request.MetAt is null)
                {
                    throw new ValidationException("Trường metAt là bắt buộc khi trạng thái là MET.");
                }

                customer.MetAt = request.MetAt;
                break;

            case CampaignContactStatus.Closed:
                if (request.TransactionCodes is null || request.TransactionCodes.Count == 0)
                {
                    throw new ValidationException("Trường transactionCodes là bắt buộc khi trạng thái là CLOSED.");
                }

                closedWorkType = await CampaignCustomerService.LoadActiveWorkTypeAsync(db, campaignId, cancellationToken);

                var work = customer.Work
                    ?? throw new NotFoundException("Công việc của khách hàng chiến dịch", customer.Id);

                if (customer.CustomerCif is null)
                {
                    await AssignCifAsync(customer, work, request.CustomerCif, cancellationToken);
                }

                customer.ClosedWorkTypeId = closedWorkType.Id;
                work.Description = CampaignLeadWork.Description(campaign, customer, closedWorkType, request.Note);
                work.UpdatedAt = now;

                customer.ContactStatus = status;
                customer.UpdatedAt = now;
                customer.UpdatedBy = currentUserId;

                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                    await workTransactionService.AddForLeadCloseAsync(work, request.TransactionCodes, cancellationToken);
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "uq_campaign_customer_cif" })
                {
                    throw CifTaken();
                }
                catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
                {
                    throw new ConflictException("Có một lượt tạo công việc khác đang chạy cho chiến dịch này, vui lòng thử lại.");
                }

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return CampaignCustomerService.ToDto(customer, employee, closedWorkType);

            case CampaignContactStatus.Lost:
                if (!CampaignCustomerService.LostReasons.Contains(request.LostReason ?? ""))
                {
                    throw new ValidationException("Trường lostReason là bắt buộc và phải hợp lệ khi trạng thái là LOST.");
                }

                var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
                if ((note is null && request.LostReason == "OTHER") || note?.Length > MaxLostNoteLength)
                {
                    throw new ValidationException(
                        $"Trường note tối đa {MaxLostNoteLength} ký tự và là bắt buộc khi lostReason là OTHER.");
                }

                customer.LostReason = request.LostReason;
                customer.LostNote = note;
                break;
        }

        // Every status but CLOSED mirrors onto the lead Work's status (CAMPAIGN_CONTRACT.md §5.6), LOST ends it with
        // an outcome: a WorkActivity is recorded only when the mirrored status actually changes.
        if (customer.Work is { } leadWork)
        {
            var mirroredStatus = MirroredStatus(status);
            if (status == CampaignContactStatus.Lost)
            {
                await EndLeadWorkAsync(leadWork, customer, employee.Id, request.MistakenTransactionIds ?? [], now, cancellationToken);
            }
            else if (leadWork.Status != mirroredStatus)
            {
                leadWork.Status = mirroredStatus;
                leadWork.UpdatedAt = now;
                db.WorkActivities.Add(new WorkActivity
                {
                    Id = Guid.NewGuid(),
                    WorkId = leadWork.Id,
                    ActorEmployeeId = employee.Id,
                    Action = "STATUS_CHANGED",
                    Message = "Cập nhật theo trạng thái liên hệ khách hàng.",
                    CreatedAt = now,
                });
            }
        }

        customer.ContactStatus = status;
        customer.UpdatedAt = now;
        customer.UpdatedBy = currentUserId;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (PostgresConflict.IsUniqueViolation(ex))
        {
            // A concurrent close took the same work-code sequence number; nothing was saved, so the caller can retry.
            throw new ConflictException("Có một lượt tạo công việc khác đang chạy cho chiến dịch này, vui lòng thử lại.");
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return CampaignCustomerService.ToDto(customer, employee, closedWorkType, viewerCanReopen: true);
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

        var now = DateTimeOffset.UtcNow;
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
            work.Status = MirroredStatus(customer.ContactStatus);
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

    private static WorkStatus MirroredStatus(CampaignContactStatus status) =>
        status == CampaignContactStatus.NotContacted ? WorkStatus.New : WorkStatus.InProgress;

    private async Task EndLeadWorkAsync(
        Work work,
        CampaignCustomer customer,
        Guid actorId,
        IReadOnlyList<Guid> mistakenTransactionIds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // The rule of Cancel, not of Close or Stop: a submitted result has to be settled first.
        if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Cancel, out _))
        {
            throw new BusinessRuleException(ErrorCodes.WorkInvalidState, null, 409);
        }

        await WorkService.MarkMistakenAsync(db, work.Id, mistakenTransactionIds, now, cancellationToken);
        (work.Status, work.Outcome) = LostOutcomes[customer.LostReason!];
        work.CompletedAt = now;
        work.UpdatedAt = now;
        db.WorkActivities.Add(WorkService.EndedActivity(work, actorId, customer.LostReason, customer.LostNote, mistakenTransactionIds, now));
    }

    // Set before reconciliation, which compares the Work's CIF with the imported transaction.
    private async Task AssignCifAsync(CampaignCustomer customer, Work work, string? requestedCif, CancellationToken cancellationToken)
    {
        var cif = requestedCif?.Trim().ToUpperInvariant();
        if (cif is null or { Length: 0 or > 50 })
        {
            throw new ValidationException("Trường customerCif là bắt buộc, tối đa 50 ký tự, khi chốt khách hàng chưa có CIF.");
        }

        if (await db.CampaignCustomers.AnyAsync(
            c => c.BusinessCampaignId == customer.BusinessCampaignId && c.CustomerCif == cif, cancellationToken))
        {
            throw CifTaken();
        }

        var identities = await CustomerKpiCreditService.ResolveCustomersAsync(db, new() { [cif] = customer.CustomerName }, cancellationToken);
        customer.CustomerId = identities[cif].Id;
        customer.CustomerCif = cif;
        work.CustomerCif = cif;
    }

    private static ConflictException CifTaken() => new(
        ErrorCodes.GetDefaultMessage(ErrorCodes.CampaignCustomerCifTaken), ErrorCodes.CampaignCustomerCifTaken);

    private Task<Employee?> ResolveEmployeeAsync(Guid userId, CancellationToken cancellationToken) =>
        CampaignCustomerService.ResolveEmployeeAsync(db, userId, cancellationToken);
}
