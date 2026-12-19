using System.Text.Json;
using G54.BLL.Dtos.Admin;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class AdminDashboardService(
    AppDbContext dbContext,
    TimeProvider timeProvider) : IAdminDashboardService
{
    private const int RecentAuditLimit = 8;

    public async Task<AdminDashboardDto> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await LoadAccountOverviewAsync(cancellationToken);
        var catalog = await LoadCatalogOverviewAsync(cancellationToken);
        var imports = await LoadImportOverviewAsync(cancellationToken);
        var recentAuditLogs = await LoadRecentAuditLogsAsync(cancellationToken);

        return new AdminDashboardDto(
            timeProvider.GetUtcNow(),
            accounts,
            catalog,
            imports,
            recentAuditLogs);
    }

    private async Task<AdminAccountOverviewDto> LoadAccountOverviewAsync(CancellationToken cancellationToken)
    {
        var accountRows = await dbContext.Accounts
            .AsNoTracking()
            .Select(account => new
            {
                account.IsLocked,
                EmployeeStatus = account.Employee.Status,
                account.Employee.DepartmentId,
            })
            .ToListAsync(cancellationToken);

        var totalCount = accountRows.Count;
        var activeCount = accountRows.Count(row => !row.IsLocked && row.EmployeeStatus == EmployeeStatus.Active);
        var lockedCount = accountRows.Count(row => row.IsLocked && row.EmployeeStatus != EmployeeStatus.Terminated);
        var terminatedCount = accountRows.Count(row => row.EmployeeStatus == EmployeeStatus.Terminated);

        var employeesWithoutAccountCount = await dbContext.Employees
            .AsNoTracking()
            .CountAsync(
                employee => employee.Status != EmployeeStatus.Terminated && employee.Account == null,
                cancellationToken);

        var hierarchy = await DepartmentHierarchy.LoadAsync(dbContext.Departments, cancellationToken);
        var branchDepartments = await dbContext.Departments
            .AsNoTracking()
            .Where(department => department.LevelType == DepartmentLevelType.Branch && department.Status == RecordStatus.Active)
            .OrderBy(department => department.Name)
            .Select(department => new { department.Id, department.Code, department.Name })
            .ToListAsync(cancellationToken);

        var branchCounts = branchDepartments.ToDictionary(
            branch => branch.Id,
            branch => new BranchAccumulator(branch.Id, branch.Code, branch.Name));
        var headOfficeActive = 0;
        var headOfficeLocked = 0;

        foreach (var row in accountRows)
        {
            if (row.EmployeeStatus == EmployeeStatus.Terminated)
            {
                continue;
            }

            var branchId = ResolveBranchId(row.DepartmentId, hierarchy);
            if (branchId.HasValue && branchCounts.TryGetValue(branchId.Value, out var bucket))
            {
                if (row.IsLocked)
                {
                    bucket.LockedCount++;
                }
                else if (row.EmployeeStatus == EmployeeStatus.Active)
                {
                    bucket.ActiveCount++;
                }
            }
            else if (row.IsLocked)
            {
                headOfficeLocked++;
            }
            else if (row.EmployeeStatus == EmployeeStatus.Active)
            {
                headOfficeActive++;
            }
        }

        var byBranch = branchDepartments
            .Select(branch =>
            {
                var bucket = branchCounts[branch.Id];
                return new AdminBranchAccountCountDto(
                    bucket.BranchId,
                    bucket.BranchCode,
                    bucket.BranchName,
                    bucket.ActiveCount,
                    bucket.LockedCount);
            })
            .ToList();

        if (headOfficeActive > 0 || headOfficeLocked > 0)
        {
            byBranch.Add(new AdminBranchAccountCountDto(null, null, null, headOfficeActive, headOfficeLocked));
        }

        var activeRoles = await dbContext.Roles
            .AsNoTracking()
            .Where(role => role.Status == RecordStatus.Active)
            .Select(role => new { role.Id, role.Code, role.Name })
            .ToListAsync(cancellationToken);

        var roleAssignments = await dbContext.UserRoles
            .AsNoTracking()
            .Select(userRole => new
            {
                userRole.RoleId,
                userRole.Account.Employee.DepartmentId,
            })
            .ToListAsync(cancellationToken);

        var totalByRole = new Dictionary<Guid, int>();
        var roleBranchCounts = new Dictionary<(Guid RoleId, Guid BranchId), int>();
        foreach (var assignment in roleAssignments)
        {
            totalByRole[assignment.RoleId] = totalByRole.GetValueOrDefault(assignment.RoleId) + 1;
            var resolvedBranchId = ResolveBranchId(assignment.DepartmentId, hierarchy);
            if (resolvedBranchId.HasValue && branchCounts.ContainsKey(resolvedBranchId.Value))
            {
                var key = (assignment.RoleId, resolvedBranchId.Value);
                roleBranchCounts[key] = roleBranchCounts.GetValueOrDefault(key) + 1;
            }
        }

        var orderedRoles = activeRoles
            .Select(role => new AdminRoleAccountCountDto(
                role.Id,
                role.Code,
                role.Name,
                totalByRole.GetValueOrDefault(role.Id),
                branchDepartments
                    .Select(branch => new AdminRoleBranchCountDto(
                        branch.Id,
                        roleBranchCounts.GetValueOrDefault((role.Id, branch.Id))))
                    .ToList()))
            .OrderByDescending(role => role.AccountCount)
            .ThenBy(role => role.RoleName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AdminAccountOverviewDto(
            totalCount,
            activeCount,
            lockedCount,
            terminatedCount,
            employeesWithoutAccountCount,
            byBranch,
            orderedRoles);
    }

    private async Task<AdminCatalogOverviewDto> LoadCatalogOverviewAsync(CancellationToken cancellationToken)
    {
        var kpiStatuses = await dbContext.KpiDefinitions
            .AsNoTracking()
            .GroupBy(kpi => kpi.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var kpis = new AdminApprovalStatusCountsDto(
            kpiStatuses.Sum(item => item.Count),
            kpiStatuses.FirstOrDefault(item => item.Status == KpiStatus.Active)?.Count ?? 0,
            kpiStatuses.FirstOrDefault(item => item.Status == KpiStatus.Draft)?.Count ?? 0,
            kpiStatuses.FirstOrDefault(item => item.Status == KpiStatus.PendingApproval)?.Count ?? 0,
            kpiStatuses.FirstOrDefault(item => item.Status == KpiStatus.Rejected)?.Count ?? 0);

        var profileStatuses = await dbContext.EvaluationProfiles
            .AsNoTracking()
            .GroupBy(profile => profile.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var evaluationProfiles = new AdminApprovalStatusCountsDto(
            profileStatuses.Sum(item => item.Count),
            profileStatuses.FirstOrDefault(item => item.Status == EvaluationProfileStatus.Active)?.Count ?? 0,
            profileStatuses.FirstOrDefault(item => item.Status == EvaluationProfileStatus.Draft)?.Count ?? 0,
            profileStatuses.FirstOrDefault(item => item.Status == EvaluationProfileStatus.PendingApproval)?.Count ?? 0,
            profileStatuses.FirstOrDefault(item => item.Status == EvaluationProfileStatus.Rejected)?.Count ?? 0);

        var workTypeRows = await dbContext.WorkTypes
            .AsNoTracking()
            .Select(workType => new
            {
                workType.Status,
                HasPosition = workType.JobPositionWorkTypes.Any(),
            })
            .ToListAsync(cancellationToken);

        var workTypes = new AdminWorkTypeOverviewDto(
            workTypeRows.Count,
            workTypeRows.Count(row => row.Status == RecordStatus.Active),
            workTypeRows.Count(row => row.Status == RecordStatus.Active && !row.HasPosition));

        return new AdminCatalogOverviewDto(kpis, evaluationProfiles, workTypes);
    }

    private async Task<AdminImportOverviewDto> LoadImportOverviewAsync(CancellationToken cancellationToken)
    {
        var batches = await dbContext.ImportBatches
            .AsNoTracking()
            .OrderByDescending(batch => batch.ImportedAt)
            .ThenByDescending(batch => batch.Id)
            .Select(batch => new
            {
                batch.Id,
                batch.FileType,
                batch.FileName,
                batch.TotalRows,
                batch.ImportedRows,
                batch.ErrorRows,
                batch.ImportedAt,
            })
            .ToListAsync(cancellationToken);

        var latest = batches.FirstOrDefault();
        var latestDto = latest is null
            ? null
            : new AdminLatestImportBatchDto(
                latest.Id,
                latest.FileType == ImportFileType.ServiceRating ? "SERVICE_RATING" : "TRANSACTION",
                latest.FileName,
                latest.TotalRows,
                latest.ImportedRows,
                latest.ErrorRows,
                latest.ImportedAt);

        return new AdminImportOverviewDto(
            batches.Count,
            batches.Count(batch => batch.ErrorRows > 0),
            batches.Sum(batch => batch.ErrorRows),
            latestDto);
    }

    private async Task<IReadOnlyList<AdminAuditLogItemDto>> LoadRecentAuditLogsAsync(CancellationToken cancellationToken)
    {
        var logs = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderByDescending(log => log.OccurredAt)
            .ThenByDescending(log => log.Id)
            .Take(RecentAuditLimit)
            .Select(log => new
            {
                log.Id,
                log.EntityName,
                log.EntityId,
                log.Action,
                log.ActorName,
                log.OccurredAt,
                log.ChangedColumns,
            })
            .ToListAsync(cancellationToken);

        return logs
            .Select(log => new AdminAuditLogItemDto(
                log.Id,
                log.EntityName,
                log.EntityId,
                log.Action,
                log.ActorName,
                log.OccurredAt,
                ParseChangedColumns(log.ChangedColumns)))
            .ToList();
    }

    private static Guid? ResolveBranchId(Guid departmentId, DepartmentHierarchy hierarchy)
    {
        if (!hierarchy.Nodes.ContainsKey(departmentId))
        {
            return null;
        }

        var rootId = hierarchy.BranchRoot(departmentId);
        return hierarchy.Nodes.TryGetValue(rootId, out var root) && root.Level == DepartmentLevelType.Branch
            ? root.Id
            : null;
    }

    private static string[]? ParseChangedColumns(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<string[]>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class BranchAccumulator(Guid branchId, string branchCode, string branchName)
    {
        public Guid BranchId { get; } = branchId;
        public string BranchCode { get; } = branchCode;
        public string BranchName { get; } = branchName;
        public int ActiveCount { get; set; }
        public int LockedCount { get; set; }
    }
}
