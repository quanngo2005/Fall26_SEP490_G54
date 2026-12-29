using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Work;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// PATCH /works/{id}/status with an outcome (WORK_LIFECYCLE_CONTRACT.md §6): the assignee ends their own work, or reopens it.
public sealed partial class WorkService
{
    private const int MaxReasonCodeLength = 50;

    private const string NoteOnly = "NOTE_ONLY";

    /// <summary>Reasons to reopen a lost campaign customer: a note alone does not need the customer back.</summary>
    internal static readonly string[] CampaignReopenReasons = ["CLOSED_BY_MISTAKE", "MORE_WORK"];

    // Built after CampaignReopenReasons: static fields initialise in this order.
    private static readonly string[] ReopenReasons = [NoteOnly, .. CampaignReopenReasons];

    private static readonly Dictionary<string, (WorkStatus Status, string Label)> Outcomes = new(StringComparer.Ordinal)
    {
        [WorkOutcome.Success] = (WorkStatus.Done, "Thành công"),
        [WorkOutcome.Refused] = (WorkStatus.Done, "Khách từ chối"),
        [WorkOutcome.Unreachable] = (WorkStatus.Cancelled, "Không liên lạc được"),
        [WorkOutcome.NotEligible] = (WorkStatus.Cancelled, "Khách không đủ điều kiện"),
        [WorkOutcome.Discontinued] = (WorkStatus.Cancelled, "Không tiếp tục"),
        [WorkOutcome.CreatedByMistake] = (WorkStatus.Cancelled, "Tạo nhầm"),
    };

    /// <summary>Applies the outcome to <paramref name="work"/>, whose row the caller has locked. Saved by the caller.</summary>
    private async Task CloseAsync(Work work, Employee actor, WorkStatusDto dto, WorkStatus target, CancellationToken cancellationToken)
    {
        var requiredStatus = ParseOutcome(dto);
        if (requiredStatus != target)
        {
            throw new ValidationException($"Kết quả {dto.Outcome} chỉ đi với trạng thái {requiredStatus.ToEnumString()}.");
        }

        if (!WorkStateMachine.TryGetNextStatus(work.Status, target == WorkStatus.Done ? WorkAction.Close : WorkAction.Stop, out var nextStatus))
        {
            throw InvalidTransition(work.Status, target);
        }

        var now = time.GetUtcNow();
        await CloseSubmissionsAsync(work.Id, now, cancellationToken);
        await MarkMistakenAsync(db, work.Id, dto.MistakenTransactionIds ?? [], now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        work.Status = nextStatus;
        work.Outcome = dto.Outcome;
        work.UpdatedAt = now;
        await SetCompletedAtAsync(work, now, cancellationToken);

        db.WorkActivities.Add(EndedActivity(work, actor.Id, dto.ReasonCode, TrimToNull(dto.Reason), dto.MistakenTransactionIds, now));
    }

    /// <summary>Takes back ended work whose row the caller has locked. Saved by the caller.</summary>
    private void Reopen(Work work, Employee actor, WorkStatusDto dto)
    {
        if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Resume, out var nextStatus))
        {
            throw InvalidTransition(work.Status, WorkStatus.InProgress);
        }

        var now = time.GetUtcNow();
        var reason = TrimToNull(dto.Reason);
        db.WorkActivities.Add(ReopenedActivity(work.Id, actor.Id, reason, new { outcome = work.Outcome, reasonCode = dto.ReasonCode, reason }, now));
        work.Status = nextStatus;
        work.Outcome = null;
        work.ExclusionConfirmedBy = null;
        work.ExclusionConfirmedAt = null;
        work.UpdatedAt = now;
        if (dto.ReasonCode != NoteOnly)
        {
            work.CompletedAt = null;
        }
    }

    public async Task<WorkDetailDto> ConfirmExclusionAsync(Guid id, Guid userId, ConfirmWorkExclusionDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var reason = TrimToNull(dto.Reason) ?? throw new ValidationException("Lý do không được để trống.");

        // Read after the lock, so a reopen made meanwhile is seen.
        await using var transaction = await RowLock.BeginAsync(db, $"SELECT 1 FROM work WHERE id = {id} FOR UPDATE", cancellationToken);
        var work = await db.Works.Include(w => w.AssigneeEmployee).FirstOrDefaultAsync(w => w.Id == id, cancellationToken)
            ?? throw new NotFoundException("Công việc", id);
        var actor = await ResolveActorAsync(userId, cancellationToken);
        var granted = await permissions.GetEffectivePermissionsAsync(userId, cancellationToken);
        var level = AccessScope.LevelFor(granted, "verification", "decide");
        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var inScope = level >= AccessScope.AllLevel
            || AccessScope.DepartmentsInScope(level, actor.DepartmentId, hierarchy)?.Contains(work.AssigneeEmployee.DepartmentId) == true;
        if (!inScope || work.AssigneeEmployeeId == actor.Id)
        {
            throw new ForbiddenException("Bạn không có quyền xác nhận loại công việc này khỏi tỷ lệ đúng hạn.");
        }

        if (work.Status != WorkStatus.Cancelled)
        {
            throw new ConflictException("Chỉ xác nhận được với công việc đã ngừng.", ErrorCodes.WorkInvalidState);
        }

        var now = time.GetUtcNow();
        work.ExclusionConfirmedBy = actor.Id;
        work.ExclusionConfirmedAt = now;
        work.UpdatedAt = now;
        await AddActivityAsync(work.Id, actor.Id, "EXCLUSION_CONFIRMED", $"Xác nhận không tính vào tỷ lệ đúng hạn: {reason}", cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return await LoadDetailForAsync(id, userId, actor, cancellationToken);
    }

    /// <summary>The history line of a <paramref name="work"/> that has just ended with an outcome.</summary>
    internal static WorkActivity EndedActivity(
        Work work, Guid actorId, string? reasonCode, string? reason, IReadOnlyList<Guid>? mistakenTransactionIds, DateTimeOffset now)
    {
        var closed = work.Status == WorkStatus.Done;
        var message = $"{(closed ? "Đóng" : "Ngừng")} công việc: {Outcomes[work.Outcome!].Label}";
        return new WorkActivity
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            ActorEmployeeId = actorId,
            Action = closed ? "CLOSED" : "STOPPED",
            Message = reason is null ? message : $"{message}. {reason}",
            Detail = JsonSerializer.Serialize(
                new { outcome = work.Outcome, reasonCode, reason, mistakenTransactionIds = mistakenTransactionIds ?? [] }),
            CreatedAt = now,
        };
    }

    /// <summary>The history line of a reopened work; <paramref name="detail"/> keeps what reopening clears.</summary>
    internal static WorkActivity ReopenedActivity(Guid workId, Guid actorId, string? reason, object detail, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        WorkId = workId,
        ActorEmployeeId = actorId,
        Action = "REOPENED",
        Message = reason is null ? "Mở lại công việc" : $"Mở lại công việc: {reason}",
        Detail = JsonSerializer.Serialize(detail),
        CreatedAt = now,
    };

    private static string? TrimToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static WorkStatus ParseOutcome(WorkStatusDto dto)
    {
        if (dto.ReasonCode is { Length: > MaxReasonCodeLength })
        {
            throw new ValidationException($"reasonCode không được vượt quá {MaxReasonCodeLength} ký tự.");
        }

        return Outcomes.TryGetValue(dto.Outcome!, out var outcome)
            ? outcome.Status
            : throw new ValidationException($"outcome phải là một trong: {string.Join(", ", Outcomes.Keys)}.");
    }

    // A result waiting for the verifier must be withdrawn first; one sent back for more information goes with the work.
    private async Task CloseSubmissionsAsync(Guid workId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var open = await db.ResultSubmissions
            .Where(s => s.WorkId == workId && (s.Status == SubmissionStatus.Submitted || s.Status == SubmissionStatus.UnderReview))
            .ToListAsync(cancellationToken);
        foreach (var submission in open)
        {
            if (!SubmissionStateMachine.TryGetNextStatus(submission.Status, SubmissionAction.CloseWithWork, out var withdrawn))
            {
                throw new BusinessRuleException(ErrorCodes.WorkSubmissionPending, statusCode: StatusCodes.Status409Conflict);
            }

            submission.Status = withdrawn;
            submission.UpdatedAt = now;
        }
    }

    internal static async Task MarkMistakenAsync(
        AppDbContext db, Guid workId, IReadOnlyCollection<Guid> transactionIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (transactionIds.Count == 0)
        {
            return;
        }

        var codes = await db.WorkTransactions
            .Where(t => t.WorkId == workId && transactionIds.Contains(t.Id))
            .ToListAsync(cancellationToken);
        if (codes.Count != transactionIds.Distinct().Count())
        {
            throw new ValidationException("mistakenTransactionIds có mã không thuộc công việc này.");
        }

        if (codes.Any(t => t.Status == WorkTransactionStatus.Matched))
        {
            throw new ConflictException("Mã giao dịch đã khớp Core, không thể đánh dấu nhập nhầm.", ErrorCodes.WorkInvalidState);
        }

        foreach (var code in codes)
        {
            code.Status = WorkTransactionStatus.NotMatched;
            code.Reason = WorkTransactionReason.EnteredByMistake;
            code.UpdatedAt = now;
        }

        await WorkTransactionService.EndWorkDisputesAsync(db, codes.Select(t => t.TransactionCode).ToList(), cancellationToken);
    }

    // A result counts from the day it was handed in; work that ended without one counts from the day it was closed.
    private async Task SetCompletedAtAsync(Work work, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (work.Status == WorkStatus.Cancelled || work.Outcome == WorkOutcome.Refused)
        {
            work.CompletedAt = now;
        }
        else if (work.Status == WorkStatus.Done)
        {
            work.CompletedAt ??= await WorkTransactionService.ResultAtAsync(db, work.Id, cancellationToken) ?? now;
        }
    }

    // The rules of closing with an outcome, except a submission still waiting: that one asks the user to withdraw it first.
    private static bool CanClose(WorkStatus status, Guid assigneeId, Guid? managerId, Guid? viewerId, CampaignContactStatus? leadStatus, bool hasResult) =>
        LeadAllows(leadStatus, hasResult, status, WorkAction.Complete, WorkOutcome.Success)
        && viewerId is not null
        && (viewerId == assigneeId || viewerId == managerId)
        && WorkStateMachine.TryGetNextStatus(status, WorkAction.Close, out _);

    private static bool CanReopen(WorkStatus status, Guid assigneeId, Guid? viewerId, CampaignContactStatus? leadStatus) =>
        viewerId == assigneeId
        && LeadAllows(leadStatus, false, status, WorkAction.Resume, null)
        && WorkStateMachine.TryGetNextStatus(status, WorkAction.Resume, out _);

    // The Work of a campaign customer follows the customer. Once that customer has agreed, the only changes left here are
    // to reopen the finished Work and to close it again as a success (it may have become overdue meanwhile),
    // which needs a result: agreeing alone, without a code or a submission, is not one.
    private static bool LeadAllows(CampaignContactStatus? leadStatus, bool hasResult, WorkStatus current, WorkAction action, string? outcome) => leadStatus switch
    {
        null => true,
        CampaignContactStatus.Closed when action == WorkAction.Resume => current is WorkStatus.Verified or WorkStatus.Done,
        CampaignContactStatus.Closed when action == WorkAction.Complete =>
            hasResult && outcome == WorkOutcome.Success && current is WorkStatus.InProgress or WorkStatus.Overdue,
        _ => false,
    };

    private static ConflictException InvalidTransition(WorkStatus current, WorkStatus target) => new(
        $"Không thể chuyển công việc từ trạng thái {current.ToEnumString()} sang {target.ToEnumString()}.",
        ErrorCodes.WorkInvalidState);
}
