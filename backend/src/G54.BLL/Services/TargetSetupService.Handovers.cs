using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

public sealed partial class TargetSetupService
{
    public async Task<DepartmentTargetHandoversDto> GetDepartmentHandoversAsync(
        Guid departmentId, int year, Guid userId, CancellationToken cancellationToken)
    {
        ValidateHandoverYear(year);
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, cancellationToken);
        await FindHandoverDepartmentAsync(departmentId, cancellationToken);
        var versions = await HandoverVersions(departmentId, year)
            .AsNoTracking().Include(row => row.DecidedBy).ToListAsync(cancellationToken);
        return new DepartmentTargetHandoversDto(
            versions.Count == 0 ? null : ToHandoverDto(versions[0]), versions.Skip(1).Select(ToHandoverDto).ToList());
    }

    public async Task<DepartmentTargetHandoverDto> DecideDepartmentHandoverAsync(
        Guid departmentId, DepartmentTargetDecisionRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ValidateHandoverYear(request.Year);
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (request.HandoverId == Guid.Empty
            || request.Decision is not (DepartmentTargetHandover.Confirmed or DepartmentTargetHandover.Returned)
            || (request.Decision == DepartmentTargetHandover.Returned && (reason is null || reason.Length > 1000))
            || (request.Decision == DepartmentTargetHandover.Confirmed && reason is not null))
        {
            throw new ValidationException("Invalid department handover decision or reason.");
        }

        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, cancellationToken);
        var department = await FindHandoverDepartmentAsync(departmentId, cancellationToken);
        var (result, changed) = await uow.ExecuteInTransactionAsync(async ct =>
        {
            await uow.TargetAssignments.LockAllocationAsync(departmentId, request.Year, ct);
            var manager = await ActiveTargetManagerAccounts(uow, departmentId).Include(account => account.Employee)
                .SingleOrDefaultAsync(account => account.Id == userId, ct);
            if (manager is null || !await permissions.HasPermissionAsync(userId, "target", "manage", PermissionScopes.Dept, ct))
            {
                throw new ForbiddenException(DepartmentAccessGuard.AccessDenied);
            }

            var current = await HandoverVersions(departmentId, request.Year)
                .Include(row => row.DecidedBy).FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Department target handover not found.");
            if (current.Id != request.HandoverId)
            {
                throw new ConflictException("Bộ chỉ tiêu phòng đã có phiên bản mới. Tải lại trước khi xác nhận.", ErrorCodes.TargetInvalidState);
            }
            if (current.Status == request.Decision && current.Reason == reason)
            {
                return (ToHandoverDto(current), false);
            }
            if (current.Status != DepartmentTargetHandover.Pending)
            {
                throw new ConflictException("Phiên bản này đã có quyết định.", ErrorCodes.TargetInvalidState);
            }

            current.Status = request.Decision;
            current.Reason = reason;
            current.DecidedById = manager.EmployeeId;
            current.DecidedBy = manager.Employee;
            current.DecidedAt = DateTimeOffset.UtcNow;
            return (ToHandoverDto(current), true);
        }, cancellationToken);

        if (changed && request.Decision == DepartmentTargetHandover.Returned && department.ParentDepartmentId is Guid branchId)
        {
            var recipients = await ResolveTargetManagersAsync(branchId, cancellationToken);
            await notifier.TryPublishAsync(recipients.Select(id => new NotificationDraft(
                id, NotificationType.TargetRevised, "Phòng ban đã phản hồi bộ chỉ tiêu",
                $"{department.Name} · {request.Year}: {reason}", NotificationSeverity.Important,
                NotificationRelatedType.Target, result.Id, TargetYear: request.Year, TargetDepartmentId: departmentId))
                .ToList(), cancellationToken);
        }

        return result;
    }

    private async Task EnsureDepartmentHandoverConfirmedAsync(Guid departmentId, int year, CancellationToken cancellationToken)
    {
        var status = await HandoverVersions(departmentId, year).AsNoTracking()
            .Select(row => row.Status).FirstOrDefaultAsync(cancellationToken);
        if (status is not (null or DepartmentTargetHandover.Confirmed))
        {
            throw new ConflictException("Trưởng phòng cần xác nhận bộ chỉ tiêu của phòng trước khi phân bổ cho nhân viên.",
                ErrorCodes.TargetAckInvalidState);
        }
    }

    private async Task<(List<NotificationDraft> Notifications, List<string> WithoutManagers)> ReleaseDepartmentHandoversAsync(
        IEnumerable<Guid> departmentIds, int year, Guid userId, DateTimeOffset releasedAt, CancellationToken cancellationToken)
    {
        var notifications = new List<NotificationDraft>();
        var withoutManagers = new List<string>();
        foreach (var departmentId in departmentIds.Distinct().Order())
        {
            var department = await uow.Departments.Query(false).AsNoTracking()
                .SingleOrDefaultAsync(d => d.Id == departmentId && d.LevelType == DepartmentLevelType.Department, cancellationToken);
            if (department is null)
            {
                continue;
            }

            await uow.TargetAssignments.LockAllocationAsync(departmentId, year, cancellationToken);
            var latestVersion = await HandoverVersions(departmentId, year).AsNoTracking()
                .Select(row => row.Version).FirstOrDefaultAsync(cancellationToken);
            var handover = new DepartmentTargetHandover
            {
                DepartmentId = departmentId,
                Year = year,
                Version = latestVersion + 1,
                ReleasedById = userId,
                ReleasedAt = releasedAt
            };
            await uow.Repository<DepartmentTargetHandover>().AddAsync(handover, cancellationToken);
            var recipients = await ResolveTargetManagersAsync(departmentId, cancellationToken);
            if (recipients.Count == 0)
            {
                withoutManagers.Add(department.Name);
            }
            notifications.AddRange(recipients.Select(id => new NotificationDraft(
                id, NotificationType.TargetRevised, "Chỉ tiêu phòng ban đã được phát hành",
                $"Chỉ tiêu KPI năm {year} của phòng {department.Name} đã được phát hành. Vui lòng xem và xác nhận.",
                NotificationSeverity.Important, NotificationRelatedType.Target, handover.Id,
                TargetYear: year, TargetDepartmentId: departmentId)));
        }
        return (notifications, withoutManagers);
    }

    private Task<List<Guid>> ResolveTargetManagersAsync(Guid departmentId, CancellationToken cancellationToken) =>
        ResolveTargetManagersAsync(uow, permissions, departmentId, cancellationToken);

    internal static async Task<List<Guid>> ResolveTargetManagersAsync(
        IUnitOfWork unitOfWork, IPermissionService permissionService, Guid departmentId, CancellationToken cancellationToken)
    {
        var candidates = await ActiveTargetManagerAccounts(unitOfWork, departmentId)
            .Select(account => new { account.Id, account.EmployeeId }).ToListAsync(cancellationToken);
        var recipients = new HashSet<Guid>();
        foreach (var account in candidates)
        {
            if (await permissionService.HasPermissionAsync(account.Id, "target", "manage", PermissionScopes.Dept, cancellationToken))
            {
                recipients.Add(account.EmployeeId);
            }
        }
        return [.. recipients];
    }

    private static IQueryable<Account> ActiveTargetManagerAccounts(IUnitOfWork unitOfWork, Guid departmentId)
    {
        var now = DateTimeOffset.UtcNow;
        return unitOfWork.Repository<Account>().Query(false).AsNoTracking()
            .Where(account => !account.IsLocked && (account.LockedUntil == null || account.LockedUntil <= now)
                && account.Employee.DepartmentId == departmentId && account.Employee.Status == EmployeeStatus.Active);
    }

    private IQueryable<DepartmentTargetHandover> HandoverVersions(Guid departmentId, int year) =>
        uow.Repository<DepartmentTargetHandover>().Query(false)
            .Where(row => row.DepartmentId == departmentId && row.Year == year)
            .OrderByDescending(row => row.Version);

    private async Task<Department> FindHandoverDepartmentAsync(Guid departmentId, CancellationToken cancellationToken) =>
        await uow.Departments.Query(false).AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == departmentId && d.LevelType == DepartmentLevelType.Department, cancellationToken)
            ?? throw new NotFoundException("Department not found.");

    private static void ValidateHandoverYear(int year)
    {
        if (year is < 1900 or > 9999)
        {
            throw new ValidationException("Invalid year.");
        }
    }

    private static DepartmentTargetHandoverDto ToHandoverDto(DepartmentTargetHandover row) =>
        new(row.Id, row.DepartmentId, row.Year, row.Version, row.Status, row.ReleasedAt,
            row.DecidedAt, row.DecidedBy?.FullName, row.Reason);
}
