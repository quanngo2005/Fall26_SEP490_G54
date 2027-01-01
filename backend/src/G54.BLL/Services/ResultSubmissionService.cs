using System.Text.Json;
using System.Text.RegularExpressions;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Submission;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace G54.BLL.Services;

public sealed partial class ResultSubmissionService(
    IUnitOfWork unitOfWork,
    IStorageService storageService,
    IWorkSubmissionValidator validator,
    IEventBus eventBus,
    ILogger<ResultSubmissionService> logger,
    TimeProvider time,
    IPermissionService permissions,
    IWorkTransactionService transactions) : IResultSubmissionService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Action<ILogger, string, Guid, WorkStatus, WorkStatus, Guid, Exception?> LogWorkflowTransition =
        LoggerMessage.Define<string, Guid, WorkStatus, WorkStatus, Guid>(
            LogLevel.Information,
            new EventId(1, "WorkflowTransition"),
            "Workflow transition logged: Work {WorkCode} ({WorkId}) moved from {FromState} to {ToState} by Actor {ActorId} with Action SUBMIT");

    private static readonly Action<ILogger, int, Guid, string, Guid, Exception?> LogSubmissionWithdrawn =
        LoggerMessage.Define<int, Guid, string, Guid>(
            LogLevel.Information,
            new EventId(2, "SubmissionWithdrawn"),
            "Submission #{SubmissionNo} (ID: {SubmissionId}) on Work {WorkCode} withdrawn by Submitter {EmployeeId}. Work status reverted to IN_PROGRESS");

    [GeneratedRegex(@"<!--\s*METRICS_JSON:\s*(.*?)\s*-->", RegexOptions.Singleline)]
    private static partial Regex MetricsMarkerRegex();

    public async Task<SubmissionContextDto> GetSubmissionContextAsync(
        Guid workId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        var work = await unitOfWork.Works.GetWithDetailsAsync(workId, cancellationToken);
        if (work is null)
        {
            throw new NotFoundException("Công việc", workId);
        }

        if (work.AssigneeEmployeeId != employee.Id)
        {
            throw new ForbiddenException("Bạn không phải là người được phân công thực hiện công việc này.");
        }

        var today = time.GetBusinessToday();
        var kpiCriteria = new List<SubmissionKpiCriteriaDto>();

        if (work.WorkTypeId.HasValue)
        {
            var workTypeKpis = await unitOfWork.WorkTypeKpis.Query()
                .Include(wtk => wtk.KpiDefinition)
                .Where(wtk => wtk.WorkTypeId == work.WorkTypeId.Value
                    && wtk.EffectiveFrom <= today
                    && (wtk.EffectiveTo == null || wtk.EffectiveTo >= today))
                .ToListAsync(cancellationToken);

            foreach (var wtk in workTypeKpis.OrderByDescending(k => k.IsRequired).ThenBy(k => k.KpiDefinition.Code))
            {
                kpiCriteria.Add(new SubmissionKpiCriteriaDto(
                    KpiDefinitionId: wtk.KpiDefinitionId,
                    Code: wtk.KpiDefinition.Code,
                    Name: wtk.KpiDefinition.Name,
                    Description: wtk.KpiDefinition.Description,
                    Unit: wtk.KpiDefinition.Unit,
                    AggregationType: wtk.KpiDefinition.AggregationType.ToEnumString(),
                    Direction: wtk.KpiDefinition.Direction.ToEnumString(),
                    IsRequired: wtk.IsRequired,
                    Formula: wtk.KpiDefinition.Formula));
            }
        }

        var existingSubmissions = await unitOfWork.ResultSubmissions.Query()
            .Where(s => s.WorkId == workId)
            .ToListAsync(cancellationToken);

        var previousCount = existingSubmissions.Count;
        var nextSubmissionNo = previousCount > 0 ? existingSubmissions.Max(s => s.SubmissionNo) + 1 : 1;

        return new SubmissionContextDto(
            WorkId: work.Id,
            WorkCode: work.Code,
            WorkTitle: work.Title,
            WorkStatus: work.Status.ToEnumString(),
            AssigneeEmployeeId: work.AssigneeEmployeeId,
            AssigneeEmployeeName: work.AssigneeEmployee?.FullName ?? "",
            AssigneeEmployeeCode: work.AssigneeEmployee?.EmployeeCode ?? "",
            WorkTypeId: work.WorkTypeId,
            WorkTypeName: work.WorkType?.Name,
            NextSubmissionNo: nextSubmissionNo,
            PreviousSubmissionsCount: previousCount,
            KpiCriteria: kpiCriteria,
            AllowedFileTypes: StorageService.AllowedExtensions.ToArray(),
            MaxFileSizeBytes: StorageService.DefaultMaxFileSizeBytes,
            MaxFileCount: 10);
    }

    public async Task<SubmissionResultDto> CreateSubmissionAsync(
        Guid workId,
        Guid userId,
        CreateWorkSubmissionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var employee = await ResolveEmployeeAsync(userId, cancellationToken);
        var work = await unitOfWork.Works.GetWithDetailsAsync(workId, cancellationToken);
        if (work is null)
        {
            throw new NotFoundException("Công việc", workId);
        }

        if (work.AssigneeEmployeeId != employee.Id)
        {
            throw new ForbiddenException("Chỉ người được giao việc mới có quyền nộp báo cáo kết quả.");
        }

        var leadStatus = await CampaignLeadWork.LeadStatusAsync(unitOfWork.Repository<CampaignCustomer>().Query(), work.Id, cancellationToken);
        if (leadStatus is not null && leadStatus != CampaignContactStatus.Closed)
        {
            throw new BusinessRuleException(ErrorCodes.CampaignWorkLocked, null, 409);
        }

        if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Submit, out var workStatusAfterSubmit))
        {
            throw new ConflictException(
                $"Công việc đang ở trạng thái {work.Status.ToEnumString()}, không thể nộp kết quả.",
                ErrorCodes.SubmissionInvalidState);
        }

        var validationResult = await validator.ValidateAsync(work, employee.Id, request, cancellationToken);
        if (!validationResult.IsValid)
        {
            throw new ValidationException(validationResult.Errors);
        }

        IReadOnlyList<StoredFileMetadata> uploadedFiles = Array.Empty<StoredFileMetadata>();
        if (request.Files is { Count: > 0 })
        {
            uploadedFiles = await storageService.UploadEvidenceFilesAsync(request.Files, cancellationToken);
        }

        // KPI-CALC F2: the evidenced event cannot be after the business date.
        if (request.EvidenceDate is { } evidenceDate && evidenceDate > time.GetBusinessToday())
        {
            throw new BusinessRuleException(ErrorCodes.EvidenceDateInFuture);
        }

        // KPI-CALC F4: a declared source transaction needs both its code and its amount.
        var transactionCode = string.IsNullOrWhiteSpace(request.TransactionCode) ? null : WorkTransactionService.NormalizeCode(request.TransactionCode);
        if ((transactionCode is null) != (request.TransactionAmount is null) || transactionCode is { Length: > 100 })
        {
            throw new ValidationException("transactionCode (tối đa 100 ký tự) và transactionAmount phải được nhập cùng nhau.");
        }

        var codes = (request.TransactionCodes ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        var parsedMetrics = ExtractMetricItems(request);
        var storedComment = BuildStoredComment(request.Comment, parsedMetrics);

        ResultSubmission submission;
        try
        {
            submission = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                // Checked again under the lock: the work may have been closed while the files were uploading.
                var workToUpdate = await unitOfWork.Works.GetForUpdateAsync(work.Id, ct)
                    ?? throw new NotFoundException("Công việc", work.Id);
                if (!WorkStateMachine.TryGetNextStatus(workToUpdate.Status, WorkAction.Submit, out workStatusAfterSubmit))
                {
                    throw new ConflictException(
                        $"Công việc đang ở trạng thái {workToUpdate.Status.ToEnumString()}, không thể nộp kết quả.",
                        ErrorCodes.SubmissionInvalidState);
                }

                var existingSubmissions = await unitOfWork.ResultSubmissions.Query(asNoTracking: false)
                    .Where(s => s.WorkId == workId)
                    .ToListAsync(ct);

                var nextSubmissionNo = existingSubmissions.Count > 0 ? existingSubmissions.Max(s => s.SubmissionNo) + 1 : 1;

                var newSubmission = new ResultSubmission
                {
                    Id = Guid.NewGuid(),
                    WorkId = work.Id,
                    SubmitterEmployeeId = employee.Id,
                    SubmissionNo = nextSubmissionNo,
                    Comment = storedComment,
                    EvidenceDate = request.EvidenceDate,
                    TransactionCode = transactionCode,
                    TransactionAmount = request.TransactionAmount,
                    Status = SubmissionStatus.Submitted,
                    SubmittedAt = time.GetUtcNow(),
                    UpdatedAt = time.GetUtcNow(),
                };

                await unitOfWork.ResultSubmissions.AddAsync(newSubmission, ct);

                foreach (var file in uploadedFiles)
                {
                    var evidence = new Evidence
                    {
                        Id = Guid.NewGuid(),
                        ResultSubmissionId = newSubmission.Id,
                        FileName = file.FileName,
                        FilePath = file.FilePath,
                        MimeType = file.MimeType,
                        FileSize = file.FileSize,
                        Description = request.Comment?.Trim(),
                        UploadedAt = time.GetUtcNow(),
                        UpdatedAt = time.GetUtcNow(),
                    };
                    await unitOfWork.Evidences.AddAsync(evidence, ct);
                }

                // Codes sent before any result support this one.
                foreach (var code in await unitOfWork.Repository<WorkTransaction>().Query(asNoTracking: false)
                    .Where(t => t.WorkId == work.Id && t.SubmissionId == null).ToListAsync(ct))
                {
                    code.SubmissionId = newSubmission.Id;
                }

                var fromState = workToUpdate.Status;
                workToUpdate.Status = workStatusAfterSubmit;
                workToUpdate.UpdatedAt = time.GetUtcNow();
                unitOfWork.Works.Update(workToUpdate);

                LogWorkflowTransition(
                    logger,
                    workToUpdate.Code,
                    workToUpdate.Id,
                    fromState,
                    workStatusAfterSubmit,
                    employee.Id,
                    null);

                if (codes.Count > 0)
                {
                    await unitOfWork.SaveChangesAsync(ct);
                    await transactions.AddWithSubmissionAsync(workToUpdate.Id, userId, codes, request.CustomerCif, ct);
                }

                return newSubmission;
            }, cancellationToken);
        }
        catch
        {
            // The files are already on disk; without a submission row nothing would ever reference them.
            await storageService.DeleteEvidenceFilesAsync(uploadedFiles, CancellationToken.None);
            throw;
        }

        // Core may have confirmed every code at once: then nobody has anything left to review.
        if (submission.Status == SubmissionStatus.Submitted)
        {
            await eventBus.PublishAsync(new WorkSubmittedEvent(
                SubmissionId: submission.Id,
                WorkId: work.Id,
                SubmitterId: employee.Id,
                SubmissionNo: submission.SubmissionNo,
                WorkCode: work.Code,
                WorkTitle: work.Title,
                SubmittedAt: submission.SubmittedAt), cancellationToken);
        }

        return new SubmissionResultDto(
            SubmissionId: submission.Id,
            WorkId: work.Id,
            WorkCode: work.Code,
            SubmissionNo: submission.SubmissionNo,
            Status: submission.Status.ToEnumString(),
            SubmittedAt: submission.SubmittedAt,
            EvidenceCount: uploadedFiles.Count,
            MetricCount: parsedMetrics.Count,
            Comment: request.Comment?.Trim());
    }

    public async Task<IReadOnlyList<SubmissionDetailDto>> GetSubmissionsByWorkIdAsync(
        Guid workId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var viewer = await ResolveEmployeeAsync(userId, cancellationToken);
        var work = await unitOfWork.Works.GetByIdAsync(workId, cancellationToken);
        if (work is null)
        {
            throw new NotFoundException("Công việc", workId);
        }

        var readableDepartments = await ResolveReadableDepartmentsAsync(viewer, userId, cancellationToken);
        if (work.AssigneeEmployeeId != viewer.Id && readableDepartments is { Count: 0 })
        {
            throw new ForbiddenException("Bạn không có quyền xem kết quả nộp của công việc này.");
        }

        var submissions = (await unitOfWork.ResultSubmissions.Query()
            .Include(s => s.SubmitterEmployee)
            .Include(s => s.Evidences)
            .Where(s => s.WorkId == workId)
            .OrderByDescending(s => s.SubmissionNo)
            .ToListAsync(cancellationToken))
            .Where(s => CanViewSubmission(viewer, work.AssigneeEmployeeId, s, readableDepartments))
            .ToList();

        var kpiIds = new HashSet<Guid>();
        var parsedList = new List<(ResultSubmission Sub, string? CleanComment, List<SubmissionMetricInputDto> Metrics)>();

        foreach (var sub in submissions)
        {
            var (cleanComment, metrics) = ParseStoredComment(sub.Comment);
            parsedList.Add((sub, cleanComment, metrics));
            foreach (var m in metrics)
            {
                kpiIds.Add(m.KpiDefinitionId);
            }
        }

        var kpiDict = await unitOfWork.KpiDefinitions.Query()
            .Where(k => kpiIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);

        var reviews = await LatestReviewsAsync(submissions.Select(s => s.Id).ToList(), cancellationToken);
        var result = new List<SubmissionDetailDto>();
        foreach (var (sub, cleanComment, metrics) in parsedList)
        {
            var evidenceDtos = sub.Evidences.Select(e => new SubmissionEvidenceDto(
                Id: e.Id,
                FileName: e.FileName,
                FilePath: e.FilePath,
                MimeType: e.MimeType,
                FileSize: e.FileSize,
                UploadedAt: e.UploadedAt)).ToList();

            var metricDtos = metrics.Select(m =>
            {
                kpiDict.TryGetValue(m.KpiDefinitionId, out var def);
                return new SubmissionMetricItemDto(
                    KpiDefinitionId: m.KpiDefinitionId,
                    KpiCode: def?.Code ?? "UNKNOWN",
                    KpiName: def?.Name ?? "Unknown KPI",
                    Unit: def?.Unit ?? "",
                    Value: m.Value,
                    Denominator: m.Denominator);
            }).ToList();

            var review = reviews.GetValueOrDefault(sub.Id);
            result.Add(new SubmissionDetailDto(
                Id: sub.Id,
                WorkId: work.Id,
                WorkCode: work.Code,
                WorkTitle: work.Title,
                SubmitterEmployeeId: sub.SubmitterEmployeeId,
                SubmitterEmployeeName: sub.SubmitterEmployee?.FullName ?? "",
                SubmitterEmployeeCode: sub.SubmitterEmployee?.EmployeeCode ?? "",
                SubmissionNo: sub.SubmissionNo,
                Status: sub.Status.ToEnumString(),
                Comment: cleanComment,
                SubmittedAt: sub.SubmittedAt,
                UpdatedAt: sub.UpdatedAt,
                Evidences: evidenceDtos,
                Metrics: metricDtos,
                ApprovedBy: ApprovedByOf(sub, review),
                ReviewedByName: review?.ByName,
                ReturnReason: review is { IsReturn: true } ? review.Comment : null,
                ReturnCategory: review is { IsReturn: true } ? review.Category : null,
                ResubmitDeadline: review is { IsReturn: true } ? review.ResubmitDeadline : null));
        }

        return result;
    }

    public async Task<SubmissionDetailDto> GetSubmissionByIdAsync(
        Guid submissionId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var viewer = await ResolveEmployeeAsync(userId, cancellationToken);

        var submission = await unitOfWork.ResultSubmissions.Query()
            .Include(s => s.Work)
            .Include(s => s.SubmitterEmployee)
            .Include(s => s.Evidences)
            .FirstOrDefaultAsync(s => s.Id == submissionId, cancellationToken)
            ?? throw new NotFoundException("Đợt nộp kết quả", submissionId);

        var readableDepartments = await ResolveReadableDepartmentsAsync(viewer, userId, cancellationToken);
        if (!CanViewSubmission(viewer, submission.Work?.AssigneeEmployeeId ?? Guid.Empty, submission, readableDepartments))
        {
            throw new ForbiddenException("Bạn không có quyền xem đợt nộp kết quả này.");
        }

        var (cleanComment, metrics) = ParseStoredComment(submission.Comment);

        var kpiIds = metrics.Select(m => m.KpiDefinitionId).Distinct().ToList();
        var kpiDict = await unitOfWork.KpiDefinitions.Query()
            .Where(k => kpiIds.Contains(k.Id))
            .ToDictionaryAsync(k => k.Id, cancellationToken);

        var evidenceDtos = submission.Evidences.Select(e => new SubmissionEvidenceDto(
            Id: e.Id,
            FileName: e.FileName,
            FilePath: e.FilePath,
            MimeType: e.MimeType,
            FileSize: e.FileSize,
            UploadedAt: e.UploadedAt)).ToList();

        var metricDtos = metrics.Select(m =>
        {
            kpiDict.TryGetValue(m.KpiDefinitionId, out var def);
            return new SubmissionMetricItemDto(
                KpiDefinitionId: m.KpiDefinitionId,
                KpiCode: def?.Code ?? "UNKNOWN",
                KpiName: def?.Name ?? "Unknown KPI",
                Unit: def?.Unit ?? "",
                Value: m.Value,
                Denominator: m.Denominator);
        }).ToList();

        var review = (await LatestReviewsAsync([submission.Id], cancellationToken)).GetValueOrDefault(submission.Id);
        return new SubmissionDetailDto(
            Id: submission.Id,
            WorkId: submission.WorkId,
            WorkCode: submission.Work?.Code ?? "",
            WorkTitle: submission.Work?.Title ?? "",
            SubmitterEmployeeId: submission.SubmitterEmployeeId,
            SubmitterEmployeeName: submission.SubmitterEmployee?.FullName ?? "",
            SubmitterEmployeeCode: submission.SubmitterEmployee?.EmployeeCode ?? "",
            SubmissionNo: submission.SubmissionNo,
            Status: submission.Status.ToEnumString(),
            Comment: cleanComment,
            SubmittedAt: submission.SubmittedAt,
            UpdatedAt: submission.UpdatedAt,
            Evidences: evidenceDtos,
            Metrics: metricDtos,
            ApprovedBy: ApprovedByOf(submission, review),
            ReviewedByName: review?.ByName,
            ReturnReason: review is { IsReturn: true } ? review.Comment : null,
            ReturnCategory: review is { IsReturn: true } ? review.Category : null,
            ResubmitDeadline: review is { IsReturn: true } ? review.ResubmitDeadline : null);
    }

    // Core Banking approves a submission by matching every code of its work, without a verification row.
    private static string? ApprovedByOf(ResultSubmission submission, Review? review) =>
        submission.Status != SubmissionStatus.Approved ? null
            : review?.Decision == VerificationDecision.Approved ? SubmissionApprovedBy.Manager : SubmissionApprovedBy.Core;

    private sealed record Review(
        Guid SubmissionId, VerificationDecision Decision, string ByName, string? Comment, string? Category, DateOnly? ResubmitDeadline, DateTimeOffset? At)
    {
        public bool IsReturn => Decision == VerificationDecision.NeedMoreInfo;
    }

    /// <summary>The last decision on each submission; nothing for one still waiting or approved by Core.</summary>
    private async Task<Dictionary<Guid, Review>> LatestReviewsAsync(List<Guid> submissionIds, CancellationToken cancellationToken) =>
        (await unitOfWork.Repository<Verification>().Query()
            .Where(v => submissionIds.Contains(v.ResultSubmissionId) && v.Decision != VerificationDecision.Pending)
            .Select(v => new Review(
                v.ResultSubmissionId, v.Decision, v.VerifierEmployee.FullName, v.Comment, v.ReasonCategory, v.ResubmitDeadline, v.VerifiedAt))
            .ToListAsync(cancellationToken))
            .GroupBy(r => r.SubmissionId)
            .ToDictionary(g => g.Key, g => g.MaxBy(r => r.At)!);

    public async Task<SubmissionResultDto> WithdrawSubmissionAsync(
        Guid submissionId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var employee = await ResolveEmployeeAsync(userId, cancellationToken);

        var workId = await unitOfWork.ResultSubmissions.Query()
            .Where(s => s.Id == submissionId)
            .Select(s => (Guid?)s.WorkId)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Đợt nộp kết quả", submissionId);

        // Read after the lock, so a verifier's decision or a close made meanwhile is seen.
        var (submission, work) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var work = await unitOfWork.Works.GetForUpdateAsync(workId, ct)
                ?? throw new NotFoundException("Công việc", workId);
            var submission = await unitOfWork.ResultSubmissions.Query(asNoTracking: false)
                .FirstAsync(s => s.Id == submissionId, ct);

            if (submission.SubmitterEmployeeId != employee.Id)
            {
                throw new ForbiddenException("Bạn không phải là người đã nộp báo cáo kết quả này.");
            }

            if (!SubmissionStateMachine.TryGetNextStatus(submission.Status, SubmissionAction.Withdraw, out var statusAfterWithdraw))
            {
                throw new ConflictException(
                    $"Chỉ có thể thu hồi báo cáo ở trạng thái đã nộp (SUBMITTED). Trạng thái hiện tại: {submission.Status.ToEnumString()}.",
                    ErrorCodes.SubmissionInvalidState);
            }

            if (!WorkStateMachine.TryGetNextStatus(work.Status, WorkAction.Reopen, out var workStatusAfterWithdraw))
            {
                throw new ConflictException(
                    $"Công việc đang ở trạng thái {work.Status.ToEnumString()}, không thể thu hồi báo cáo.",
                    ErrorCodes.SubmissionInvalidState);
            }

            submission.Status = statusAfterWithdraw;
            submission.UpdatedAt = time.GetUtcNow();
            unitOfWork.ResultSubmissions.Update(submission);

            work.Status = workStatusAfterWithdraw;
            work.UpdatedAt = time.GetUtcNow();
            unitOfWork.Works.Update(work);


            return (submission, work);
        }, cancellationToken);

        LogSubmissionWithdrawn(logger, submission.SubmissionNo, submission.Id, work.Code, employee.Id, null);

        var (_, metrics) = ParseStoredComment(submission.Comment);

        return new SubmissionResultDto(
            SubmissionId: submission.Id,
            WorkId: work.Id,
            WorkCode: work.Code,
            SubmissionNo: submission.SubmissionNo,
            Status: submission.Status.ToEnumString(),
            SubmittedAt: submission.SubmittedAt,
            EvidenceCount: submission.Evidences.Count,
            MetricCount: metrics.Count,
            Comment: "Thu hồi báo cáo thành công.");
    }

    /// <summary>
    /// Departments whose submissions the viewer may read through <c>submission:read</c>. Null = unrestricted (All);
    /// empty = no department scope (Own or none), so only the viewer's own submissions and assigned works are visible.
    /// </summary>
    private async Task<HashSet<Guid>?> ResolveReadableDepartmentsAsync(Employee viewer, Guid accountId, CancellationToken cancellationToken)
    {
        var granted = await permissions.GetEffectivePermissionsAsync(accountId, cancellationToken);
        var level = AccessScope.LevelFor(granted, "submission", "read");
        if (level >= AccessScope.AllLevel)
        {
            return null;
        }

        if (level < AccessScope.DeptLevel)
        {
            return [];
        }

        var hierarchy = await DepartmentHierarchy.LoadAsync(unitOfWork.Departments.Query(), cancellationToken);
        return AccessScope.DepartmentsInScope(level, viewer.DepartmentId, hierarchy) ?? [];
    }

    /// <summary>Viewer is the submitter or the work's assignee, or the submitter sits in a department the viewer's scope covers.</summary>
    private static bool CanViewSubmission(
        Employee viewer,
        Guid workAssigneeId,
        ResultSubmission submission,
        HashSet<Guid>? readableDepartments)
    {
        if (viewer.Id == submission.SubmitterEmployeeId || viewer.Id == workAssigneeId)
        {
            return true;
        }

        if (readableDepartments is null)
        {
            return true;
        }

        return submission.SubmitterEmployee is not null
            && readableDepartments.Contains(submission.SubmitterEmployee.DepartmentId);
    }

    private async Task<Employee> ResolveEmployeeAsync(Guid userId, CancellationToken cancellationToken)
    {
        var employee = await unitOfWork.Employees.Query()
            .Include(e => e.Account)
            .FirstOrDefaultAsync(e => e.Id == userId || e.Account!.Id == userId, cancellationToken);

        if (employee is null || employee.Status != EmployeeStatus.Active)
        {
            throw new UnauthorizedException("Không tìm thấy thông tin nhân viên hợp lệ hoặc tài khoản đã bị khóa.");
        }

        return employee;
    }

    private static List<SubmissionMetricInputDto> ExtractMetricItems(CreateWorkSubmissionRequestDto request)
    {
        if (request.MetricItems is { Count: > 0 })
        {
            return request.MetricItems;
        }

        if (!string.IsNullOrWhiteSpace(request.MetricItemsJson))
        {
            try
            {
                return JsonSerializer.Deserialize<List<SubmissionMetricInputDto>>(
                    request.MetricItemsJson,
                    JsonOptions) ?? new();
            }
            catch
            {
                return new();
            }
        }

        return new();
    }

    internal static string? BuildStoredComment(string? userComment, List<SubmissionMetricInputDto> metrics)
    {
        var trimmedComment = userComment?.Trim();
        if (metrics.Count == 0)
        {
            return trimmedComment;
        }

        var metricsJson = JsonSerializer.Serialize(metrics, JsonOptions);
        var marker = $"<!-- METRICS_JSON: {metricsJson} -->";

        return string.IsNullOrWhiteSpace(trimmedComment)
            ? marker
            : $"{trimmedComment}\n\n{marker}";
    }

    internal static (string? CleanComment, List<SubmissionMetricInputDto> Metrics) ParseStoredComment(string? storedComment)
    {
        if (string.IsNullOrWhiteSpace(storedComment))
        {
            return (null, new List<SubmissionMetricInputDto>());
        }

        var match = MetricsMarkerRegex().Match(storedComment);
        if (!match.Success)
        {
            return (storedComment.Trim(), new List<SubmissionMetricInputDto>());
        }

        var cleanComment = storedComment.Replace(match.Value, "").Trim();
        var resultComment = string.IsNullOrEmpty(cleanComment) ? null : cleanComment;

        try
        {
            var json = match.Groups[1].Value;
            var metrics = JsonSerializer.Deserialize<List<SubmissionMetricInputDto>>(json, JsonOptions)
                ?? new List<SubmissionMetricInputDto>();
            return (resultComment, metrics);
        }
        catch
        {
            return (resultComment, new List<SubmissionMetricInputDto>());
        }
    }
}
