using System.Text.Json;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Work;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.BLL.Services;

// PATCH /works/{id}/status with an outcome (WORK_LIFECYCLE_CONTRACT.md §6): the assignee ends their own work.
public sealed partial class WorkService
{
    private const int MaxReasonCodeLength = 50;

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
        var (requiredStatus, label) = ParseOutcome(dto);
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
        await MarkMistakenAsync(work.Id, dto.MistakenTransactionIds ?? [], now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        work.Status = nextStatus;
        work.Outcome = dto.Outcome;
        work.UpdatedAt = now;
        await SetCompletedAtAsync(work, now, cancellationToken);

        var reason = string.IsNullOrWhiteSpace(dto.Reason) ? null : dto.Reason.Trim();
        var verb = target == WorkStatus.Done ? "Đóng công việc" : "Ngừng công việc";
        await AddActivityAsync(
            work.Id,
            actor.Id,
            target == WorkStatus.Done ? "CLOSED" : "STOPPED",
            reason is null ? $"{verb}: {label}" : $"{verb}: {label}. {reason}",
            cancellationToken,
            JsonSerializer.Serialize(
                new { outcome = dto.Outcome, reasonCode = dto.ReasonCode, reason, mistakenTransactionIds = dto.MistakenTransactionIds ?? [] }));
    }

    private static (WorkStatus Status, string Label) ParseOutcome(WorkStatusDto dto)
    {
        if (dto.ReasonCode is { Length: > MaxReasonCodeLength })
        {
            throw new ValidationException($"reasonCode không được vượt quá {MaxReasonCodeLength} ký tự.");
        }

        return Outcomes.TryGetValue(dto.Outcome!, out var outcome)
            ? outcome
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

    private async Task MarkMistakenAsync(Guid workId, IReadOnlyCollection<Guid> transactionIds, DateTimeOffset now, CancellationToken cancellationToken)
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
    private static bool CanClose(WorkStatus status, Guid assigneeId, Guid? managerId, Guid? viewerId, bool isLeadWork) =>
        !isLeadWork
        && viewerId is not null
        && (viewerId == assigneeId || viewerId == managerId)
        && WorkStateMachine.TryGetNextStatus(status, WorkAction.Close, out _);

    private static ConflictException InvalidTransition(WorkStatus current, WorkStatus target) => new(
        $"Không thể chuyển công việc từ trạng thái {current.ToEnumString()} sang {target.ToEnumString()}.",
        ErrorCodes.WorkInvalidState);
}
