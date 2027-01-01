using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.CampaignCustomer;
using G54.BLL.Dtos.Work;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// Filtered, paged work list (GET /works), limited to the caller's work:read scope.
public sealed partial class WorkService
{
    private static readonly int OwnScopeLevel = PermissionScopes.GetScopeLevel(PermissionScopes.Own);
    private static readonly int DepartmentScopeLevel = PermissionScopes.GetScopeLevel(PermissionScopes.Dept);
    private static readonly int BranchScopeLevel = PermissionScopes.GetScopeLevel(PermissionScopes.Branch);
    private static readonly int AllScopeLevel = PermissionScopes.GetScopeLevel(PermissionScopes.All);

    public async Task<PagedResult<WorkListItemDto>> GetWorksAsync(
        Guid accountId,
        WorkFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        var page = Math.Max(filter.Page, 1);
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);
        var statuses = ParseStatuses(filter.Status);
        var tab = WorkListView.Parse(filter.Tab, "tab", WorkListView.TabTodo, WorkListView.TabWaiting, WorkListView.Closed);
        var column = WorkListView.Parse(
            filter.Column, "column", WorkListView.ColumnNew, WorkListView.ColumnDoing, WorkListView.ColumnReview, WorkListView.Closed);
        var sort = WorkListView.Parse(filter.Sort, "sort", WorkListView.SortUrgency);
        var today = time.GetBusinessToday();
        var quarterStart = QuarterStart(today);
        var caller = await ResolveCallerAsync(accountId, cancellationToken);
        var query = InSource(await FilterAsync(caller, filter, cancellationToken), filter);
        if (statuses.Count > 0)
        {
            query = query.Where(w => statuses.Contains(w.Status));
        }

        var view = query.Classify(db.WorkTransactions).InTab(tab).InColumn(column).DueIn(ParseDue(filter), today);
        var totalCount = await view.CountAsync(cancellationToken);
        var rows = await view
            .Order(tab, column, sort, today)
            .ThenBy(w => w.Work.Code)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(w => new
            {
                w.Work.Id,
                w.Work.Code,
                w.Work.Title,
                w.Work.WorkTypeId,
                WorkTypeName = w.Work.WorkType != null ? w.Work.WorkType.Name : null,
                w.Work.BusinessCampaignId,
                w.Work.AssigneeEmployeeId,
                AssigneeCode = w.Work.AssigneeEmployee.EmployeeCode,
                AssigneeName = w.Work.AssigneeEmployee.FullName,
                DepartmentId = w.Work.AssigneeEmployee.DepartmentId,
                DepartmentCode = w.Work.AssigneeEmployee.Department.Code,
                DepartmentName = w.Work.AssigneeEmployee.Department.Name,
                w.Work.Priority,
                w.Work.Status,
                w.Work.PlannedStartDate,
                w.Work.PlannedEndDate,
                w.Work.UpdatedAt,
                w.Deadline,
                w.Work.Outcome,
                w.Work.CompletedAt,
                w.Work.CreationSource,
                w.Work.ExclusionConfirmedAt,
                ManagerId = w.Work.AssigneeEmployee.ManagerId,
                LeadStatus = db.CampaignCustomers
                    .Where(c => c.WorkId == w.Work.Id)
                    .Select(c => (CampaignContactStatus?)c.ContactStatus)
                    .FirstOrDefault(),
                LeadCallAnswered = db.CampaignCustomers.Where(c => c.WorkId == w.Work.Id).Select(c => c.CallAnswered).FirstOrDefault(),
                w.Work.CustomerCif,
                w.Work.CustomerName,
                w.Work.CustomerPhone,
                w.Work.NextStepType,
                w.Work.NextStepAt,
                HasResult = db.WorkTransactions.Any(t => t.WorkId == w.Work.Id && t.Reason != WorkTransactionReason.EnteredByMistake)
                    || w.Work.ResultSubmissions.Any(s => s.Status != SubmissionStatus.Withdrawn),
                w.NeedsFix,
                CampaignCode = w.Work.BusinessCampaign != null ? w.Work.BusinessCampaign.Code : null,
                CampaignName = w.Work.BusinessCampaign != null ? w.Work.BusinessCampaign.Name : null,
                CifOpenedOn = db.Customers.Where(c => c.Id == w.Work.CustomerId).Select(c => c.CifOpenedOn).FirstOrDefault(),
                TransactionCode = db.WorkTransactions
                    .Where(t => t.WorkId == w.Work.Id && t.Reason != WorkTransactionReason.EnteredByMistake)
                    .OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionCode).Select(t => t.TransactionCode).FirstOrDefault(),
                WrongCode = db.WorkTransactions
                    .Where(t => t.WorkId == w.Work.Id && t.Status == WorkTransactionStatus.NotMatched
                        && WorkListView.FixableReasons.Contains(t.Reason))
                    .OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionCode)
                    .Select(t => new WorkWrongCodeDto(t.TransactionCode, t.Reason!)).FirstOrDefault(),
                LatestSubmission = w.Work.ResultSubmissions.OrderByDescending(s => s.SubmissionNo)
                    .Select(s => new { s.Id, s.SubmissionNo, s.Status, s.SubmittedAt }).FirstOrDefault(),
                Return = w.Work.ResultSubmissions.Where(s => s.Status == SubmissionStatus.UnderReview)
                    .SelectMany(s => s.Verifications)
                    .Where(v => v.Decision == VerificationDecision.NeedMoreInfo)
                    .OrderByDescending(v => v.VerifiedAt)
                    .Select(v => new { v.ResultSubmissionId, v.Comment, By = v.VerifierEmployee.FullName }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var kpis = await WorkKpiStatus.LoadAsync(
            unitOfWork.Works.Query(), unitOfWork.Repository<WorkTransaction>().Query(), rows.Select(r => r.Id).ToList(), cancellationToken);
        var items = rows
            .Select(r => new WorkListItemDto(
                r.Id,
                r.Code,
                r.Title,
                r.WorkTypeId,
                r.WorkTypeName,
                r.BusinessCampaignId,
                r.AssigneeEmployeeId,
                r.AssigneeCode,
                r.AssigneeName,
                r.DepartmentId,
                r.DepartmentCode,
                r.DepartmentName,
                r.Priority.ToString(),
                r.Status.ToEnumString(),
                r.PlannedStartDate,
                r.PlannedEndDate,
                r.UpdatedAt,
                kpis[r.Id],
                r.Deadline,
                r.Outcome,
                r.CompletedAt,
                CanClose(r.Status, r.AssigneeEmployeeId, r.ManagerId, caller.EmployeeId, r.LeadStatus, r.HasResult),
                CanReopen(r.Status, r.AssigneeEmployeeId, caller.EmployeeId, r.LeadStatus),
                r.CreationSource,
                r.ExclusionConfirmedAt,
                r.CustomerCif,
                r.CustomerName,
                r.CustomerPhone,
                r.LeadStatus is { } leadStatus ? CustomerGroups.Of(leadStatus, r.LeadCallAnswered) : null,
                r.NextStepType,
                r.NextStepAt,
                r.CampaignCode,
                r.CampaignName,
                (r.CustomerCif ?? r.CustomerName ?? r.CustomerPhone) is not null
                    && (r.CustomerCif is null || (r.CifOpenedOn >= quarterStart && r.CifOpenedOn <= today)),
                WorkListView.GroupOf(r.Status, r.Outcome, r.NeedsFix, r.Deadline, today),
                WorkListView.ColumnOf(r.Status, r.NeedsFix),
                r.TransactionCode,
                WorkStatusGroups.Open.Contains(r.Status) ? r.WrongCode : null,
                r.LatestSubmission is { } sent
                    ? new WorkLatestSubmissionDto(
                        sent.Id,
                        sent.SubmissionNo,
                        sent.Status.ToEnumString(),
                        sent.SubmittedAt,
                        r.Return?.ResultSubmissionId == sent.Id ? r.Return.Comment : null,
                        r.Return?.ResultSubmissionId == sent.Id ? r.Return.By : null)
                    : null))
            .ToList();

        return new PagedResult<WorkListItemDto>(items, totalCount, page, pageSize);
    }

    /// <summary>The works the caller may see, narrowed by every filter except the statuses and the page.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1862:Use the 'StringComparison' method overloads to perform case-insensitive string comparisons",
        Justification = "EF Core must translate this predicate to SQL; Npgsql cannot translate StringComparison overloads.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL lower(), using database collation rather than CLR culture.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToLower() to SQL lower().")]
    private async Task<IQueryable<Work>> FilterAsync(Caller caller, WorkFilterDto filter, CancellationToken cancellationToken)
    {
        var customerGroup = CustomerGroups.Parse(filter.CustomerGroup);
        if (filter.CompletedFrom > filter.CompletedTo)
        {
            throw new ValidationException("completedFrom phải trước hoặc bằng completedTo.");
        }

        var priority = EnumApiFormat.ParseEnum<WorkPriority>(filter.Priority, "priority");

        var hierarchy = await DepartmentHierarchy.LoadAsync(unitOfWork.Departments.Query(), cancellationToken);

        // null = no restriction. Otherwise the set of departments whose employees' works the caller may see.
        var visibleDepartments = ResolveVisibleDepartments(caller, hierarchy);
        var ownOnly = visibleDepartments is null && caller.Level < AllScopeLevel;

        var query = unitOfWork.Works.Query();

        if (ownOnly)
        {
            query = query.Where(w => w.AssigneeEmployeeId == caller.EmployeeId);
        }
        else if (visibleDepartments is not null)
        {
            query = query.Where(w => visibleDepartments.Contains(w.AssigneeEmployee.DepartmentId));
        }

        if (filter.DepartmentId.HasValue)
        {
            var departmentId = filter.DepartmentId.Value;
            if (!hierarchy.Nodes.ContainsKey(departmentId))
            {
                throw new NotFoundException("Phòng ban", departmentId);
            }

            if (visibleDepartments is not null && !visibleDepartments.Contains(departmentId))
            {
                throw new ForbiddenException("Bạn không có quyền xem công việc của phòng ban này.");
            }

            var departments = filter.IncludeChildDepartments ? hierarchy.Subtree(departmentId) : [departmentId];
            query = query.Where(w => departments.Contains(w.AssigneeEmployee.DepartmentId));
        }

        if (filter.AssigneeEmployeeId.HasValue)
        {
            query = query.Where(w => w.AssigneeEmployeeId == filter.AssigneeEmployeeId.Value);
        }

        if (filter.WorkTypeId.HasValue)
        {
            query = query.Where(w => w.WorkTypeId == filter.WorkTypeId.Value);
        }

        if (filter.CampaignId.HasValue)
        {
            query = query.Where(w => w.BusinessCampaignId == filter.CampaignId.Value);
        }
        else if (!filter.IncludeCampaignCustomers && customerGroup is null)
        {
            var leadWorkIds = unitOfWork.Repository<CampaignCustomer>().Query().Select(c => c.WorkId);
            query = query.Where(w => !leadWorkIds.Contains(w.Id));
        }

        if (customerGroup is not null)
        {
            var inGroup = db.CampaignCustomers.Where(CustomerGroups.IsIn(customerGroup)).Select(c => c.WorkId);
            query = query.Where(w => inGroup.Contains(w.Id));
        }

        if (filter.CompletedFrom is { } from)
        {
            var start = StartOf(from);
            query = query.Where(w => WorkStatusGroups.Open.Contains(w.Status) || (w.CompletedAt ?? w.UpdatedAt) >= start);
        }

        if (filter.CompletedTo is { } to)
        {
            var end = StartOf(to.AddDays(1));
            query = query.Where(w => WorkStatusGroups.Open.Contains(w.Status) || (w.CompletedAt ?? w.UpdatedAt) < end);
        }

        if (priority.HasValue)
        {
            query = query.Where(w => w.Priority == priority.Value);
        }

        if (filter.HideLongOverdue)
        {
            var oldest = time.GetBusinessToday().AddDays(-parameters.Value.DashboardOverdueMaxDays);
            query = query.WithDeadline().Where(w => w.Deadline == null || w.Deadline >= oldest).Select(w => w.Work);
        }

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var keyword = filter.Keyword.Trim().ToLowerInvariant();
            query = query.Where(w => w.Code.ToLower().Contains(keyword)
                || w.Title.ToLower().Contains(keyword)
                || (w.CustomerName != null && w.CustomerName.ToLower().Contains(keyword))
                || (w.CustomerCif != null && w.CustomerCif.ToLower().Contains(keyword))
                || (w.CustomerPhone != null && w.CustomerPhone.Contains(keyword))
                || db.WorkTransactions.Any(t => t.WorkId == w.Id && t.TransactionCode.ToLower().Contains(keyword)));
        }

        if (filter.NewCustomers)
        {
            var today = time.GetBusinessToday();
            var quarterStart = QuarterStart(today);
            query = query.Where(w => w.CustomerCif == null
                ? w.CustomerName != null || w.CustomerPhone != null
                : db.Customers.Any(c => c.Id == w.CustomerId && c.CifOpenedOn >= quarterStart && c.CifOpenedOn <= today));
        }

        var stage = WorkListView.Parse(filter.CustomerStage, "customerStage", WorkListView.StageAgreed, WorkListView.StageSettled);
        if (stage is not null)
        {
            var keepEnded = stage == WorkListView.StageSettled;
            query = query.Where(w => (keepEnded && !WorkStatusGroups.Open.Contains(w.Status))
                || !db.CampaignCustomers.Any(c => c.WorkId == w.Id && c.ContactStatus != CampaignContactStatus.Closed)
                || db.WorkTransactions.Any(t => t.WorkId == w.Id && t.Reason != WorkTransactionReason.EnteredByMistake)
                || w.ResultSubmissions.Any(s => s.Status != SubmissionStatus.Withdrawn));
        }

        return query;
    }

    private static DateOnly QuarterStart(DateOnly day) => new(day.Year, (day.Month - 1) / 3 * 3 + 1, 1);

    private static string? ParseDue(WorkFilterDto filter) => WorkListView.Parse(
        filter.Due, "due", WorkListView.Late, WorkListView.Today, WorkListView.DueWeek, WorkListView.DueMonth);

    private static IQueryable<Work> InSource(IQueryable<Work> works, WorkFilterDto filter) =>
        WorkListView.Parse(filter.Source, "source", WorkListView.SourceCampaign, WorkListView.SourceOther) switch
        {
            WorkListView.SourceCampaign => works.Where(w => w.BusinessCampaignId != null),
            WorkListView.SourceOther => works.Where(w => w.BusinessCampaignId == null),
            _ => works,
        };

    private static DateTimeOffset StartOf(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeProviderExtensions.BusinessUtcOffset).ToUniversalTime();

    public async Task<WorkSummaryDto> GetSummaryAsync(Guid accountId, WorkFilterDto filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var caller = await ResolveCallerAsync(accountId, cancellationToken);
        var today = time.GetBusinessToday();
        var due = ParseDue(filter);
        var anySource = (await FilterAsync(caller, filter, cancellationToken)).Classify(db.WorkTransactions).DueIn(due, today).Select(r => r.Work);
        var query = InSource(anySource, filter);
        var inCampaign = await anySource.CountAsync(w => w.BusinessCampaignId != null, cancellationToken);
        var outside = await anySource.CountAsync(w => w.BusinessCampaignId == null, cancellationToken);
        var byStatus = await query
            .GroupBy(w => w.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var open = await query
            .Where(w => WorkStatusGroups.Open.Contains(w.Status))
            .WithDeadline()
            .Select(w => new { w.Work.AssigneeEmployeeId, w.Work.Status, IsLate = w.Work.Status == WorkStatus.Overdue || (w.Deadline != null && w.Deadline < today) })
            .GroupBy(w => w)
            .Select(g => new { g.Key.AssigneeEmployeeId, g.Key.Status, g.Key.IsLate, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var employeeIds = open.Select(w => w.AssigneeEmployeeId).Distinct().ToList();
        var employees = await unitOfWork.Employees.Query()
            .Where(e => employeeIds.Contains(e.Id))
            .Select(e => new { e.Id, e.EmployeeCode, e.FullName })
            .ToListAsync(cancellationToken);
        var view = await CountViewAsync(query, today, cancellationToken);
        return new WorkSummaryDto(
            Enum.GetValues<WorkStatus>()
                .Select(s => new CampaignCustomerStatusCountDto(s.ToEnumString(), byStatus.FirstOrDefault(x => x.Status == s)?.Count ?? 0))
                .ToList(),
            employees
                .OrderBy(e => e.EmployeeCode, StringComparer.Ordinal)
                .Select(e =>
                {
                    var mine = open.Where(w => w.AssigneeEmployeeId == e.Id).ToList();
                    var waiting = mine.Where(w => w.Status == WorkStatus.Submitted).Sum(w => w.Count);
                    var late = mine.Where(w => w.Status != WorkStatus.Submitted && w.IsLate).Sum(w => w.Count);
                    var notStarted = mine.Where(w => w.Status == WorkStatus.New && !w.IsLate).Sum(w => w.Count);
                    var total = mine.Sum(w => w.Count);
                    return new WorkLoadDto(e.Id, e.EmployeeCode, e.FullName, total, waiting, late, total - waiting - late - notStarted, notStarted);
                })
                .ToList(),
            new WorkTabCountsDto(
                view.Where(v => v.Column != WorkListView.Closed && v.Column != WorkListView.ColumnReview).Sum(v => v.Count),
                InColumn(WorkListView.ColumnReview).Sum(v => v.Count),
                InColumn(WorkListView.Closed).Sum(v => v.Count),
                view.Sum(v => v.Count)),
            view.Where(v => v.Column != WorkListView.ColumnReview).GroupBy(v => v.Group).ToDictionary(g => g.Key, g => g.Sum(v => v.Count)),
            new[] { WorkListView.ColumnNew, WorkListView.ColumnDoing, WorkListView.ColumnReview, WorkListView.Closed }
                .Select(c => new WorkColumnCountDto(
                    c,
                    InColumn(c).Sum(v => v.Count),
                    InColumn(c).Where(v => v.Timing == -1).Sum(v => v.Count),
                    InColumn(c).Where(v => v.Timing == 0).Sum(v => v.Count),
                    InColumn(c).Where(v => v.Timing == 1).Sum(v => v.Count),
                    InColumn(c).Where(v => v.Timing == null).Sum(v => v.Count)))
                .ToList(),
            new WorkSourceCountsDto(inCampaign, outside),
            await CountOutputAsync(query, filter, InColumn(WorkListView.ColumnReview).Sum(v => v.Count), cancellationToken));

        IEnumerable<WorkViewCount> InColumn(string column) => view.Where(v => v.Column == column);
    }

    private sealed record WorkViewCount(string Column, string Group, int? Timing, int Count);

    private async Task<List<WorkViewCount>> CountViewAsync(IQueryable<Work> query, DateOnly today, CancellationToken cancellationToken)
    {
        var counts = await query
            .Classify(db.WorkTransactions)
            .Select(r => new
            {
                r.Work.Status,
                r.Work.Outcome,
                r.NeedsFix,
                Timing = r.Deadline == null ? (int?)null : r.Deadline < today ? -1 : r.Deadline == today ? 0 : 1,
            })
            .GroupBy(r => r)
            .Select(g => new { g.Key.Status, g.Key.Outcome, g.Key.NeedsFix, g.Key.Timing, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return counts
            .Select(c => new WorkViewCount(
                WorkListView.ColumnOf(c.Status, c.NeedsFix),
                WorkListView.GroupOf(c.Status, c.Outcome, c.NeedsFix, c.Timing is { } days ? today.AddDays(days) : null, today),
                c.Timing,
                c.Count))
            .ToList();
    }

    private async Task<WorkOutputDto> CountOutputAsync(
        IQueryable<Work> query, WorkFilterDto filter, int waitingReview, CancellationToken cancellationToken)
    {
        var from = filter.CompletedFrom is { } first ? StartOf(first) : DateTimeOffset.MinValue;
        var until = filter.CompletedTo is { } last ? StartOf(last.AddDays(1)) : DateTimeOffset.MaxValue;
        var submitted = await query.CountAsync(w => w.ResultSubmissions.Any(s => s.SubmittedAt >= from && s.SubmittedAt < until), cancellationToken);
        var codes = db.WorkTransactions.Where(t => t.Reason != WorkTransactionReason.EnteredByMistake);
        var confirmed = await query.CountAsync(
            w => w.WorkType!.WorkTypeKpis.Any(k => k.KpiDefinition.DataSource == KpiDataSource.Transaction)
                && codes.Any(t => t.WorkId == w.Id)
                && !codes.Any(t => t.WorkId == w.Id && t.Status != WorkTransactionStatus.Matched),
            cancellationToken);
        return new WorkOutputDto(submitted, waitingReview, confirmed);
    }

    private static List<WorkStatus> ParseStatuses(List<string>? raw)
    {
        var result = new List<WorkStatus>();
        foreach (var value in raw ?? [])
        {
            foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var status = EnumApiFormat.ParseEnum<WorkStatus>(NormalizeStatusInput(part), "status");
                if (status.HasValue && !result.Contains(status.Value))
                {
                    result.Add(status.Value);
                }
            }
        }

        return result;
    }

    private async Task<Caller> ResolveCallerAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var account = await unitOfWork.Repository<Account>().Query()
            .Where(a => a.Id == accountId && !a.IsLocked && a.Employee.Status == EmployeeStatus.Active)
            .Select(a => new { a.EmployeeId, a.Employee.DepartmentId })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new ForbiddenException();

        var granted = await permissions.GetEffectivePermissionsAsync(accountId, cancellationToken);
        var level = granted
            .Where(p => (p.Resource == "*" && p.Action == "*")
                || (string.Equals(p.Resource, "work", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.Action, "read", StringComparison.OrdinalIgnoreCase)))
            .Select(p => PermissionScopes.GetScopeLevel(p.Scope))
            .DefaultIfEmpty(0)
            .Max();

        if (level < OwnScopeLevel)
        {
            throw new ForbiddenException();
        }

        return new Caller(account.EmployeeId, account.DepartmentId, level);
    }

    /// <summary>Null when the caller is unrestricted (All) or limited to their own works (Own).</summary>
    private static HashSet<Guid>? ResolveVisibleDepartments(Caller caller, DepartmentHierarchy hierarchy)
    {
        if (caller.Level >= AllScopeLevel || caller.Level < DepartmentScopeLevel)
        {
            return null;
        }

        if (!hierarchy.Nodes.ContainsKey(caller.DepartmentId))
        {
            throw new ForbiddenException();
        }

        var root = caller.Level >= BranchScopeLevel ? hierarchy.BranchRoot(caller.DepartmentId) : caller.DepartmentId;
        return hierarchy.Subtree(root).ToHashSet();
    }

    private sealed record Caller(Guid EmployeeId, Guid DepartmentId, int Level);
}
