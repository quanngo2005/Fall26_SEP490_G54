using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Admin;
using G54.DAL;
using G54.DAL.Auditing;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed class RolePermissionService(
    AppDbContext dbContext,
    IPermissionService permissionService,
    IAuditContextProvider auditContextProvider,
    TimeProvider timeProvider) : IRolePermissionService
{
    public const string RolePermissionsAuditEntity = "RolePermissions";

    private const int HistoryLimit = 50;

    private static readonly string[] AllOnlyScopes = [PermissionScopes.All];
    private static readonly string[] BranchUpScopes = [PermissionScopes.Branch, PermissionScopes.All];
    private static readonly string[] DeptUpScopes = [PermissionScopes.Dept, PermissionScopes.Branch, PermissionScopes.All];

    private static readonly HashSet<string> AllOnlyPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "WORK_TYPE_MANAGE",
        "WORK_TYPE_APPROVE",
        "KPI_READ",
        "KPI_MANAGE",
        "KPI_REQUEST",
        "KPI_APPROVE",
        "OBJECTIVE_MANAGE",
        "EVALUATION_PROFILE_APPROVE",
        "QA_SAMPLE_READ",
        "QA_SAMPLE_DECIDE",
        "QUALITY_FLAG_READ",
        "QUALITY_FLAG_DISMISS",
        "RISK_EVENT_CREATE",
        "RISK_EVENT_CONFIRM",
        "RISK_EVENT_DISMISS",
        "RISK_EVENT_RESOLVE",
        "RISK_EVENT_REVERSE",
        "AUDIT_LOG_VIEW",
        "DATA_IMPORT",
        "ROLE_UPDATE",
        "SERVICE_RATING_IMPORT_MANAGE",
        "SYSTEM_PARAMETER_VIEW",
        "SYSTEM_PARAMETER_UPDATE",
        "TRANSACTION_IMPORT_MANAGE",
    };

    private static readonly HashSet<string> BranchUpPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "EVALUATION_FINALIZE",
    };

    private static readonly HashSet<string> DeptUpPermissions = new(StringComparer.OrdinalIgnoreCase)
    {
        "WORK_CREATE",
        "VERIFICATION_DECIDE",
        "TARGET_MANAGE",
        "OBJECTIVE_READ",
        "EVALUATION_CALCULATE",
        "EVALUATION_CALIBRATE",
        "EVALUATION_SUBMIT",
        "QUALITY_FLAG_CREATE",
        "QUALITY_FLAG_REWORK",
        "RECONCILIATION_READ",
        "RISK_EVENT_READ",
        "CAMPAIGN_READ",
        "CAMPAIGN_MANAGE",
        "JOB_POSITION_MANAGE",
        "NOTIFICATION_SEND",
        "ORGANIZATION_READ",
    };

    private static readonly string[] ValidScopes =
    [
        PermissionScopes.Own,
        PermissionScopes.Dept,
        PermissionScopes.Branch,
        PermissionScopes.All,
    ];

    private static readonly string[] ModuleOrder =
    [
        "work",
        "kpi",
        "evaluation",
        "qaRisk",
        "campaignOrg",
        "system",
        "other",
    ];

    public async Task<IReadOnlyList<RoleAccountDto>> GetRoleAccountsAsync(
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        var roleExists = await dbContext.Roles
            .AsNoTracking()
            .AnyAsync(role => role.Id == roleId, cancellationToken);
        if (!roleExists)
        {
            throw new NotFoundException(ErrorCodes.GetDefaultMessage(ErrorCodes.RoleNotFound), ErrorCodes.RoleNotFound);
        }

        var accounts = await dbContext.UserRoles
            .AsNoTracking()
            .Where(ur => ur.RoleId == roleId)
            .Include(ur => ur.Account)
                .ThenInclude(account => account.Employee)
                    .ThenInclude(employee => employee.Department)
            .Select(ur => ur.Account)
            .OrderBy(account => account.Employee.EmployeeCode)
            .ToListAsync(cancellationToken);

        return accounts
            .Select(account => new RoleAccountDto(
                account.Id,
                account.Username,
                account.Employee.EmployeeCode,
                account.Employee.FullName,
                account.Employee.Department?.Name,
                ResolveAccountStatus(account)))
            .ToList();
    }

    public async Task<RolePermissionMatrixDto> GetPermissionMatrixAsync(
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        var role = await dbContext.Roles
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == roleId, cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.GetDefaultMessage(ErrorCodes.RoleNotFound), ErrorCodes.RoleNotFound);

        var permissions = await dbContext.Permissions
            .AsNoTracking()
            .Where(permission => permission.Resource != "*" && permission.Code != "FULL_ACCESS")
            .OrderBy(permission => permission.Resource)
            .ThenBy(permission => permission.Code)
            .ToListAsync(cancellationToken);

        var grantedByPermissionId = await dbContext.RolePermissions
            .AsNoTracking()
            .Where(rp => rp.RoleId == roleId)
            .ToDictionaryAsync(rp => rp.PermissionId, rp => rp.Scope, cancellationToken);

        var grouped = permissions
            .Select(permission =>
            {
                var (locked, lockReasonCode) = ResolveLock(role.Code, permission.Code);
                grantedByPermissionId.TryGetValue(permission.Id, out var rawScope);
                var normalizedScope = NormalizeScopeOrNull(rawScope);
                return (
                    Module: ResolveModule(permission.Resource),
                    Item: new RolePermissionItemDto(
                        permission.Id,
                        permission.Code,
                        permission.Name,
                        permission.Resource,
                        permission.Action,
                        normalizedScope,
                        locked,
                        lockReasonCode,
                        ResolveAllowedScopes(permission.Code)));
            })
            .GroupBy(entry => entry.Module)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<RolePermissionItemDto>)group.Select(x => x.Item).ToList());

        var modules = ModuleOrder
            .Where(grouped.ContainsKey)
            .Select(module => new RolePermissionModuleDto(module, grouped[module]))
            .ToList();

        return new RolePermissionMatrixDto(
            role.Id,
            role.Code,
            role.Name,
            role.UpdatedAt.ToUnixTimeMilliseconds(),
            modules);
    }

    public async Task<RolePermissionMatrixDto> UpdatePermissionMatrixAsync(
        Guid roleId,
        UpdateRolePermissionMatrixRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var role = await dbContext.Roles
            .Include(candidate => candidate.RolePermissions)
            .SingleOrDefaultAsync(candidate => candidate.Id == roleId, cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.GetDefaultMessage(ErrorCodes.RoleNotFound), ErrorCodes.RoleNotFound);

        var currentVersion = role.UpdatedAt.ToUnixTimeMilliseconds();
        if (request.Version != currentVersion)
        {
            throw new ConflictException(
                ErrorCodes.GetDefaultMessage(ErrorCodes.VersionConflict),
                ErrorCodes.VersionConflict);
        }

        if (request.Changes is null || request.Changes.Count == 0)
        {
            throw new ValidationException(["Danh sách thay đổi phân quyền không được để trống."]);
        }

        var duplicateIds = request.Changes
            .GroupBy(change => change.PermissionId)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();
        if (duplicateIds.Count > 0)
        {
            throw new ValidationException(["Danh sách thay đổi có quyền bị trùng lặp."]);
        }

        var requestedIds = request.Changes.Select(change => change.PermissionId).ToList();
        var permissionsById = await dbContext.Permissions
            .AsNoTracking()
            .Where(permission => requestedIds.Contains(permission.Id)
                && permission.Resource != "*"
                && permission.Code != "FULL_ACCESS")
            .ToDictionaryAsync(permission => permission.Id, cancellationToken);

        var validationErrors = new List<string>();
        var normalizedChanges = new List<(PermissionRecord Permission, string? Scope)>();

        foreach (var change in request.Changes)
        {
            if (!permissionsById.TryGetValue(change.PermissionId, out var permission))
            {
                validationErrors.Add($"Quyền '{change.PermissionId}' không tồn tại hoặc không thể chỉnh sửa.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(change.Scope))
            {
                normalizedChanges.Add((permission, null));
                continue;
            }

            var canonicalScope = NormalizeScopeOrNull(change.Scope);
            if (canonicalScope is null)
            {
                validationErrors.Add($"Phạm vi '{change.Scope}' không hợp lệ cho quyền '{permission.Code}'.");
                continue;
            }

            var allowedScopes = ResolveAllowedScopes(permission.Code);
            if (!allowedScopes.Contains(canonicalScope, StringComparer.Ordinal))
            {
                validationErrors.Add(
                    $"Quyền '{permission.Code}' chỉ hỗ trợ phạm vi: {string.Join(", ", allowedScopes)}.");
                continue;
            }

            normalizedChanges.Add((permission, canonicalScope));
        }

        if (validationErrors.Count > 0)
        {
            throw new ValidationException(validationErrors);
        }

        foreach (var (permission, _) in normalizedChanges)
        {
            var (locked, _) = ResolveLock(role.Code, permission.Code);
            if (locked)
            {
                throw new ForbiddenException($"Quyền '{permission.Code}' là quyền cố định và không thể chỉnh sửa.");
            }
        }

        var existingByPermissionId = role.RolePermissions.ToDictionary(rp => rp.PermissionId);
        var now = timeProvider.GetUtcNow();
        var auditChanges = new List<RoleAuditHistoryChangeDto>();

        foreach (var (permission, newScope) in normalizedChanges)
        {
            existingByPermissionId.TryGetValue(permission.Id, out var existing);
            var oldScope = NormalizeScopeOrNull(existing?.Scope);

            if (string.Equals(oldScope, newScope, StringComparison.Ordinal))
            {
                continue;
            }

            auditChanges.Add(new RoleAuditHistoryChangeDto(permission.Code, permission.Name, oldScope, newScope));

            if (newScope is null)
            {
                if (existing is not null)
                {
                    dbContext.RolePermissions.Remove(existing);
                }
            }
            else if (existing is not null)
            {
                existing.Scope = newScope;
                existing.UpdatedAt = now;
            }
            else
            {
                dbContext.RolePermissions.Add(new RolePermissionAssignment
                {
                    Id = Guid.NewGuid(),
                    RoleId = role.Id,
                    PermissionId = permission.Id,
                    Scope = newScope,
                    UpdatedAt = now,
                });
            }
        }

        var nextUpdatedAt = now.ToUnixTimeMilliseconds() <= currentVersion
            ? role.UpdatedAt.AddMilliseconds(1)
            : now;
        role.UpdatedAt = nextUpdatedAt;

        if (auditChanges.Count > 0)
        {
            var auditContext = auditContextProvider.GetContext();
            var oldValues = auditChanges.ToDictionary(
                change => change.PermissionCode,
                change => new AuditScopeSnapshot(change.PermissionName, change.OldScope));
            var newValues = auditChanges.ToDictionary(
                change => change.PermissionCode,
                change => new AuditScopeSnapshot(change.PermissionName, change.NewScope));

            dbContext.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                EntityName = RolePermissionsAuditEntity,
                EntityId = role.Id.ToString(),
                Action = "Update",
                OldValues = JsonSerializer.Serialize(oldValues),
                NewValues = JsonSerializer.Serialize(newValues),
                ChangedColumns = JsonSerializer.Serialize(auditChanges.Select(c => c.PermissionCode).ToArray()),
                ActorId = auditContext.ActorId,
                ActorName = auditContext.ActorName,
                IpAddress = auditContext.IpAddress,
                UserAgent = auditContext.UserAgent,
                HttpMethod = auditContext.HttpMethod,
                RequestPath = auditContext.RequestPath,
                TraceId = auditContext.TraceId,
                OccurredAt = now,
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await dbContext.Entry(role).ReloadAsync(cancellationToken);
        await permissionService.InvalidateRolePermissionsAsync(roleId, cancellationToken);

        return await GetPermissionMatrixAsync(roleId, cancellationToken);
    }

    public async Task<IReadOnlyList<RoleAuditHistoryItemDto>> GetRoleHistoryAsync(
        Guid roleId,
        CancellationToken cancellationToken = default)
    {
        var roleExists = await dbContext.Roles
            .AsNoTracking()
            .AnyAsync(role => role.Id == roleId, cancellationToken);
        if (!roleExists)
        {
            throw new NotFoundException(ErrorCodes.GetDefaultMessage(ErrorCodes.RoleNotFound), ErrorCodes.RoleNotFound);
        }

        var entityId = roleId.ToString();
        var logs = await dbContext.AuditLogs
            .AsNoTracking()
            .Where(log => log.EntityName == RolePermissionsAuditEntity && log.EntityId == entityId)
            .OrderByDescending(log => log.OccurredAt)
            .Take(HistoryLimit)
            .ToListAsync(cancellationToken);

        return logs
            .Select(log => new RoleAuditHistoryItemDto(
                log.Id,
                log.Action,
                string.IsNullOrWhiteSpace(log.ActorName) ? "System" : log.ActorName,
                log.OccurredAt,
                ParseAuditChanges(log.OldValues, log.NewValues)))
            .ToList();
    }

    private static string ResolveAccountStatus(Account account)
    {
        if (account.Employee.Status == EmployeeStatus.Terminated)
        {
            return "EMPLOYEE_TERMINATED";
        }

        return account.IsLocked ? "LOCKED" : "ACTIVE";
    }

    private static string? NormalizeScopeOrNull(string? rawScope)
    {
        if (string.IsNullOrWhiteSpace(rawScope))
        {
            return null;
        }

        return ValidScopes.FirstOrDefault(
            scope => scope.Equals(rawScope.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static string[] ResolveAllowedScopes(string permissionCode)
    {
        if (AllOnlyPermissions.Contains(permissionCode))
        {
            return AllOnlyScopes;
        }

        if (BranchUpPermissions.Contains(permissionCode))
        {
            return BranchUpScopes;
        }

        if (DeptUpPermissions.Contains(permissionCode))
        {
            return DeptUpScopes;
        }

        return ValidScopes;
    }

    private static string ResolveModule(string resource) => resource.Trim().ToLowerInvariant() switch
    {
        "work" or "submission" or "verification" or "handover" or "work-type" => "work",
        "kpi" or "target" or "objective" => "kpi",
        "evaluation" or "evaluation-profile" => "evaluation",
        "quality_flag" or "qa_sample" or "risk_event" or "reconciliation" => "qaRisk",
        "campaign" or "campaign_customer" or "employee" or "organization" or "job-position" or "notification" => "campaignOrg",
        "role" or "system_parameter" or "audit_log" or "data_import" or "transaction-import" or "service_rating_import" => "system",
        _ => "other",
    };

    private static (bool Locked, string? ReasonCode) ResolveLock(string roleCode, string permissionCode)
    {
        if (!roleCode.Equals(RoleCodes.SystemAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return (false, null);
        }

        if (permissionCode.Equals("ROLE_UPDATE", StringComparison.OrdinalIgnoreCase))
        {
            return (true, "ROLE_UPDATE_ADMIN_LOCKED");
        }

        if (DatabaseSeeder.SystemAdminExcludedPermissions.Contains(permissionCode, StringComparer.OrdinalIgnoreCase))
        {
            return (true, "SYSTEM_ADMIN_EXCLUDED");
        }

        return (false, null);
    }

    private static List<RoleAuditHistoryChangeDto> ParseAuditChanges(string? oldValuesJson, string? newValuesJson)
    {
        var oldMap = TryParseSnapshotMap(oldValuesJson);
        var newMap = TryParseSnapshotMap(newValuesJson);
        var codes = oldMap.Keys.Union(newMap.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(code => code, StringComparer.OrdinalIgnoreCase);

        var changes = new List<RoleAuditHistoryChangeDto>();
        foreach (var code in codes)
        {
            oldMap.TryGetValue(code, out var oldSnapshot);
            newMap.TryGetValue(code, out var newSnapshot);
            var name = newSnapshot?.Name ?? oldSnapshot?.Name ?? code;
            changes.Add(new RoleAuditHistoryChangeDto(code, name, oldSnapshot?.Scope, newSnapshot?.Scope));
        }

        return changes;
    }

    private static Dictionary<string, AuditScopeSnapshot> TryParseSnapshotMap(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, AuditScopeSnapshot>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, AuditScopeSnapshot>>(json);
            return parsed is null
                ? new Dictionary<string, AuditScopeSnapshot>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, AuditScopeSnapshot>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, AuditScopeSnapshot>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private sealed record AuditScopeSnapshot(string Name, string? Scope);
}
