using System.Data;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Verification;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace G54.BLL.Services;

public sealed partial class VerificationService(
    AppDbContext db,
    ILogger<VerificationService> logger,
    TimeProvider time,
    IPermissionService permissions,
    IQaSamplingPolicy? qaSampling = null,
    INotifier? notifier = null) : IVerificationService
{
    private static readonly Action<ILogger, string, Guid, Guid, Exception?> LogVerificationAudit =
        LoggerMessage.Define<string, Guid, Guid>(
            LogLevel.Information,
            new EventId(1, "VerificationAudit"),
            "Verification audit: Decision={Decision}, SubmissionId={SubmissionId}, VerifierId={VerifierId}");

    private const string DossierNotFoundMessage = "Không tìm thấy hồ sơ nộp kết quả công việc yêu cầu thẩm định.";

    public async Task<VerificationDossierDto> GetDossierAsync(
        Guid submissionId,
        Guid actorAccountId,
        CancellationToken cancellationToken = default)
    {
        var submission = await db.ResultSubmissions
            .AsNoTracking()
            .Include(s => s.SubmitterEmployee)
                .ThenInclude(e => e.Department)
            .Include(s => s.SubmitterEmployee)
                .ThenInclude(e => e.JobPosition)
            .Include(s => s.Work)
                .ThenInclude(w => w.WorkType)
                    .ThenInclude(wt => wt!.WorkTypeKpis)
                        .ThenInclude(k => k.KpiDefinition)
            .Include(s => s.Evidences)
            .FirstOrDefaultAsync(s => s.Id == submissionId, cancellationToken)
            ?? throw new NotFoundException(DossierNotFoundMessage);

        await EnsureCanReviewSubmitterAsync(actorAccountId, submission.SubmitterEmployee?.DepartmentId, cancellationToken);

        var submitter = new SubmitterInfoDto(
            submission.SubmitterEmployeeId,
            submission.SubmitterEmployee?.EmployeeCode ?? string.Empty,
            submission.SubmitterEmployee?.FullName ?? "Cán bộ nộp",
            submission.SubmitterEmployee?.JobPosition?.Title ?? "Nhân viên",
            submission.SubmitterEmployee?.Department?.Name ?? "Phòng ban");

        // Same in-effect mapping VerifiedResultRecorder will use on approval, so the dossier shows the KPI the
        // approval would actually record.
        var primaryKpi = VerifiedResultRecorder
            .SelectInEffectMapping(submission.Work.WorkType, time.GetBusinessToday())?.KpiDefinition;
        KpiItemDto? kpiItem = null;
        if (primaryKpi is not null)
        {
            var declared = ResultSubmissionService.ParseStoredComment(submission.Comment).Metrics
                .FirstOrDefault(m => m.KpiDefinitionId == primaryKpi.Id);
            kpiItem = new KpiItemDto(
                primaryKpi.Id,
                primaryKpi.Code,
                primaryKpi.Name,
                declared?.Value ?? 0m,
                primaryKpi.Unit);
        }

        var evidenceFiles = submission.Evidences
            .OrderBy(e => e.FileName)
            .Select(e => new EvidenceItemDto(
                e.Id,
                e.FileName,
                e.FileSize,
                e.MimeType,
                $"/evidence/{e.Id}/preview",
                $"/evidence/{e.Id}/download"))
            .ToList();

        var controlStandards = new List<ControlStandardDto>
        {
            new("STD-01", "Số lượng khớp với báo cáo đối soát Core Banking", true),
            new("STD-02", "Báo cáo nộp đúng hạn thỏa thuận SLA", true),
            new("STD-03", "Tuân thủ chữ ký pháp lý trên hợp đồng tín dụng", true),
        };

        var kpi = await WorkKpiStatus.LoadAsync(
            db.Works.AsNoTracking(), db.WorkTransactions.AsNoTracking(), [submission.WorkId], cancellationToken);
        return new VerificationDossierDto(
            submission.Id,
            SubmissionCode(submission.Work.Code, submission.SubmissionNo),
            submission.SubmissionNo,
            submission.WorkId,
            submission.Work.Code,
            submission.Work.Title,
            submitter,
            submission.SubmittedAt,
            kpiItem,
            submission.Comment,
            evidenceFiles,
            controlStandards,
            submission.Status.ToEnumString(),
            new VerificationWorkDto(
                submission.Work.Status.ToEnumString(),
                submission.Work.WorkType?.Name,
                submission.Work.CustomerName,
                submission.Work.CustomerCif,
                submission.Work.PlannedEndDate,
                kpi.GetValueOrDefault(submission.WorkId),
                await WorkCodes.LoadAsync(db, submission.WorkId, cancellationToken)));
    }

    public async Task<VerificationDecisionResultDto> SubmitDecisionAsync(
        Guid submissionId,
        Guid actorAccountId,
        SubmitVerificationDecisionDto dto,
        CancellationToken cancellationToken = default)
    {
        ValidateDecisionPayload(dto, time.GetBusinessNow());

        var account = await db.Accounts
            .Include(a => a.Employee)
            .FirstOrDefaultAsync(a => a.Id == actorAccountId, cancellationToken);

        if (account?.Employee is null || account.IsLocked || account.Employee.Status != EmployeeStatus.Active)
        {
            throw new UnauthorizedException("Không xác định được thông tin nhân sự thẩm định từ tài khoản hiện tại.");
        }

        var verifier = account.Employee;

        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var submission = await db.ResultSubmissions
            .Include(s => s.Work)
                .ThenInclude(w => w.WorkType)
                    .ThenInclude(wt => wt!.WorkTypeKpis)
                        .ThenInclude(k => k.KpiDefinition)
            .Include(s => s.Verifications)
            .Include(s => s.SubmitterEmployee)
            .FirstOrDefaultAsync(s => s.Id == submissionId, cancellationToken);

        if (submission is null)
        {
            throw new NotFoundException(DossierNotFoundMessage);
        }

        await EnsureCanReviewSubmitterAsync(actorAccountId, submission.SubmitterEmployee?.DepartmentId, cancellationToken);

        // BR-02: Maker-Checker rule: Verifier cannot be the submitter (business rule violation → 422)
        if (submission.SubmitterEmployeeId == verifier.Id)
        {
            throw new BusinessRuleException(ErrorCodes.MakerCannotBeChecker, statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        // BR-13: Approved submission is permanently locked
        if (submission.Status == SubmissionStatus.Approved)
        {
            throw new BusinessRuleException(ErrorCodes.EvidenceLocked, statusCode: StatusCodes.Status409Conflict);
        }

        var normalizedDecision = dto.Decision.Trim().ToUpperInvariant();
        var (dbDecision, action, workAction, actionText) = normalizedDecision switch
        {
            "APPROVED" => (
                VerificationDecision.Approved,
                SubmissionAction.Approve,
                WorkAction.Verify,
                "Phê duyệt kết quả hoàn tất"),
            "REVISION_REQUIRED" => (
                VerificationDecision.NeedMoreInfo,
                SubmissionAction.RequestRevision,
                WorkAction.Reopen,
                "Yêu cầu bổ sung/làm lại đã được gửi tới cán bộ nộp"),
            "REJECTED" => (
                VerificationDecision.Rejected,
                SubmissionAction.Reject,
                WorkAction.Reject,
                "Đã từ chối hồ sơ kết quả công việc"),
            _ => throw new ValidationException("Quyết định thẩm định không hợp lệ.")
        };

        if (!SubmissionStateMachine.TryGetNextStatus(submission.Status, action, out var newSubmissionStatus))
        {
            throw new ConflictException(
                $"Hồ sơ đang ở trạng thái {submission.Status.ToEnumString()}, không thể thẩm định.",
                ErrorCodes.VerificationInvalidState);
        }

        if (!WorkStateMachine.TryGetNextStatus(submission.Work.Status, workAction, out var newWorkStatus))
        {
            throw new ConflictException(
                $"Công việc đang ở trạng thái {submission.Work.Status.ToEnumString()}, không thể thẩm định.",
                ErrorCodes.VerificationInvalidState);
        }

        var nextRoundNo = submission.Verifications.Count > 0
            ? submission.Verifications.Max(v => v.RoundNo) + 1
            : 1;

        var now = time.GetUtcNow();
        var returned = dbDecision == VerificationDecision.NeedMoreInfo;
        var verification = new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission.Id,
            VerifierEmployeeId = verifier.Id,
            RoundNo = nextRoundNo,
            Decision = dbDecision,
            Comment = dto.Feedback?.Trim(),
            VerifiedAt = now,
            UpdatedAt = now,
            ResubmitDeadline = returned
                ? DateOnly.FromDateTime(dto.ResubmitDeadline!.Value.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime)
                : null,
            ReasonCategory = returned ? dto.ReasonCategory ?? ResubmitReason.EmployeeError : null,
        };

        db.Verifications.Add(verification);
        try
        {
            if (dbDecision == VerificationDecision.Approved)
            {
                // The approval confirms the dossier only; KPI comes from matched Core Banking rows.
                db.VerifiedWorkResults.Add(new VerifiedWorkResult
                {
                    Id = Guid.NewGuid(),
                    VerificationId = verification.Id,
                    VerifiedAt = now,
                    UpdatedAt = now,
                    Status = VerifiedResultStatus.Valid,
                });

                if (await AllCodesMatchedAsync(submission.WorkId, cancellationToken)
                    && WorkStateMachine.TryGetNextStatus(newWorkStatus, WorkAction.Complete, out var done))
                {
                    newWorkStatus = done;
                }
            }

            // Insert the verification before APPROVED closes the submission in the database trigger.
            if (transaction is not null)
            {
                await db.SaveChangesAsync(cancellationToken);
            }

            submission.Status = newSubmissionStatus;
            submission.UpdatedAt = now;
            submission.Work.Status = newWorkStatus;
            submission.Work.UpdatedAt = now;
            if (dbDecision == VerificationDecision.Approved)
            {
                submission.Work.CompletedAt ??= submission.SubmittedAt;

                // BR-32: a random 5% of manually approved results is queued for QA re-verification.
                if (qaSampling?.ShouldSample(submission.Work) == true
                    && !await db.QaSamples.AnyAsync(x => x.ResultSubmissionId == submission.Id, cancellationToken))
                {
                    db.QaSamples.Add(new QaSample
                    {
                        Id = Guid.NewGuid(),
                        ResultSubmissionId = submission.Id,
                        SubmitterEmployeeId = submission.SubmitterEmployeeId,
                        Status = QaSampleStatus.Pending,
                        SampledAt = now,
                    });
                }
            }
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (PostgresConflict.IsSerializationFailure(ex))
        {
            throw new ConflictException("Hồ sơ đã được xử lý đồng thời. Vui lòng tải lại hồ sơ.", ErrorCodes.VerificationInvalidState);
        }

        LogVerificationAudit(logger, normalizedDecision, submission.Id, verifier.Id, null);
        if (notifier is not null)
        {
            await notifier.TryPublishAsync(
                [AutomaticNotifications.SubmissionDecided(submission, submission.Work, verifier, normalizedDecision, dto.Feedback)],
                cancellationToken);
        }

        var message = $"Quyết định thẩm định đã được ghi nhận: {actionText}.";

        return new VerificationDecisionResultDto(
            verification.Id,
            dbDecision.ToApiDecision(),
            newSubmissionStatus.ToEnumString(),
            newWorkStatus.ToEnumString(),
            now,
            message);
    }

    public async Task<List<VerificationHistoryDto>> GetHistoryAsync(
        Guid submissionId,
        Guid actorAccountId,
        CancellationToken cancellationToken = default)
    {
        var submitterDepartmentId = await db.ResultSubmissions
            .AsNoTracking()
            .Where(s => s.Id == submissionId)
            .Select(s => (Guid?)s.SubmitterEmployee!.DepartmentId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(DossierNotFoundMessage);

        await EnsureCanReviewSubmitterAsync(actorAccountId, submitterDepartmentId, cancellationToken);

        var verifications = await db.Verifications
            .AsNoTracking()
            .Include(v => v.VerifierEmployee)
            .Where(v => v.ResultSubmissionId == submissionId)
            .OrderBy(v => v.RoundNo)
            .ToListAsync(cancellationToken);

        return verifications
            .Select(v => new VerificationHistoryDto(
                v.Id,
                v.ResultSubmissionId,
                v.RoundNo,
                v.Decision.ToApiDecision(),
                v.Comment,
                v.VerifierEmployeeId,
                v.VerifierEmployee.FullName,
                v.VerifiedAt,
                v.ResubmitDeadline,
                v.ReasonCategory))
            .ToList();
    }

    /// <summary>
    /// Enforces the verification:decide scope of the caller against the submitter's department. All bypasses the
    /// department check; Dept/Branch limit the review to the caller's department subtree (or the branch subtree).
    /// Own or no grant cannot review anyone's submission.
    /// </summary>
    private async Task EnsureCanReviewSubmitterAsync(Guid actorAccountId, Guid? submitterDepartmentId, CancellationToken cancellationToken)
    {
        var granted = await permissions.GetEffectivePermissionsAsync(actorAccountId, cancellationToken);
        var level = AccessScope.LevelFor(granted, "verification", "decide");
        if (level >= AccessScope.AllLevel)
        {
            return;
        }

        var verifier = await db.Accounts
            .AsNoTracking()
            .Include(a => a.Employee)
            .Where(a => a.Id == actorAccountId)
            .Select(a => a.Employee)
            .FirstOrDefaultAsync(cancellationToken);
        if (verifier is null)
        {
            throw new UnauthorizedException("Không xác định được thông tin nhân sự thẩm định từ tài khoản hiện tại.");
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(db.Departments.AsNoTracking(), cancellationToken);
        var covered = AccessScope.DepartmentsInScope(level, verifier.DepartmentId, hierarchy);
        if (submitterDepartmentId is not { } submitterDept || covered is null || !covered.Contains(submitterDept))
        {
            throw new ForbiddenException("Bạn không có quyền thẩm định kết quả của nhân sự ngoài phạm vi phòng ban được phân quyền.");
        }
    }

    private async Task<bool> AllCodesMatchedAsync(Guid workId, CancellationToken cancellationToken)
    {
        var codes = db.WorkTransactions.Where(t => t.WorkId == workId && t.Reason != WorkTransactionReason.EnteredByMistake);
        return await codes.AnyAsync(cancellationToken)
            && !await codes.AnyAsync(t => t.Status != WorkTransactionStatus.Matched, cancellationToken);
    }

    private static void ValidateDecisionPayload(SubmitVerificationDecisionDto dto, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(dto.Decision))
        {
            throw new ValidationException("Quyết định thẩm định là bắt buộc.");
        }

        var dec = dto.Decision.Trim().ToUpperInvariant();
        if (dec is not ("APPROVED" or "REVISION_REQUIRED" or "REJECTED"))
        {
            throw new ValidationException("Quyết định thẩm định chỉ được là APPROVED, REVISION_REQUIRED hoặc REJECTED.");
        }

        if (dec is "REVISION_REQUIRED" or "REJECTED")
        {
            if (string.IsNullOrWhiteSpace(dto.Feedback) || dto.Feedback.Trim().Length < 10)
            {
                throw new ValidationException("Ý kiến chỉ đạo/lý do là bắt buộc và phải có độ dài tối thiểu 10 ký tự khi yêu cầu làm lại hoặc từ chối.");
            }
        }

        if (dec is "REVISION_REQUIRED")
        {
            if (!dto.ResubmitDeadline.HasValue)
            {
                throw new ValidationException("Hạn chót nộp lại là bắt buộc khi yêu cầu sửa đổi hồ sơ.");
            }

            if (dto.ResubmitDeadline.Value <= now)
            {
                throw new ValidationException("Hạn chót nộp lại phải lớn hơn thời điểm hiện tại.");
            }

            if (dto.ReasonCategory is not (null or ResubmitReason.EmployeeError or ResubmitReason.CustomerRequest))
            {
                throw new ValidationException("Nhóm lý do trả lại chỉ có thể là EMPLOYEE_ERROR hoặc CUSTOMER_REQUEST.");
            }
        }
    }
}
