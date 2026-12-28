using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Validation;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

/// <summary>What an employee answers to their targets, and what the department manager replies.</summary>
public sealed partial class MyTargetsService
{
    private const int ReasonMaxLength = 500;

    public async Task<TargetFeedbackDto> SubmitFeedbackAsync(
        Guid userId, int year, SubmitTargetFeedbackRequest request, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ValidationException("Lý do góp ý là bắt buộc.");
        }

        if (request.Reason.Length > ReasonMaxLength)
        {
            throw new BusinessRuleException(
                ErrorCodes.MaxLengthExceeded,
                $"Lý do góp ý không được vượt quá {ReasonMaxLength} ký tự.");
        }

        var yearPeriod = await uow.EvaluationPeriods.GetYearAsync(year, cancellationToken)
            ?? throw new NotFoundException($"Kỳ đánh giá năm {year} không tồn tại.");

        var targetAssignment = await uow.TargetAssignments.Query(false)
            .Include(t => t.KpiDefinition)
            .Where(t => t.EmployeeId == employee.Id
                && t.KpiDefinitionId == request.KpiId
                && t.EvaluationPeriodId == yearPeriod.Id
                && t.SplitDimension == TargetSplitDimension.Org
                && t.Status == TargetAssignmentStatus.Active)
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Không tìm thấy chỉ tiêu KPI của bạn cho năm này.");

        // the year alone may be proposed, its quarters are left to the manager then
        var proposed = new[] { request.ProposedQ1, request.ProposedQ2, request.ProposedQ3, request.ProposedQ4 };
        if (request.ProposedYear.HasValue && proposed.Any(q => q.HasValue)
            && targetAssignment.KpiDefinition.AggregationType.IsSplit())
        {
            var made = targetAssignment.KpiDefinition.AggregationType.Total(proposed.Select(q => q ?? 0));
            if (made != request.ProposedYear.Value)
            {
                throw new BusinessRuleException(
                    ErrorCodes.TargetFeedbackProposedSumMismatch, statusCode: 422);
            }
        }

        var now = time.GetUtcNow();
        var feedback = new TargetAssignmentFeedback
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = targetAssignment.Id,
            EmployeeId = employee.Id,
            Type = TargetAssignmentFeedbackType.Comment,
            Comment = request.Reason,
            ProposedYear = request.ProposedYear,
            ProposedQ1 = request.ProposedQ1,
            ProposedQ2 = request.ProposedQ2,
            ProposedQ3 = request.ProposedQ3,
            ProposedQ4 = request.ProposedQ4,
            CreatedAt = now
        };

        await uow.TargetAssignmentFeedbacks.AddAsync(feedback, cancellationToken);
        await uow.SaveChangesAsync(cancellationToken);

        await changeLog.LogAsync(
            userId, TargetChangeLogAction.Feedback, tier: 3, kpiId: request.KpiId,
            unit: targetAssignment.KpiDefinition.Unit, period: "YEAR",
            oldValue: targetAssignment.TargetValue, newValue: request.ProposedYear,
            basis: "FEEDBACK", employeeId: employee.Id, departmentId: employee.DepartmentId, year: year,
            cancellationToken: cancellationToken);

        var hierarchy = await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), cancellationToken);
        var unit = DepartmentHandover.UnitOf(hierarchy, employee.DepartmentId);
        var managers = await NotificationRecipients.ManagersOfDepartmentAsync(uow.Repository<UserRole>().Query(false), unit, cancellationToken);
        await notifier.TryPublishAsync(
            managers.Where(id => id != employee.Id).Select(id => new NotificationDraft(
                id, NotificationType.TargetFeedbackSent, $"{employee.FullName} góp ý chỉ tiêu năm {year}",
                $"{targetAssignment.KpiDefinition.Name}: {request.Reason}",
                NotificationSeverity.Important, NotificationRelatedType.Target, unit)).ToList(),
            cancellationToken);
        return (await ToFeedbackDtosAsync([feedback.Id], cancellationToken)).Single();
    }

    public async Task<TargetFeedbackDto> ReplyFeedbackAsync(
        Guid userId, Guid feedbackId, ReplyTargetFeedbackRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reply))
        {
            throw new ValidationException("Nội dung phản hồi là bắt buộc.");
        }

        if (request.Reply.Length > ReasonMaxLength)
        {
            throw new BusinessRuleException(
                ErrorCodes.MaxLengthExceeded,
                $"Nội dung phản hồi không được vượt quá {ReasonMaxLength} ký tự.");
        }

        var feedback = await uow.TargetAssignmentFeedbacks.Query(false)
            .Include(f => f.TargetAssignment).ThenInclude(t => t.KpiDefinition)
            .Include(f => f.Employee)
            .FirstOrDefaultAsync(f => f.Id == feedbackId, cancellationToken)
            ?? throw new NotFoundException("Góp ý", feedbackId);

        // DM scope: own department only (reuses the Phase 2/3 target:manage department-access rule).
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(
            uow, permissions, userId, feedback.Employee.DepartmentId, cancellationToken);

        feedback.Reply = request.Reply;
        feedback.RepliedBy = (await ResolveEmployeeAsync(userId, cancellationToken)).Id;
        feedback.RepliedAt = time.GetUtcNow();

        await uow.SaveChangesAsync(cancellationToken);

        await changeLog.LogAsync(
            userId, TargetChangeLogAction.Reply, tier: 3, kpiId: feedback.TargetAssignment.KpiDefinitionId,
            unit: feedback.TargetAssignment.KpiDefinition.Unit, period: "YEAR",
            oldValue: null, newValue: null, basis: "REPLY",
            employeeId: feedback.EmployeeId, departmentId: feedback.Employee.DepartmentId,
            cancellationToken: cancellationToken);

        await notifier.TryPublishAsync(
            [new NotificationDraft(
                feedback.EmployeeId, NotificationType.TargetFeedbackReplied, "Trưởng phòng đã trả lời góp ý",
                $"{feedback.TargetAssignment.KpiDefinition.Name}: {request.Reply}",
                NotificationSeverity.Important, NotificationRelatedType.Target, null)],
            cancellationToken);
        return (await ToFeedbackDtosAsync([feedback.Id], cancellationToken)).Single();
    }

    public async Task<IReadOnlyList<TargetFeedbackDto>> GetFeedbackAsync(
        Guid userId, Guid departmentId, CancellationToken cancellationToken = default)
    {
        await DepartmentAccessGuard.EnsureDepartmentAccessAsync(uow, permissions, userId, departmentId, cancellationToken);
        // the people of its teams belong to the department
        var units = (await DepartmentHierarchy.LoadAsync(uow.Departments.Query(false), cancellationToken)).Subtree(departmentId);
        var ids = await uow.TargetAssignmentFeedbacks.Query(false)
            .Where(f => f.Type == TargetAssignmentFeedbackType.Comment && units.Contains(f.Employee.DepartmentId))
            .Select(f => f.Id)
            .ToListAsync(cancellationToken);
        return await ToFeedbackDtosAsync(ids, cancellationToken);
    }

    public async Task<IReadOnlyList<TargetFeedbackDto>> GetMyFeedbackAsync(
        Guid userId, int year, Guid? kpiId, CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        var ids = await uow.TargetAssignmentFeedbacks.Query(false)
            .Where(f => f.EmployeeId == employee.Id && f.Type == TargetAssignmentFeedbackType.Comment
                && f.TargetAssignment.EvaluationPeriod.StartDate.Year == year
                && (kpiId == null || f.TargetAssignment.KpiDefinitionId == kpiId))
            .Select(f => f.Id)
            .ToListAsync(cancellationToken);
        return await ToFeedbackDtosAsync(ids, cancellationToken);
    }

    /// <summary>Latest first, each with the numbers in effect now, so a proposal that was followed shows no difference.</summary>
    private async Task<List<TargetFeedbackDto>> ToFeedbackDtosAsync(List<Guid> ids, CancellationToken ct)
    {
        var rows = await uow.TargetAssignmentFeedbacks.Query(false)
            .AsNoTracking()
            .Include(f => f.TargetAssignment).ThenInclude(t => t.KpiDefinition)
            .Include(f => f.TargetAssignment).ThenInclude(t => t.EvaluationPeriod)
            .Include(f => f.Employee)
            .Where(f => ids.Contains(f.Id))
            .OrderByDescending(f => f.CreatedAt)
            .ToListAsync(ct);
        var employeeIds = rows.Select(f => f.EmployeeId).Distinct().ToList();
        var kpiIds = rows.Select(f => f.TargetAssignment.KpiDefinitionId).Distinct().ToList();
        var years = rows.Select(f => f.TargetAssignment.EvaluationPeriod.StartDate.Year).Distinct().ToList();
        var targets = EmployeeTargetRows.Together(await uow.TargetAssignments.Query(false)
                .AsNoTracking()
                .Include(t => t.KpiDefinition)
                .Include(t => t.EvaluationPeriod)
                .Where(t => t.EmployeeId != null && employeeIds.Contains(t.EmployeeId.Value) && kpiIds.Contains(t.KpiDefinitionId)
                    && t.Status == TargetAssignmentStatus.Active
                    && (t.EvaluationPeriod.PeriodType == PeriodType.Year || t.EvaluationPeriod.PeriodType == PeriodType.Quarter)
                    && years.Contains(t.EvaluationPeriod.StartDate.Year))
                .ToListAsync(ct))
            .ToLookup(t => (t.EmployeeId!.Value, t.KpiDefinitionId, t.EvaluationPeriod.StartDate.Year));

        var replierIds = rows.Select(f => f.RepliedBy).OfType<Guid>().Distinct().ToList();
        var repliers = await uow.Employees.Query(false).AsNoTracking()
            .Where(e => replierIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.FullName, ct);

        return rows.Select(f =>
        {
            var kpi = f.TargetAssignment.KpiDefinition;
            var year = f.TargetAssignment.EvaluationPeriod.StartDate.Year;
            var own = targets[(f.EmployeeId, kpi.Id, year)].ToList();
            return new TargetFeedbackDto(
                f.Id, year, kpi.Id, kpi.Code, kpi.Name, kpi.Unit, kpi.AggregationType.ToEnumString(),
                f.EmployeeId, f.Employee.EmployeeCode, f.Employee.FullName, f.Comment,
                own.FirstOrDefault(t => t.EvaluationPeriod.PeriodType == PeriodType.Year)?.TargetValue,
                Enumerable.Range(0, 4).Select(q => own.FirstOrDefault(t => t.EvaluationPeriod.PeriodType == PeriodType.Quarter
                    && t.EvaluationPeriod.StartDate.Month == (q * 3) + 1)?.TargetValue).ToList(),
                f.ProposedYear, [f.ProposedQ1, f.ProposedQ2, f.ProposedQ3, f.ProposedQ4],
                f.Reply, f.RepliedBy is { } by ? repliers.GetValueOrDefault(by) : null, f.RepliedAt, f.CreatedAt);
        }).ToList();
    }
}
