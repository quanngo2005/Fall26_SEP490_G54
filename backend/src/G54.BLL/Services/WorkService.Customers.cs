using System.Linq.Expressions;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Dtos.Work;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// The customers an employee handles and what the bank has done for one customer (docs/api/WORK_CONTRACT.md §3.8, §3.9).
public sealed partial class WorkService
{
    private const string NoCifReason = "NO_CIF";
    private const int MaxServiceHistory = 50;

    public async Task<MyCustomerListDto> GetMyCustomersAsync(
        Guid accountId,
        MyCustomerFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (filter is { CampaignId: not null, OutsideCampaigns: true })
        {
            throw new ValidationException("campaignId và outsideCampaigns không dùng cùng lúc.");
        }

        var group = CustomerGroups.Parse(filter.Group);
        var caller = await ResolveCallerAsync(accountId, cancellationToken);
        var today = time.GetBusinessToday();
        var quarterStart = QuarterStart(today);
        var rows = await LoadMyCustomerWorksAsync(caller.EmployeeId, filter, cancellationToken);

        // One employee holds hundreds of works, so the works of one customer are put together here rather than in SQL.
        var customers = rows
            .GroupBy(r => r.Cif ?? r.Phone ?? r.WorkId.ToString())
            .Select(g =>
            {
                var main = g.OrderBy(r => IsOpen(r.Status) ? 0 : 1).ThenByDescending(r => r.UpdatedAt).First();
                return new MyCustomerDto(
                    main.Cif,
                    main.Name,
                    main.Phone,
                    main.Cif is null || (main.CifOpenedOn >= quarterStart && main.CifOpenedOn <= today),
                    GroupOf(main),
                    main.WorkId,
                    main.Code,
                    main.Status.ToEnumString(),
                    main.WorkTypeName,
                    main.CampaignId,
                    main.CampaignName,
                    main.Lead?.Id,
                    main.Lead?.MissedCallCount ?? 0,
                    main.LastContact?.CreatedAt,
                    main.NextStepType,
                    main.NextStepAt,
                    g.Count(r => IsOpen(r.Status)),
                    g.Count());
            })
            .Where(c => !filter.NewOnly || c.IsNew)
            .Where(c => MatchesSearch(c, filter.Search))
            .ToList();

        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var selected = customers.Where(c => group is null || c.Group == group).ToList();
        var endOfToday = new DateTimeOffset(today.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeProviderExtensions.BusinessUtcOffset);
        var items = selected
            .OrderBy(c => c.NextStepAt < endOfToday && c.Group is not (CustomerGroups.Agreed or CustomerGroups.Lost) ? 0 : GroupOrder(c.Group))
            .ThenBy(c => c.NextStepAt ?? DateTimeOffset.MaxValue)
            .ThenBy(c => c.CustomerName, StringComparer.Ordinal)
            .ThenBy(c => c.WorkId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();
        return new MyCustomerListDto(
            new PagedResult<MyCustomerDto>(items, selected.Count, page, pageSize),
            CustomerGroups.All.Select(g => new CampaignCustomerStatusCountDto(g, customers.Count(c => c.Group == g))).ToList());
    }

    public async Task<ServiceHistoryDto?> GetServiceHistoryAsync(Guid id, Guid accountId, CancellationToken cancellationToken = default)
    {
        var caller = await ResolveCallerAsync(accountId, cancellationToken);
        var work = await FindVisibleWorkAsync(id, caller, cancellationToken);
        if (work is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(work.CustomerCif))
        {
            return new ServiceHistoryDto(null, NoCifReason, []);
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(unitOfWork.Departments.Query(), cancellationToken);
        var visibleDepartments = AccessScope.DepartmentsInScope(caller.Level, caller.DepartmentId, hierarchy);
        var works = unitOfWork.Works.Query().Where(w => w.CustomerCif == work.CustomerCif || (w.CustomerId != null && w.CustomerId == work.CustomerId));
        return new ServiceHistoryDto(
            work.CustomerCif, null, await LoadServiceHistoryAsync(db, works, caller.EmployeeId, caller.Level, visibleDepartments, cancellationToken));
    }

    /// <summary>The latest of <paramref name="works"/>. The code and the KPI belong to whoever handled the work; others only learn which service was used.</summary>
    /// <param name="level">The caller's <c>work:read</c> scope, with the departments it covers.</param>
    internal static async Task<List<ServiceHistoryItemDto>> LoadServiceHistoryAsync(
        AppDbContext db, IQueryable<Work> works, Guid employeeId, int level, HashSet<Guid>? visibleDepartments, CancellationToken cancellationToken)
    {
        var rows = await works
            .Where(w => w.Outcome != WorkOutcome.CreatedByMistake)
            .OrderByDescending(w => w.UpdatedAt)
            .ThenBy(w => w.Id)
            .Take(MaxServiceHistory)
            .Select(w => new
            {
                w.Id,
                WorkTypeName = w.WorkType != null ? w.WorkType.Name : null,
                CampaignName = w.BusinessCampaign != null ? w.BusinessCampaign.Name : null,
                w.AssigneeEmployeeId,
                HandledBy = w.AssigneeEmployee.FullName,
                w.AssigneeEmployee.ManagerId,
                w.AssigneeEmployee.DepartmentId,
                w.Status,
                w.Outcome,
                w.CompletedAt,
                w.UpdatedAt,
            })
            .ToListAsync(cancellationToken);

        var readable = rows
            .Where(r => level >= AccessScope.AllLevel || r.AssigneeEmployeeId == employeeId || r.ManagerId == employeeId
                || (visibleDepartments is not null && visibleDepartments.Contains(r.DepartmentId)))
            .Select(r => r.Id)
            .ToHashSet();
        var transactions = db.WorkTransactions.AsNoTracking();
        var codes = (await transactions
                .Where(t => readable.Contains(t.WorkId) && t.Reason != WorkTransactionReason.EnteredByMistake)
                .Select(t => new { t.WorkId, t.TransactionCode })
                .ToListAsync(cancellationToken))
            .ToLookup(t => t.WorkId, t => t.TransactionCode);
        var kpis = await WorkKpiStatus.LoadAsync(db.Works.AsNoTracking(), transactions, readable, cancellationToken);
        return rows
            .Select(r => new ServiceHistoryItemDto(
                r.WorkTypeName,
                r.CampaignName,
                r.HandledBy,
                r.Status.ToEnumString(),
                r.Outcome,
                r.CompletedAt,
                r.UpdatedAt,
                readable.Contains(r.Id) ? r.Id : null,
                readable.Contains(r.Id) ? codes[r.Id].ToList() : null,
                kpis.GetValueOrDefault(r.Id)))
            .ToList();
    }

    private async Task<List<MyCustomerWork>> LoadMyCustomerWorksAsync(
        Guid employeeId, MyCustomerFilterDto filter, CancellationToken cancellationToken)
    {
        Expression<Func<Work, bool>> inSource = filter switch
        {
            { CampaignId: { } campaignId } => w => w.BusinessCampaignId == campaignId,
            { OutsideCampaigns: true } => w => w.BusinessCampaignId == null,
            _ => w => true,
        };
        return await unitOfWork.Works.Query()
            .Where(w => w.AssigneeEmployeeId == employeeId && w.Outcome != WorkOutcome.CreatedByMistake
                && (w.CustomerCif != null || w.CustomerName != null || w.CustomerPhone != null))
            .Where(inSource)
            .Select(w => new MyCustomerWork
            {
                WorkId = w.Id,
                Code = w.Code,
                Status = w.Status,
                Outcome = w.Outcome,
                Cif = w.CustomerCif,
                Name = w.CustomerName,
                Phone = w.CustomerPhone,
                CifOpenedOn = db.Customers.Where(c => c.Id == w.CustomerId).Select(c => c.CifOpenedOn).FirstOrDefault(),
                WorkTypeName = w.WorkType != null ? w.WorkType.Name : null,
                CampaignId = w.BusinessCampaignId,
                CampaignName = w.BusinessCampaign != null ? w.BusinessCampaign.Name : null,
                NextStepType = w.NextStepType,
                NextStepAt = w.NextStepAt,
                UpdatedAt = w.UpdatedAt,
                Lead = db.CampaignCustomers.Where(c => c.WorkId == w.Id).Select(c => new MyCustomerLead
                {
                    Id = c.Id,
                    ContactStatus = c.ContactStatus,
                    CallAnswered = c.CallAnswered,
                    MissedCallCount = c.MissedCallCount,
                }).FirstOrDefault(),
                LastContact = db.WorkActivities.Where(a => a.WorkId == w.Id && a.ContactResult != null && a.UndoneAt == null)
                    .OrderByDescending(a => a.CreatedAt)
                    .Select(a => new MyCustomerContact { Result = a.ContactResult!, CreatedAt = a.CreatedAt })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
    }

    /// <summary>A customer outside a campaign has no contact status, so the work and its last contact stand in for it.</summary>
    private static string GroupOf(MyCustomerWork work) => work switch
    {
        { Lead: { } lead } => CustomerGroups.Of(lead.ContactStatus, lead.CallAnswered),
        { Status: WorkStatus.Verified } or { Status: WorkStatus.Done, Outcome: null or WorkOutcome.Success } => CustomerGroups.Agreed,
        { Status: WorkStatus.Done or WorkStatus.Cancelled } => CustomerGroups.Lost,
        { LastContact.Result: ContactResult.NoAnswer } => CustomerGroups.Unreached,
        { LastContact: null, Status: WorkStatus.New } => CustomerGroups.NotContacted,
        _ => CustomerGroups.InProgress,
    };

    private static int GroupOrder(string group) => group switch
    {
        CustomerGroups.InProgress => 1,
        CustomerGroups.NotContacted => 2,
        CustomerGroups.Unreached => 3,
        CustomerGroups.Agreed => 4,
        _ => 5,
    };

    private static bool IsOpen(WorkStatus status) => WorkStatusGroups.Open.Contains(status);

    private static bool MatchesSearch(MyCustomerDto customer, string? search)
    {
        var text = search?.Trim();
        return string.IsNullOrEmpty(text)
            || new[] { customer.CustomerName, customer.CustomerCif, customer.Phone }
                .Any(value => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true);
    }

    private sealed class MyCustomerWork
    {
        public Guid WorkId { get; init; }

        public string Code { get; init; } = null!;

        public WorkStatus Status { get; init; }

        public string? Outcome { get; init; }

        public string? Cif { get; init; }

        public string? Name { get; init; }

        public string? Phone { get; init; }

        public DateOnly? CifOpenedOn { get; init; }

        public string? WorkTypeName { get; init; }

        public Guid? CampaignId { get; init; }

        public string? CampaignName { get; init; }

        public string? NextStepType { get; init; }

        public DateTimeOffset? NextStepAt { get; init; }

        public DateTimeOffset UpdatedAt { get; init; }

        public MyCustomerLead? Lead { get; init; }

        public MyCustomerContact? LastContact { get; init; }
    }

    private sealed class MyCustomerLead
    {
        public Guid Id { get; init; }

        public CampaignContactStatus ContactStatus { get; init; }

        public bool? CallAnswered { get; init; }

        public int MissedCallCount { get; init; }
    }

    private sealed class MyCustomerContact
    {
        public string Result { get; init; } = null!;

        public DateTimeOffset CreatedAt { get; init; }
    }
}
