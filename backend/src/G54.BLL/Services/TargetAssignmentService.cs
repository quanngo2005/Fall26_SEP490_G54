using System.Globalization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAssignment;
using G54.DAL.Entities;
using G54.DAL.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace G54.BLL.Services;

/// <summary>
/// Lists target assignments (with the employee feedback status) in the caller's scope. The year plan, employee plan and
/// versions services write targets; contract docs/api/TARGET_ASSIGNMENT_CONTRACT.md.
/// </summary>
public sealed class TargetAssignmentService(
    ITargetAssignmentRepository targetRepository,
    ITargetAssignmentFeedbackRepository feedbackRepository,
    IPermissionService permissions) : ITargetAssignmentService
{
    public async Task<IReadOnlyList<TargetAssignmentDto>> ListAsync(Guid accountId, TargetAssignmentQueryDto query, CancellationToken cancellationToken = default)
    {
        // Parse status if provided
        TargetAssignmentStatus? status = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            status = EnumApiFormat.ParseEnum<TargetAssignmentStatus>(query.Status, "status");
        }

        // Determine accessible departments
        IReadOnlyCollection<Guid>? ownerDepartmentIds = null;

        if (!await IsAdminAsync(accountId, cancellationToken))
        {
            var callerDepartmentId = await targetRepository.GetAccountDepartmentIdAsync(accountId, cancellationToken)
                ?? throw new ForbiddenException("Bạn không có quyền xem target.");
            ownerDepartmentIds = await targetRepository.GetDescendantDepartmentIdsAsync(callerDepartmentId, cancellationToken);
        }

        // If departmentId is specified, validate it
        if (query.DepartmentId.HasValue)
        {
            if (!await targetRepository.DepartmentExistsAsync(query.DepartmentId.Value, cancellationToken))
            {
                throw new NotFoundException("Phòng ban", query.DepartmentId.Value);
            }

            if (ownerDepartmentIds is not null && !ownerDepartmentIds.Contains(query.DepartmentId.Value))
            {
                throw new ForbiddenException("Bạn không có quyền truy cập phòng ban này.");
            }

            ownerDepartmentIds = [query.DepartmentId.Value];
        }

        var targets = await targetRepository.ListAsync(
            query.KpiDefinitionId,
            query.EvaluationPeriodId,
            status,
            ownerDepartmentIds, cancellationToken);

        var employeeOwnedIds = targets.Where(t => t.EmployeeId.HasValue).Select(t => t.Id).ToList();
        var latestFeedback = await feedbackRepository.GetLatestForTargetsAsync(employeeOwnedIds, cancellationToken);

        return [.. targets.Select(t => ToDtoWithFeedback(t, latestFeedback.GetValueOrDefault(t.Id)))];
    }

    /// <summary>NOT_VIEWED | CONFIRMED | COMMENTED. CONFIRMED only counts when the confirmation is newer than the target's last update.</summary>
    private static string? ComputeFeedbackStatus(TargetAssignment target, TargetAssignmentFeedback? latest)
    {
        if (target.EmployeeId is null)
        {
            return null;
        }

        if (latest is null)
        {
            return "NOT_VIEWED";
        }

        if (latest.Type == TargetAssignmentFeedbackType.Confirm && latest.CreatedAt >= target.UpdatedAt)
        {
            return "CONFIRMED";
        }

        return latest.Type == TargetAssignmentFeedbackType.Comment ? "COMMENTED" : "NOT_VIEWED";
    }

    private Task<bool> IsAdminAsync(Guid accountId, CancellationToken cancellationToken) =>
        permissions.HasPermissionAsync(accountId, "target", "manage", "All", cancellationToken);

    /// <summary>Employee-owned rows carry the feedback status and, once answered, when.</summary>
    private static TargetAssignmentDto ToDtoWithFeedback(TargetAssignment t, TargetAssignmentFeedback? latest)
    {
        var status = ComputeFeedbackStatus(t, latest);
        return ToDto(t, status, status is "CONFIRMED" or "COMMENTED" ? latest?.CreatedAt : null);
    }

    private static TargetAssignmentDto ToDto(
        TargetAssignment t,
        string? feedbackStatus = null,
        DateTimeOffset? feedbackAt = null) => new(
        t.Id,
        t.KpiDefinitionId,
        t.EvaluationPeriodId,
        t.DepartmentId,
        t.EmployeeId,
        t.ParentAssignmentId,
        t.SplitDimension?.ToEnumString(),
        t.Version,
        t.TargetValue,
        t.Status.ToEnumString(),
        t.AssignedAt,
        t.ApprovedAt,
        t.ChangeReason,
        t.CreatedAt,
        t.UpdatedAt,
        feedbackStatus,
        feedbackAt,
        t.EffectiveFrom,
        t.EffectiveTo,
        t.PreviousVersionId,
        t.ChangedByEmployeeId);
}
