using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Customer;
using G54.BLL.Dtos.Work;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

/// <summary>"My customers": who to contact today, and why.</summary>
public sealed partial class CustomerCareService(
    AppDbContext db, TimeProvider time, IOptions<SystemParametersOptions> parameters, IPermissionService permissions) : ICustomerCareService
{
    // When one contact had several results, the first of these stands for it.
    private static readonly string[] ResultOrder =
    [
        ContactResult.Agreed, ContactResult.WantsMore, ContactResult.NeedsSupport, ContactResult.Complaint,
        ContactResult.Talked, ContactResult.Lost, ContactResult.NoAnswer,
    ];

    public async Task<CustomerCareListDto> GetMyCustomersAsync(
        Guid userId, CustomerCareFilterDto filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var view = WorkListView.Parse(filter.View, "view", [.. CustomerCareViews.All]) ?? CustomerCareViews.Today;
        var group = CustomerGroups.Parse(filter.Group);
        if (filter is { CampaignId: not null, OutsideCampaigns: true } || (group is not null && filter.CampaignId is null))
        {
            throw new ValidationException("campaignId không dùng cùng outsideCampaigns; group chỉ dùng cùng campaignId.");
        }

        var viewer = await ResolveViewerAsync(userId, AccessScope.OwnLevel, cancellationToken);
        var all = await LoadAsync(Mine(viewer.EmployeeId), viewer, cancellationToken);
        var found = all.FindAll(c => IsInSource(c, filter, group) && (!filter.NewOnly || IsNew(c.Customer)) && MatchesSearch(c.Customer, filter.Search));
        var selected = found.FindAll(c => IsIn(c, view));

        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var rows = selected
            .OrderBy(c => c.Reasons.Count > 0 ? IndexOf(CustomerCareReasons.All, c.Reasons[0].Code) : CustomerCareReasons.All.Count)
            .ThenBy(c => c.NextStep?.At ?? DateTimeOffset.MaxValue)
            .ThenByDescending(c => c.SilentDays)
            .ThenBy(c => c.Customer.FullName, StringComparer.Ordinal)
            .ThenBy(c => c.Customer.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();
        return new CustomerCareListDto(
            new PagedResult<CustomerCareDto>(await ToDtosAsync(rows, viewer, cancellationToken), selected.Count, page, pageSize),
            CustomerCareViews.All.ToDictionary(v => v, v => found.Count(c => IsIn(c, v))),
            SourcesOf(all),
            filter.CampaignId is { } campaignId ? await LoadCampaignAsync(campaignId, all, viewer, cancellationToken) : null);
    }

    /// <summary>§3: I look after the customer, or hold an open invitation or an open work of theirs.</summary>
    private IQueryable<Customer> Mine(Guid employeeId) => db.Customers.AsNoTracking().Where(c =>
        c.OwnerEmployeeId == employeeId
        || db.CampaignCustomers.Any(l => l.CustomerId == c.Id && l.AssigneeEmployeeId == employeeId
            && l.BusinessCampaign.Status == BusinessCampaignStatus.Running
            && l.ContactStatus != CampaignContactStatus.Closed && l.ContactStatus != CampaignContactStatus.Lost)
        || db.Works.Any(w => w.CustomerId == c.Id && w.AssigneeEmployeeId == employeeId && WorkStatusGroups.Open.Contains(w.Status)));

    private async Task<Viewer> ResolveViewerAsync(Guid userId, int level, CancellationToken cancellationToken)
    {
        var employee = await CampaignCustomerService.ResolveEmployeeAsync(db, userId, cancellationToken)
            ?? throw new ForbiddenException("Không xác định được nhân sự thực hiện thao tác.");
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments, cancellationToken);
        return new Viewer(
            employee.Id,
            level,
            AccessScope.DepartmentsInScope(level, employee.DepartmentId, hierarchy) ?? [],
            AccessScope.DepartmentsInScope(AccessScope.BranchLevel, employee.DepartmentId, hierarchy) ?? []);
    }

    private async Task<List<Care>> LoadAsync(IQueryable<Customer> query, Viewer viewer, CancellationToken cancellationToken)
    {
        var customers = await query.ToListAsync(cancellationToken);
        var ids = customers.ConvertAll(c => c.Id);
        var leads = (await db.CampaignCustomers.AsNoTracking()
                .Where(l => ids.Contains(l.CustomerId!.Value)
                    && (viewer.SeesAll || l.AssigneeEmployeeId == viewer.EmployeeId || viewer.Departments.Contains(l.AssigneeEmployee!.DepartmentId)))
                .Select(l => new Lead(
                    l.Id, l.CustomerId!.Value, l.WorkId, l.ContactStatus, l.CallAnswered, l.AssignedAt, l.NextStepType, l.NextStepAt,
                    l.BusinessCampaignId, l.BusinessCampaign.Code, l.BusinessCampaign.Name, l.BusinessCampaign.Status, l.BusinessCampaign.EndDate))
                .ToListAsync(cancellationToken))
            .ToLookup(l => l.CustomerId);
        var works = (await db.Works.AsNoTracking()
                .Where(w => ids.Contains(w.CustomerId!.Value) && w.Outcome != WorkOutcome.CreatedByMistake)
                .Select(w => new CareWork(
                    w.Id, w.CustomerId!.Value, w.AssigneeEmployeeId, w.AssigneeEmployee.FullName, w.AssigneeEmployee.DepartmentId,
                    w.WorkType != null ? w.WorkType.Name : null, w.Status, w.Outcome, w.PlannedEndDate, w.BusinessCampaignId))
                .ToListAsync(cancellationToken))
            .ToLookup(w => w.CustomerId);
        var contacted = await VisibleContacts(viewer)
            .Where(c => ids.Contains(c.CustomerId))
            .GroupBy(c => c.CustomerId)
            .Select(g => new { CustomerId = g.Key, At = g.Max(c => c.ContactedAt) })
            .ToDictionaryAsync(c => c.CustomerId, c => c.At, cancellationToken);
        return customers.ConvertAll(c => BuildCare(
            c, [.. leads[c.Id]], [.. works[c.Id]], contacted.TryGetValue(c.Id, out var at) ? at : null));
    }

    /// <summary>§3: contacts of the caller's branch; employees of another branch never see each other's.</summary>
    private IQueryable<CustomerContact> VisibleContacts(Viewer viewer) => db.CustomerContacts.AsNoTracking().Where(c =>
        c.UndoneAt == null && (viewer.SeesAll || c.EmployeeId == viewer.EmployeeId || viewer.Branch.Contains(c.Employee.DepartmentId)));

    private Care BuildCare(Customer customer, List<Lead> leads, List<CareWork> works, DateTimeOffset? contactedAt)
    {
        var open = leads.FindAll(l => l.IsOpen).OrderBy(l => l.EndDate).ThenBy(l => l.Id).ToList();
        var next = open.Select(l => (Type: l.NextStepType, At: l.NextStepAt))
            .Append((Type: customer.NextStepType, At: customer.NextStepAt))
            .Where(n => n.Type is not null && n.At is not null)
            .OrderBy(n => n.At)
            .Select(n => new WorkContactNextStepDto(n.Type!, n.At!.Value))
            .FirstOrDefault();
        var isNever = contactedAt is null && open.Count > 0 && open.TrueForAll(l => l.ContactStatus == CampaignContactStatus.NotContacted);
        var silentDays = contactedAt is { } last ? DaysSince(last)
            : isNever ? open.Max(l => l.AssignedAt is { } assigned ? DaysSince(assigned) : 0)
            : 0;

        List<CustomerCareReasonDto> reasons = [];
        if (next?.At is { } planned && DaysSince(planned) is >= 0 and var days)
        {
            reasons.Add(new(days > 0 ? CustomerCareReasons.AppointmentLate : CustomerCareReasons.AppointmentToday, days));
        }
        else if (next is null && open.Count > 0 && silentDays > parameters.Value.CustomerUnattendedDays)
        {
            reasons.Add(new(isNever ? CustomerCareReasons.NotContacted : CustomerCareReasons.NoFollowUp, silentDays));
        }

        return new Care(customer, leads, open, works, next, isNever, silentDays, reasons);
    }

    private async Task<List<CustomerCareDto>> ToDtosAsync(List<Care> rows, Viewer viewer, CancellationToken cancellationToken)
    {
        var ids = rows.ConvertAll(c => c.Customer.Id);
        var contacts = (await VisibleContacts(viewer).Include(c => c.Results)
                .Where(c => ids.Contains(c.CustomerId))
                .OrderByDescending(c => c.ContactedAt)
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.CustomerId);
        var campaignIds = rows.SelectMany(c => c.OpenLeads).Select(l => l.CampaignId).Distinct().ToList();
        var products = (await db.CampaignWorkTypes.AsNoTracking()
                .Where(t => campaignIds.Contains(t.BusinessCampaignId))
                .Select(t => new { t.BusinessCampaignId, t.WorkTypeId, t.WorkType.Name })
                .ToListAsync(cancellationToken))
            .ToLookup(t => t.BusinessCampaignId);
        return rows.ConvertAll(care =>
        {
            var last = contacts[care.Customer.Id].FirstOrDefault();
            return new CustomerCareDto(
                care.Customer.Id,
                care.Customer.FullName,
                care.Customer.Cif,
                care.Customer.Phone,
                IsNew(care.Customer),
                last is null ? null : new(
                    last.ContactedAt,
                    last.Channel,
                    last.Results.OrderBy(r => IndexOf(ResultOrder, r.Result)).FirstOrDefault()?.Result,
                    last.EmployeeId == viewer.EmployeeId ? last.Note : null),
                care.NextStep,
                care.Reasons,
                care.OpenLeads.ConvertAll(l =>
                {
                    var product = products[l.CampaignId].FirstOrDefault();
                    return new CustomerInvitationDto(
                        l.Id, l.CampaignId, l.CampaignCode, l.CampaignName, product?.WorkTypeId, product?.Name,
                        l.ContactStatus.ToEnumString(), l.Group, l.EndDate);
                }),
                OpenWorksOf(care, viewer),
                [.. care.Works.Where(w => w.IsUsed && w.WorkTypeName is not null).Select(w => w.WorkTypeName!).Distinct()]);
        });
    }

    /// <summary>A work that still waits for an open invitation is that invitation, so it is not listed twice.</summary>
    private static List<CustomerOpenWorkDto> OpenWorksOf(Care care, Viewer viewer) =>
        [.. care.Works
            .Where(w => w.IsOpen && !care.OpenLeads.Exists(l => l.WorkId == w.Id))
            .OrderBy(w => w.PlannedEndDate ?? DateOnly.MaxValue)
            .ThenBy(w => w.Id)
            .Select(w => new CustomerOpenWorkDto(
                viewer.CanRead(w.AssigneeId, w.DepartmentId) ? w.Id : null, w.WorkTypeName, w.Status.ToEnumString(), w.PlannedEndDate, w.AssigneeName))];

    private async Task<CustomerCareCampaignDto?> LoadCampaignAsync(Guid campaignId, List<Care> mine, Viewer viewer, CancellationToken cancellationToken)
    {
        if (mine.SelectMany(c => c.Leads).FirstOrDefault(l => l.CampaignId == campaignId) is not { } campaign)
        {
            return null;
        }

        var ids = mine.ConvertAll(c => c.Customer.Id);
        var figures = await CampaignCustomerService.LoadFiguresAsync(
            db,
            db.CampaignCustomers.AsNoTracking().Where(l => l.BusinessCampaignId == campaignId
                && l.AssigneeEmployeeId == viewer.EmployeeId && ids.Contains(l.CustomerId!.Value)),
            cancellationToken);
        return new CustomerCareCampaignDto(
            campaignId, campaign.CampaignCode, campaign.CampaignName, campaign.IsEnded,
            campaign.EndDate.DayNumber - time.GetBusinessToday().DayNumber, figures.ByGroup, figures.CoreConfirmed);
    }

    private static CustomerSourcesDto SourcesOf(List<Care> customers) => new(
        customers.SelectMany(c => c.Leads)
            .GroupBy(l => l.CampaignId)
            .Select(g => (Campaign: g.First(), Count: g.Select(l => l.CustomerId).Distinct().Count()))
            .OrderBy(g => g.Campaign.IsEnded)
            .ThenBy(g => g.Campaign.CampaignCode, StringComparer.Ordinal)
            .Select(g => new CustomerSourceCampaignDto(
                g.Campaign.CampaignId, g.Campaign.CampaignCode, g.Campaign.CampaignName, g.Campaign.IsEnded, g.Count))
            .ToList(),
        customers.Count(IsOutsideCampaigns));

    private static bool IsOutsideCampaigns(Care care) => care.Leads.Count == 0 || care.Works.Exists(w => w.CampaignId is null);

    private static bool IsInSource(Care care, CustomerCareFilterDto filter, string? group) =>
        filter.CampaignId is { } campaignId
            ? care.Leads.Exists(l => l.CampaignId == campaignId && (group is null || l.Group == group))
            : !filter.OutsideCampaigns || IsOutsideCampaigns(care);

    private static bool IsIn(Care care, string view) => view switch
    {
        CustomerCareViews.Today => care.Reasons.Count > 0,
        CustomerCareViews.Late => care.Reasons.Exists(r => r.Code == CustomerCareReasons.AppointmentLate),
        CustomerCareViews.Due => care.Reasons.Exists(r => r.Code == CustomerCareReasons.AppointmentToday),
        CustomerCareViews.Never => care.IsNever,
        CustomerCareViews.Inviting => care.OpenLeads.Count > 0,
        CustomerCareViews.Using => care.Works.Exists(w => w.IsUsed),
        _ => true,
    };

    private static bool MatchesSearch(Customer customer, string? search)
    {
        var text = search?.Trim();
        return string.IsNullOrEmpty(text)
            || customer.FullName?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
            || customer.Cif?.Contains(text, StringComparison.OrdinalIgnoreCase) == true
            || customer.Phone?.Contains(text.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal) == true;
    }

    private bool IsNew(Customer customer)
    {
        var today = time.GetBusinessToday();
        return customer.Cif is null || (customer.CifOpenedOn >= WorkService.QuarterStart(today) && customer.CifOpenedOn <= today);
    }

    /// <summary>Whole business days up to today; negative for a day still to come.</summary>
    private int DaysSince(DateTimeOffset at) =>
        time.GetBusinessToday().DayNumber - DateOnly.FromDateTime(at.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime).DayNumber;

    private static int IndexOf(IReadOnlyList<string> order, string value) => order.TakeWhile(o => o != value).Count();

    /// <param name="Departments">Whose invitations and works the caller may read, besides their own.</param>
    /// <param name="Branch">Whose contacts the caller sees.</param>
    private sealed record Viewer(Guid EmployeeId, int Level, HashSet<Guid> Departments, HashSet<Guid> Branch)
    {
        public bool SeesAll => Level >= AccessScope.AllLevel;

        public bool CanRead(Guid employeeId, Guid departmentId) => SeesAll || employeeId == EmployeeId || Departments.Contains(departmentId);
    }

    private sealed record Care(
        Customer Customer,
        List<Lead> Leads,
        List<Lead> OpenLeads,
        List<CareWork> Works,
        WorkContactNextStepDto? NextStep,
        bool IsNever,
        int SilentDays,
        List<CustomerCareReasonDto> Reasons);

    private sealed record Lead(
        Guid Id,
        Guid CustomerId,
        Guid? WorkId,
        CampaignContactStatus ContactStatus,
        bool? CallAnswered,
        DateTimeOffset? AssignedAt,
        string? NextStepType,
        DateTimeOffset? NextStepAt,
        Guid CampaignId,
        string CampaignCode,
        string CampaignName,
        BusinessCampaignStatus CampaignStatus,
        DateOnly EndDate)
    {
        public bool IsEnded => CampaignStatus != BusinessCampaignStatus.Running;

        public bool IsOpen => !IsEnded && !CampaignCustomerService.IsFinal(ContactStatus);

        public string Group => CustomerGroups.Of(ContactStatus, CallAnswered);
    }

    private sealed record CareWork(
        Guid Id,
        Guid CustomerId,
        Guid AssigneeId,
        string AssigneeName,
        Guid DepartmentId,
        string? WorkTypeName,
        WorkStatus Status,
        string? Outcome,
        DateOnly? PlannedEndDate,
        Guid? CampaignId)
    {
        public bool IsOpen => WorkStatusGroups.Open.Contains(Status);

        public bool IsUsed => Status == WorkStatus.Verified || (Status == WorkStatus.Done && Outcome is null or WorkOutcome.Success);
    }
}
