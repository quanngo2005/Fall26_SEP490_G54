using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Work;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// One customer (docs/api/CUSTOMER_CARE_CONTRACT.md §4.2, §4.3, §4.7).
public sealed partial class CustomerCareService
{
    private const int RecentContacts = 3;

    public async Task<CustomerDetailDto> GetAsync(Guid customerId, Guid userId, CancellationToken cancellationToken = default)
    {
        var (viewer, granted) = await ResolveReaderAsync(userId, cancellationToken);
        var care = (await LoadAsync(InScope(viewer).Where(c => c.Id == customerId), viewer, cancellationToken)).SingleOrDefault()
            ?? throw NotFound(customerId);
        var owner = await db.Employees.AsNoTracking()
            .Where(e => e.Id == care.Customer.OwnerEmployeeId)
            .Select(e => new CustomerOwnerDto(e.Id, e.FullName))
            .SingleOrDefaultAsync(cancellationToken);
        var canContact = AccessScope.LevelFor(granted, "customer", "contact") >= AccessScope.OwnLevel
            && await Mine(viewer.EmployeeId).AnyAsync(c => c.Id == customerId, cancellationToken);
        return new CustomerDetailDto((await ToDtosAsync([care], viewer, cancellationToken))[0])
        {
            Owner = owner,
            Sources = SourcesOf([care]),
            CanContact = canContact,
        };
    }

    public async Task<PagedResult<CustomerTimelineItemDto>> GetTimelineAsync(
        Guid customerId, Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var (viewer, _) = await ResolveReaderAsync(userId, cancellationToken);
        await RequireAsync(InScope(viewer), customerId, cancellationToken);

        var items = await LoadContactsAsync(customerId, viewer, null, cancellationToken);

        // A work still waiting for its invitation was prepared by the allocation: nothing has happened for the customer yet.
        var works = db.Works.AsNoTracking().Where(w => w.CustomerId == customerId && w.Outcome != WorkOutcome.CreatedByMistake);
        items.AddRange(await works
            .Where(w => !db.CampaignCustomers.Any(l => l.WorkId == w.Id && l.ContactStatus != CampaignContactStatus.Closed))
            .Select(w => new CustomerTimelineItemDto(
                w.AssignedAt, CustomerTimelineKinds.WorkCreated, w.AssigneeEmployee.FullName, null, null, null, null,
                w.WorkType != null ? w.WorkType.Name : null))
            .ToListAsync(cancellationToken));
        items.AddRange(await works
            .SelectMany(w => w.ResultSubmissions)
            .Where(s => s.Status != SubmissionStatus.Draft && s.Status != SubmissionStatus.Withdrawn)
            .Select(s => new CustomerTimelineItemDto(
                s.SubmittedAt, CustomerTimelineKinds.ResultSubmitted, s.SubmitterEmployee.FullName, null, null, null, null,
                s.Work.WorkType != null ? s.Work.WorkType.Name : null))
            .ToListAsync(cancellationToken));

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        return new PagedResult<CustomerTimelineItemDto>(
            [.. items.OrderByDescending(i => i.At).ThenBy(i => i.Kind, StringComparer.Ordinal).Skip((page - 1) * pageSize).Take(pageSize)],
            items.Count, page, pageSize);
    }

    public async Task<ServiceHistoryDto> GetServiceHistoryAsync(Guid customerId, Guid userId, CancellationToken cancellationToken = default)
    {
        var (viewer, granted) = await ResolveReaderAsync(userId, cancellationToken);
        var customer = await InScope(viewer).SingleOrDefaultAsync(c => c.Id == customerId, cancellationToken) ?? throw NotFound(customerId);
        var works = await ResolveViewerAsync(userId, AccessScope.LevelFor(granted, "work", "read"), cancellationToken);
        return new ServiceHistoryDto(customer.Cif, null, await WorkService.LoadServiceHistoryAsync(
            db,
            db.Works.AsNoTracking().Where(w => w.CustomerId == customerId || (customer.Cif != null && w.CustomerCif == customer.Cif)),
            works.EmployeeId, works.Level, works.Departments, cancellationToken));
    }

    public async Task<CustomerContactFormDto> GetContactFormAsync(Guid customerId, Guid userId, CancellationToken cancellationToken = default)
    {
        var viewer = await ResolveViewerAsync(userId, AccessScope.OwnLevel, cancellationToken);
        var care = (await LoadAsync(Mine(viewer.EmployeeId).Where(c => c.Id == customerId), viewer, cancellationToken)).SingleOrDefault()
            ?? throw NotFound(customerId);
        var row = (await ToDtosAsync([care], viewer, cancellationToken))[0];

        List<CustomerContactFormInvitationDto> invitations = [];
        foreach (var invitation in row.Invitations)
        {
            var lead = await db.CampaignCustomers.AsNoTracking().SingleAsync(l => l.Id == invitation.CampaignCustomerId, cancellationToken);
            var hasTalked = await CustomerContactService.HasTalkedAsync(db, lead, cancellationToken);
            invitations.Add(new(
                invitation,
                lead.Note,
                [.. CustomerContactService.Channels.SelectMany(
                    _ => CustomerContactService.InvitationResults,
                    (channel, result) => new CustomerContactFormOptionDto(
                        channel, result, ContactSteps.LockReason(lead.ContactStatus, channel, result, null, hasTalked)))]));
        }

        var position = await db.Employees.Where(e => e.Id == viewer.EmployeeId).Select(e => e.JobPositionId).SingleAsync(cancellationToken);
        var workTypes = await db.WorkTypes.AsNoTracking()
            .Where(t => t.Status == RecordStatus.Active && db.JobPositionWorkTypes.Any(p => p.WorkTypeId == t.Id && p.JobPositionId == position))
            .OrderBy(t => t.Name)
            .Select(t => new CustomerContactFormWorkTypeDto(t.Id, t.Code, t.Name))
            .ToListAsync(cancellationToken);
        var waiting = care.OpenLeads.ConvertAll(l => l.WorkId);
        var openWorks = await db.Works.AsNoTracking()
            .Where(w => w.CustomerId == customerId && w.AssigneeEmployeeId == viewer.EmployeeId && w.WorkType != null
                && WorkStatusGroups.Open.Contains(w.Status) && !waiting.Contains(w.Id))
            .OrderBy(w => w.PlannedEndDate)
            .Select(w => new CustomerContactFormWorkDto(w.Id, w.WorkType!.Id, w.WorkType.Name, w.PlannedEndDate))
            .ToListAsync(cancellationToken);
        return new CustomerContactFormDto(
            row.Id, row.Name, row.Cif, row.Phone,
            await LoadContactsAsync(customerId, viewer, RecentContacts, cancellationToken),
            row.NextStep?.At > time.GetBusinessNow() ? row.NextStep : null,
            invitations,
            care.Works.Exists(w => w.IsUsed),
            workTypes,
            openWorks);
    }

    public async Task<CustomerLookupResultDto> LookupAsync(Guid userId, CustomerLookupDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var cif = string.IsNullOrWhiteSpace(dto.Cif) ? null : dto.Cif.Trim().ToUpperInvariant();
        var phone = CampaignCustomerImportService.NormalizePhone(dto.Phone);
        if (cif is null && phone is null)
        {
            throw new ValidationException("Cần cif hoặc phone.");
        }

        var viewer = await ResolveViewerAsync(userId, AccessScope.OwnLevel, cancellationToken);

        // Customers with a CIF may share a phone; the one without is the customer a new work would be joined to.
        var found = await db.Customers.AsNoTracking()
            .Where(c => cif != null ? c.Cif == cif : c.Phone == phone)
            .OrderBy(c => c.Cif != null)
            .ThenBy(c => c.OwnerEmployeeId != viewer.EmployeeId)
            .ThenBy(c => c.Id)
            .Select(c => new
            {
                c.OwnerEmployeeId,
                OwnerName = c.OwnerEmployee != null ? c.OwnerEmployee.FullName : null,
                DepartmentId = c.OwnerEmployee != null ? c.OwnerEmployee.DepartmentId : (Guid?)null,
            })
            .FirstOrDefaultAsync(cancellationToken);
        var isMine = found?.OwnerEmployeeId == viewer.EmployeeId;
        var isSameBranch = found?.DepartmentId is { } departmentId && viewer.Branch.Contains(departmentId);
        return new CustomerLookupResultDto(found is not null, isMine || isSameBranch ? found!.OwnerName : null, isMine);
    }

    private async Task<List<CustomerTimelineItemDto>> LoadContactsAsync(Guid customerId, Viewer viewer, int? take, CancellationToken cancellationToken)
    {
        var query = VisibleContacts(viewer).Where(c => c.CustomerId == customerId).OrderByDescending(c => c.ContactedAt);
        var contacts = await (take is { } count ? query.Take(count) : query)
            .Select(c => new
            {
                c.EmployeeId,
                EmployeeName = c.Employee.FullName,
                c.Channel,
                c.Note,
                c.NextStepType,
                c.NextStepAt,
                c.ContactedAt,
                Results = c.Results
                    .Select(r => new CustomerTimelineResultDto(r.Result, r.CampaignCustomer != null ? r.CampaignCustomer.BusinessCampaign.Code : null))
                    .ToList(),
            })
            .ToListAsync(cancellationToken);
        return contacts.ConvertAll(c => new CustomerTimelineItemDto(
            c.ContactedAt,
            CustomerTimelineKinds.Contact,
            c.EmployeeName,
            c.Channel,
            c.Results,
            c.EmployeeId == viewer.EmployeeId ? c.Note : null,
            c.NextStepType is null ? null : new WorkContactNextStepDto(c.NextStepType, c.NextStepAt)));
    }

    private async Task<(Viewer Viewer, IReadOnlyList<Dtos.Permission.UserPermissionDto> Granted)> ResolveReaderAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        var granted = await permissions.GetEffectivePermissionsAsync(userId, cancellationToken);
        return (await ResolveViewerAsync(userId, AccessScope.LevelFor(granted, "customer", "read"), cancellationToken), granted);
    }

    /// <summary>§3: my own customers; a manager also those an employee of the department or the branch looks after or has served.</summary>
    private IQueryable<Customer> InScope(Viewer viewer) =>
        viewer.SeesAll ? db.Customers.AsNoTracking()
        : viewer.Departments.Count == 0 ? Mine(viewer.EmployeeId)
        : Mine(viewer.EmployeeId).Union(db.Customers.AsNoTracking().Where(c =>
            viewer.Departments.Contains(c.OwnerEmployee!.DepartmentId)
            || db.CampaignCustomers.Any(l => l.CustomerId == c.Id && viewer.Departments.Contains(l.AssigneeEmployee!.DepartmentId))
            || db.Works.Any(w => w.CustomerId == c.Id && viewer.Departments.Contains(w.AssigneeEmployee.DepartmentId))));

    private static async Task RequireAsync(IQueryable<Customer> scope, Guid customerId, CancellationToken cancellationToken)
    {
        if (!await scope.AnyAsync(c => c.Id == customerId, cancellationToken))
        {
            throw NotFound(customerId);
        }
    }

    private static NotFoundException NotFound(Guid customerId) => new("Khách hàng", customerId);
}
