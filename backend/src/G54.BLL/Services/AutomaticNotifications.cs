using System.Globalization;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>The notifications the system raises by itself, with the Vietnamese text each one shows.</summary>
internal static class AutomaticNotifications
{
    private const int MaxTitleLength = 200;
    private const int MaxBodyLength = 2000;

    /// <summary>An employee asked to hand a work over: their direct manager is told and settles it. The recipient hears only once it is decided.</summary>
    public static List<NotificationDraft> HandoverRequested(TaskHandover handover, Work work, Employee from, Employee to)
    {
        var drafts = new List<NotificationDraft>();
        if (from.ManagerId is { } managerId)
        {
            drafts.Add(ForHandover(
                managerId,
                NotificationType.HandoverRequested,
                "Yêu cầu bàn giao công việc",
                $"{from.FullName} muốn bàn giao công việc {Describe(work)} cho {to.FullName}. Hãy duyệt hoặc từ chối.",
                NotificationSeverity.Important,
                handover));
        }

        return drafts;
    }
    /// <summary>An overdue pending handover was escalated to a manager: remind the manager to resolve it.</summary>
    public static NotificationDraft HandoverOverdueReminder(
        TaskHandover handover,
        Work work,
        Employee from,
        Employee to,
        Guid escalatedManagerId)
    {
        return ForHandover(
            escalatedManagerId,
            NotificationType.HandoverRequested,
            "Yêu cầu bàn giao quá hạn xử lý",
            ClampBody($"Yêu cầu bàn giao công việc {Describe(work)} từ {from.FullName} sang {to.FullName} đã quá hạn SLA và cần bạn xem xét xử lý."),
            NotificationSeverity.Important,
            handover);
    }

    /// <summary>A handover was settled: whoever did not make the decision hears the outcome.</summary>
    public static List<NotificationDraft> HandoverDecided(TaskHandover handover, Work work, Employee from, Employee to, Guid deciderId)
    {
        var drafts = new List<NotificationDraft>();
        var accepted = handover.Status == HandoverStatus.Accepted;
        var details = $"{Describe(work)} từ {from.FullName} sang {to.FullName}";

        if (from.Id != deciderId)
        {
            drafts.Add(accepted
                ? ForHandover(from.Id, NotificationType.HandoverAccepted, "Yêu cầu bàn giao đã được chấp nhận", $"Công việc {details} đã được chuyển.", NotificationSeverity.Normal, handover)
                : ForHandover(from.Id, NotificationType.HandoverRejected, "Yêu cầu bàn giao bị từ chối", $"Yêu cầu bàn giao công việc {details} đã bị từ chối.", NotificationSeverity.Normal, handover));
        }

        // The recipient never saw the request, so they only hear about it once the work is theirs.
        if (accepted && to.Id != deciderId)
        {
            drafts.Add(ForHandover(to.Id, NotificationType.HandoverTransferred, "Bạn được giao công việc mới", $"Công việc {details} đã được chuyển cho bạn.", NotificationSeverity.Important, handover));
        }

        return drafts;
    }

    /// <summary>A work passed its deadline: the assignee is told, and so is their direct manager.</summary>
    public static List<NotificationDraft> WorkOverdue(Work work, Employee assignee, DateOnly deadline)
    {
        var due = deadline.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var drafts = new List<NotificationDraft>
        {
            ForWork(assignee.Id, "Công việc quá hạn", $"Công việc {Describe(work)} đã quá hạn (hạn {due}).", NotificationSeverity.Important, work),
        };

        if (assignee.ManagerId is { } managerId)
        {
            drafts.Add(ForWork(managerId, "Nhân viên có công việc quá hạn", $"{assignee.FullName} có công việc {Describe(work)} đã quá hạn (hạn {due}).", NotificationSeverity.Normal, work));
        }

        return drafts;
    }

    /// <summary>A manager changed the plan of a work: the assignee is told what changed and any note.</summary>
    public static NotificationDraft WorkPlanUpdated(Work work, Employee assignee, Employee manager, string summary, string? note)
    {
        var body = $"{manager.FullName} đã sửa kế hoạch công việc {Describe(work)}: {summary}.";
        if (!string.IsNullOrWhiteSpace(note))
        {
            body += $" Ghi chú: {note}";
        }

        return new NotificationDraft(
            assignee.Id,
            NotificationType.WorkPlanUpdated,
            "Kế hoạch công việc được cập nhật",
            ClampBody(body),
            NotificationSeverity.Important,
            NotificationRelatedType.Work,
            work.Id);
    }

    /// <summary>
    /// A period was locked while a submitter's result was still SUBMITTED/UNDER_REVIEW: the result was carried over
    /// to <paramref name="nextPeriod"/>, so each distinct submitter is told where their pending result now lives.
    /// No clean way exists yet to resolve "the department manager" of an arbitrary department from BLL (the only
    /// such resolution lives as a private heuristic inside DepartmentService), so only submitters are notified.
    /// </summary>
    public static List<NotificationDraft> ResultSubmissionsCarriedOver(IReadOnlyCollection<Guid> submitterEmployeeIds, EvaluationPeriod nextPeriod) =>
        submitterEmployeeIds
            .Select(employeeId => new NotificationDraft(
                employeeId,
                NotificationType.ResultCarriedOver,
                "Kết quả của bạn được chuyển sang kỳ mới",
                $"Kỳ đánh giá đã được khóa khi kết quả của bạn còn đang chờ xử lý; kết quả đã được chuyển sang kỳ {nextPeriod.Code} - {nextPeriod.Name}.",
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationPeriod,
                nextPeriod.Id))
            .ToList();

    /// <summary>A manager assigned a new work item to an employee.</summary>
    public static NotificationDraft? WorkAssigned(Work work, Employee assignee, Employee creator)
    {
        if (assignee.Id == creator.Id)
        {
            return null;
        }

        var due = work.PlannedEndDate.HasValue
            ? $" (hạn {work.PlannedEndDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)})"
            : string.Empty;
        return new NotificationDraft(
            assignee.Id,
            NotificationType.WorkAssigned,
            "Bạn được giao công việc mới",
            ClampBody($"{creator.FullName} đã giao cho bạn công việc {Describe(work)}{due}."),
            NotificationSeverity.Normal,
            NotificationRelatedType.Work,
            work.Id,
            creator.Id);
    }

    /// <summary>Batch-generated campaign works: one summary notification per participant.</summary>
    public static List<NotificationDraft> BatchWorksAssigned(
        BusinessCampaign campaign,
        IEnumerable<(Guid AssigneeId, int Count)> countsByAssignee,
        Employee creator,
        string unit = "đầu việc")
    {
        return countsByAssignee
            .Where(item => item.Count > 0 && item.AssigneeId != creator.Id)
            .Select(item => new NotificationDraft(
                item.AssigneeId,
                NotificationType.WorkAssigned,
                "Bạn được phân bổ công việc chiến dịch",
                ClampBody($"{creator.FullName} đã phân bổ {item.Count} {unit} từ chiến dịch {campaign.Code} - {campaign.Name} cho bạn."),
                NotificationSeverity.Normal,
                NotificationRelatedType.Campaign,
                campaign.Id,
                creator.Id))
            .ToList();
    }

    /// <summary>An employee submitted a work result: their direct manager(s) are notified to review it.</summary>
    public static NotificationDraft? SubmissionSubmitted(Guid submissionId, string workCode, string workTitle, int submissionNo, Employee submitter)
    {
        if (submitter.ManagerId is not { } managerId || managerId == submitter.Id)
        {
            return null;
        }

        return SubmissionSubmittedToManagers(submissionId, workCode, workTitle, submissionNo, submitter, [managerId])[0];
    }

    public static List<NotificationDraft> SubmissionSubmittedToManagers(
        Guid submissionId,
        string workCode,
        string workTitle,
        int submissionNo,
        Employee submitter,
        IEnumerable<Guid> managerIds)
    {
        return managerIds
            .Where(id => id != submitter.Id)
            .Distinct()
            .Select(managerId => new NotificationDraft(
                managerId,
                NotificationType.SubmissionSubmitted,
                "Hồ sơ kết quả chờ thẩm định",
                ClampBody($"{submitter.FullName} đã nộp kết quả phiên bản #{submissionNo} cho công việc {workCode} - {workTitle}."),
                NotificationSeverity.Normal,
                NotificationRelatedType.Submission,
                submissionId,
                submitter.Id))
            .ToList();
    }

    /// <summary>A verifier decided on a submission (APPROVED / REVISION_REQUIRED / REJECTED).</summary>
    public static NotificationDraft SubmissionDecided(
        ResultSubmission submission,
        Work work,
        Employee verifier,
        string normalizedDecision,
        string? feedback)
    {
        var (title, outcome, severity) = normalizedDecision switch
        {
            "APPROVED" => ("Kết quả công việc được phê duyệt", "đã được phê duyệt", NotificationSeverity.Normal),
            "REVISION_REQUIRED" => ("Yêu cầu bổ sung hồ sơ kết quả", "cần bổ sung / chỉnh sửa", NotificationSeverity.Important),
            _ => ("Kết quả công việc bị từ chối", "đã bị từ chối", NotificationSeverity.Important),
        };

        var body = $"Hồ sơ nộp #{submission.SubmissionNo} của công việc {Describe(work)} {outcome} bởi {verifier.FullName}.";
        if (!string.IsNullOrWhiteSpace(feedback))
        {
            body += $" Ý kiến: {feedback.Trim()}";
        }

        return new NotificationDraft(
            submission.SubmitterEmployeeId,
            NotificationType.SubmissionDecided,
            title,
            ClampBody(body),
            severity,
            NotificationRelatedType.Submission,
            submission.Id,
            verifier.Id);
    }

    /// <summary>Core Banking transaction codes on a work item failed reconciliation (NOT_MATCHED).</summary>
    public static List<NotificationDraft> TransactionMismatched(
        Work work,
        Employee assignee,
        IReadOnlyCollection<(string Code, string? Reason)> mismatched)
    {
        if (mismatched.Count == 0)
        {
            return [];
        }

        var summary = string.Join(", ", mismatched.Take(5).Select(m => $"{m.Code} ({DescribeMismatchReason(m.Reason)})"));
        var extra = mismatched.Count > 5 ? $" (+{mismatched.Count - 5} mã khác)" : string.Empty;
        var drafts = new List<NotificationDraft>
        {
            new(
                assignee.Id,
                NotificationType.TransactionMismatch,
                "Mã giao dịch đối soát không khớp",
                ClampBody($"Công việc {Describe(work)} có {mismatched.Count} mã giao dịch không khớp Core Banking: {summary}{extra}."),
                NotificationSeverity.Important,
                NotificationRelatedType.Work,
                work.Id),
        };

        if (assignee.ManagerId is { } managerId && managerId != assignee.Id)
        {
            drafts.Add(new NotificationDraft(
                managerId,
                NotificationType.TransactionMismatch,
                "Nhân viên có mã giao dịch lệch đối soát",
                ClampBody($"{assignee.FullName} có {mismatched.Count} mã giao dịch không khớp trên công việc {Describe(work)}: {summary}{extra}."),
                NotificationSeverity.Normal,
                NotificationRelatedType.Work,
                work.Id));
        }

        return drafts;
    }

    /// <summary>An Excel import finished with row errors or skipped records.</summary>
    public static NotificationDraft ImportCompletedWithErrors(
        Guid recipientEmployeeId,
        string importLabel,
        string fileName,
        int validCount,
        int errorCount,
        Guid? batchId = null)
    {
        return new NotificationDraft(
            recipientEmployeeId,
            NotificationType.ImportCompletedWithErrors,
            ClampTitle($"Import {importLabel} có {errorCount} dòng lỗi"),
            ClampBody($"Tệp '{fileName}' đã xử lý xong: {validCount} dòng hợp lệ, {errorCount} dòng lỗi/bỏ qua cần kiểm tra."),
            NotificationSeverity.Important,
            batchId.HasValue ? NotificationRelatedType.ImportBatch : null,
            batchId);
    }

    /// <summary>BR-17: a customer gave an employee 1 star; each department manager hears it, once per rating.</summary>
    public static List<NotificationDraft> ServiceRatedOneStar(
        ServiceRating rating,
        Employee employee,
        IEnumerable<Guid> deptManagerEmployeeIds)
    {
        var comment = string.IsNullOrEmpty(rating.CustomerComment) ? string.Empty : $" Nhận xét: {rating.CustomerComment}";
        return deptManagerEmployeeIds
            .Where(id => id != employee.Id)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.RatingOneStar,
                ClampTitle($"Khách hàng đánh giá 1 sao: {employee.FullName}"),
                ClampBody($"{employee.FullName} ({employee.EmployeeCode}) nhận đánh giá 1 sao cho giao dịch {rating.TransactionCode} ngày {rating.RatingDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}.{comment}"),
                NotificationSeverity.Important,
                NotificationRelatedType.ImportBatch,
                rating.ImportBatchId))
            .ToList();
    }

    /// <summary>A risk event was recorded/confirmed against an employee.</summary>
    public static List<NotificationDraft> RiskEventRecorded(
        RiskEvent riskEvent,
        Employee subject,
        Employee actor,
        decimal? penaltyPoints)
    {
        var penaltyText = penaltyPoints is > 0m
            ? $" (-{penaltyPoints.Value.ToString("0.##", CultureInfo.InvariantCulture)} điểm)"
            : string.Empty;
        var drafts = new List<NotificationDraft>();
        if (subject.Id != actor.Id)
        {
            drafts.Add(new NotificationDraft(
                subject.Id,
                NotificationType.RiskEventRecorded,
                "Sự kiện rủi ro được ghi nhận",
                ClampBody($"Sự kiện rủi ro {riskEvent.Code} ({riskEvent.Severity}){penaltyText} đã được ghi nhận: {riskEvent.Description}"),
                NotificationSeverity.Important,
                NotificationRelatedType.RiskEvent,
                riskEvent.Id,
                actor.Id));
        }

        if (subject.ManagerId is { } managerId && managerId != actor.Id && managerId != subject.Id)
        {
            drafts.Add(new NotificationDraft(
                managerId,
                NotificationType.RiskEventRecorded,
                "Nhân sự phát sinh sự kiện rủi ro",
                ClampBody($"{subject.FullName} vừa bị ghi nhận sự kiện rủi ro {riskEvent.Code} ({riskEvent.Severity}){penaltyText}."),
                NotificationSeverity.Important,
                NotificationRelatedType.RiskEvent,
                riskEvent.Id,
                actor.Id));
        }

        return drafts;
    }

    /// <summary>A confirmed risk event was reversed and its penalty removed.</summary>
    public static List<NotificationDraft> RiskEventReversed(RiskEvent riskEvent, Employee subject, Employee actor)
    {
        var drafts = new List<NotificationDraft>();
        if (subject.Id != actor.Id)
        {
            drafts.Add(new NotificationDraft(
                subject.Id,
                NotificationType.RiskEventReversed,
                "Sự kiện rủi ro đã được đảo",
                ClampBody($"Sự kiện rủi ro {riskEvent.Code} đã được {actor.FullName} gỡ điểm phạt. Lý do: {riskEvent.ReversalReason}"),
                NotificationSeverity.Normal,
                NotificationRelatedType.RiskEvent,
                riskEvent.Id,
                actor.Id));
        }

        if (subject.ManagerId is { } managerId && managerId != actor.Id && managerId != subject.Id)
        {
            drafts.Add(new NotificationDraft(
                managerId,
                NotificationType.RiskEventReversed,
                "Đã gỡ điểm phạt sự kiện rủi ro",
                ClampBody($"Sự kiện rủi ro {riskEvent.Code} của {subject.FullName} đã được đảo bởi {actor.FullName}."),
                NotificationSeverity.Normal,
                NotificationRelatedType.RiskEvent,
                riskEvent.Id,
                actor.Id));
        }

        return drafts;
    }

    /// <summary>QA raised a quality flag (directly or via a failed 5% sample without immediate rework).</summary>
    public static List<NotificationDraft> QualityFlagRaised(QualityFlag flag, Work work, Employee subject, Employee qaActor)
    {
        var drafts = new List<NotificationDraft>();
        if (subject.Id != qaActor.Id)
        {
            drafts.Add(new NotificationDraft(
                subject.Id,
                NotificationType.QualityFlagRaised,
                "Kết quả bị gắn cờ chất lượng QA",
                ClampBody($"QA ({qaActor.FullName}) đã gắn cờ chất lượng ({flag.Severity}) trên công việc {Describe(work)}: {flag.Reason}"),
                NotificationSeverity.Important,
                NotificationRelatedType.QualityFlag,
                flag.Id,
                qaActor.Id));
        }

        if (subject.ManagerId is { } managerId && managerId != qaActor.Id && managerId != subject.Id)
        {
            drafts.Add(new NotificationDraft(
                managerId,
                NotificationType.QualityFlagRaised,
                "Nhân sự có cờ chất lượng QA",
                ClampBody($"Công việc {Describe(work)} của {subject.FullName} bị QA gắn cờ chất lượng ({flag.Severity}): {flag.Reason}"),
                NotificationSeverity.Normal,
                NotificationRelatedType.QualityFlag,
                flag.Id,
                qaActor.Id));
        }

        return drafts;
    }

    /// <summary>An employee filed an appeal on a rejected result submission.</summary>
    public static NotificationDraft? AppealFiled(Appeal appeal, Work work, Employee filer)
    {
        if (filer.ManagerId is not { } managerId || managerId == filer.Id)
        {
            return null;
        }

        return new NotificationDraft(
            managerId,
            NotificationType.AppealFiled,
            "Khiếu nại kết quả mới cần xử lý",
            ClampBody($"{filer.FullName} đã gửi khiếu nại kết quả cho công việc {Describe(work)}: {appeal.Reason}"),
            NotificationSeverity.Important,
            NotificationRelatedType.Appeal,
            appeal.Id,
            filer.Id);
    }

    /// <summary>A manager/branch manager decided an appeal (ACCEPT / ADJUST / REJECT).</summary>
    public static NotificationDraft AppealDecided(Appeal appeal, Work work, Employee resolver, string decision, string? note)
    {
        var (title, outcome) = decision switch
        {
            "ACCEPT" => ("Khiếu nại kết quả được chấp nhận", "đã được chấp nhận"),
            "ADJUST" => ("Khiếu nại yêu cầu bổ sung chứng từ", "được yêu cầu bổ sung hồ sơ"),
            _ => ("Khiếu nại kết quả bị từ chối", "đã bị từ chối"),
        };

        var body = $"Khiếu nại trên công việc {Describe(work)} {outcome} bởi {resolver.FullName}.";
        if (!string.IsNullOrWhiteSpace(note))
        {
            body += $" Ghi chú: {note}";
        }

        return new NotificationDraft(
            appeal.EmployeeId,
            NotificationType.AppealDecided,
            title,
            ClampBody(body),
            NotificationSeverity.Important,
            NotificationRelatedType.Appeal,
            appeal.Id,
            resolver.Id);
    }

    /// <summary>An employee filed an appeal on their calculated period evaluation.</summary>
    public static NotificationDraft? EvaluationAppealFiled(Appeal appeal, EvaluationPeriod period, Employee filer)
    {
        if (filer.ManagerId is not { } managerId || managerId == filer.Id)
        {
            return null;
        }

        return EvaluationAppealFiledToManagers(appeal, period, filer, [managerId])[0];
    }

    public static List<NotificationDraft> EvaluationAppealFiledToManagers(
        Appeal appeal,
        EvaluationPeriod period,
        Employee filer,
        IEnumerable<Guid> managerIds)
    {
        return managerIds
            .Where(id => id != filer.Id)
            .Distinct()
            .Select(managerId => new NotificationDraft(
                managerId,
                NotificationType.AppealFiled,
                "Khiếu nại đánh giá kỳ mới cần xử lý",
                ClampBody($"{filer.FullName} đã gửi khiếu nại đánh giá kỳ {period.Code} - {period.Name}: {appeal.Reason}"),
                NotificationSeverity.Important,
                NotificationRelatedType.Appeal,
                appeal.Id,
                filer.Id))
            .ToList();
    }

    /// <summary>DM forwarded an appeal to QA or Branch Manager -> the receiving queue is notified.</summary>
    public static List<NotificationDraft> AppealForwarded(
        Appeal appeal,
        EvaluationPeriod period,
        Employee forwarder,
        Employee appellant,
        IEnumerable<Guid> recipientIds,
        bool toBranchManager,
        string? note)
    {
        var title = toBranchManager
            ? "Khiếu nại công việc được chuyển tiếp lên Giám đốc"
            : "Khiếu nại đánh giá được chuyển tiếp cho QA";
        var body = $"{forwarder.FullName} đã chuyển tiếp khiếu nại của {appellant.FullName} (kỳ {period.Code} - {period.Name}): {appeal.Reason}";
        if (!string.IsNullOrWhiteSpace(note))
        {
            body += $" Ghi chú DM: {note.Trim()}";
        }

        return recipientIds
            .Where(id => id != forwarder.Id && id != appellant.Id)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.AppealFiled,
                title,
                ClampBody(body),
                NotificationSeverity.Important,
                NotificationRelatedType.Appeal,
                appeal.Id,
                forwarder.Id))
            .ToList();
    }

    /// <summary>An evaluation appeal was returned by DM, forwarded, accepted/rejected by QA/BM, or synced to Head Office.</summary>
    public static NotificationDraft EvaluationAppealDecided(Appeal appeal, EvaluationPeriod period, Employee resolver, string decision, string? note)
    {
        var (title, outcome) = decision switch
        {
            "ACCEPT" => ("Khiếu nại đánh giá được chấp nhận", "đã được chấp nhận"),
            "RETURN" => ("Khiếu nại đánh giá được DM trả về", "được Trưởng phòng trả về"),
            "FORWARD_BM" => ("Khiếu nại đã được chuyển tiếp lên Giám đốc chi nhánh", "đã được chuyển tiếp lên Giám đốc chi nhánh"),
            "FORWARD_QA" => ("Khiếu nại đã được chuyển tiếp cho QA", "đã được chuyển tiếp cho bộ phận QA"),
            "HEAD_OFFICE_SYNCED" => ("Khiếu nại công việc đã được chấp nhận và gửi Hội sở", "đã được Giám đốc chi nhánh chấp nhận và gửi Hội sở"),
            _ => ("Khiếu nại đánh giá bị từ chối", "đã bị từ chối"),
        };

        var body = $"Khiếu nại đánh giá kỳ {period.Code} {outcome} bởi {resolver.FullName}.";
        if (!string.IsNullOrWhiteSpace(note))
        {
            body += $" Ghi chú: {note}";
        }

        return new NotificationDraft(
            appeal.EmployeeId,
            NotificationType.AppealDecided,
            title,
            ClampBody(body),
            NotificationSeverity.Important,
            NotificationRelatedType.Appeal,
            appeal.Id,
            resolver.Id);
    }

    /// <summary>DM published locked numbers for employee review &amp; appeal window.</summary>
    public static List<NotificationDraft> EvaluationNumbersPublished(
        EvaluationPeriod period,
        Employee publisher,
        IEnumerable<Guid> employeeIds,
        int appealWindowDays)
    {
        return employeeIds
            .Where(id => id != publisher.Id)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.EvaluationCalculated,
                "Đã chốt số liệu đánh giá kỳ",
                ClampBody($"{publisher.FullName} đã công bố số liệu đánh giá kỳ {period.Code} - {period.Name}. Bạn có {appealWindowDays} ngày để kiểm tra và khiếu nại nếu có sai sót."),
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationPeriod,
                period.Id,
                publisher.Id))
            .ToList();
    }

    /// <summary>Department calibration submitted to Branch Manager for executive approval.</summary>
    public static List<NotificationDraft> CalibrationSubmitted(
        Department department,
        EvaluationPeriod period,
        Employee submitter,
        IEnumerable<Guid> branchManagerEmployeeIds)
    {
        return branchManagerEmployeeIds
            .Where(id => id != submitter.Id)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.CalibrationSubmitted,
                "Bảng hiệu chuẩn phòng ban chờ phê duyệt",
                ClampBody($"{submitter.FullName} đã trình duyệt bảng hiệu chuẩn xếp hạng của {department.Name} cho kỳ {period.Code} - {period.Name}."),
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationPeriod,
                period.Id,
                submitter.Id))
            .ToList();
    }

    /// <summary>Branch Manager approved or rejected a department's calibration.</summary>
    public static List<NotificationDraft> CalibrationDecided(
        Department department,
        EvaluationPeriod period,
        Employee reviewer,
        IEnumerable<Guid> deptManagerEmployeeIds,
        bool approved,
        string? noteOrReason)
    {
        var title = approved
            ? "Xếp hạng phòng ban đã được phê duyệt"
            : "Yêu cầu hiệu chuẩn lại xếp hạng phòng ban";
        var body = approved
            ? $"{reviewer.FullName} đã phê duyệt kết quả xếp hạng của {department.Name} trong kỳ {period.Code}."
            : $"{reviewer.FullName} yêu cầu hiệu chuẩn lại bảng xếp hạng {department.Name} trong kỳ {period.Code}.";
        if (!string.IsNullOrWhiteSpace(noteOrReason))
        {
            body += $" Ý kiến: {noteOrReason.Trim()}";
        }

        return deptManagerEmployeeIds
            .Where(id => id != reviewer.Id)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.CalibrationDecided,
                title,
                ClampBody(body),
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationPeriod,
                period.Id,
                reviewer.Id))
            .ToList();
    }

    /// <summary>Evaluation period finalized &amp; locked: evaluated employees receive RESULT_PUBLISHED.</summary>
    public static List<NotificationDraft> PeriodResultsPublished(
        EvaluationPeriod period,
        Employee reviewer,
        IEnumerable<Guid> evaluatedEmployeeIds)
    {
        return evaluatedEmployeeIds
            .Where(id => id != reviewer.Id)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.ResultPublished,
                "Kết quả đánh giá kỳ đã được công bố",
                ClampBody($"Kết quả đánh giá hiệu suất kỳ {period.Code} - {period.Name} đã được phê chuẩn và công bố chính thức."),
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationPeriod,
                period.Id,
                reviewer.Id))
            .ToList();
    }

    /// <summary>Department manager completed an employee's evaluation (DRAFT -> CALCULATED) -> the employee is told to review it.</summary>
    public static List<NotificationDraft> EvaluationCalculated(
        Employee employee,
        EvaluationPeriod period,
        Employee reviewer)
    {
        if (employee.Id == reviewer.Id)
        {
            return [];
        }

        return
        [
            new NotificationDraft(
                employee.Id,
                NotificationType.EvaluationCalculated,
                "Kết quả đánh giá đã sẵn sàng",
                ClampBody($"Trưởng phòng đã hoàn tất đánh giá kỳ {period.Code} của bạn. Bạn có thể xem tại Đánh giá của tôi."),
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationPeriod,
                period.Id,
                reviewer.Id),
        ];
    }

    /// <summary>Campaign plan approved or rejected.</summary>
    public static List<NotificationDraft> CampaignDecided(
        BusinessCampaign campaign,
        Employee reviewer,
        IEnumerable<Guid> participantIds,
        bool approved,
        string? note)
    {
        var title = approved ? "Chiến dịch kinh doanh đã được phê duyệt" : "Chiến dịch kinh doanh bị từ chối";
        var body = approved
            ? $"Chiến dịch {campaign.Code} - {campaign.Name} đã được {reviewer.FullName} phê duyệt và chuyển sang triển khai."
            : $"Chiến dịch {campaign.Code} - {campaign.Name} đã bị {reviewer.FullName} từ chối.";
        if (!string.IsNullOrWhiteSpace(note))
        {
            body += $" Ghi chú: {note.Trim()}";
        }

        return participantIds
            .Where(id => id != reviewer.Id)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.CampaignDecided,
                title,
                ClampBody(body),
                approved ? NotificationSeverity.Normal : NotificationSeverity.Important,
                NotificationRelatedType.Campaign,
                campaign.Id,
                reviewer.Id))
            .ToList();
    }

    /// <summary>A campaign was completed or cancelled (CAMPAIGN_CONTRACT.md §5.7): each assignee whose open Works were cancelled is told once.</summary>
    public static List<NotificationDraft> CampaignClosed(
        BusinessCampaign campaign,
        IEnumerable<(Guid AssigneeId, int Count)> cancelledCountsByAssignee,
        bool completed,
        string? reason)
    {
        var title = completed ? "Chiến dịch đã hoàn tất" : "Chiến dịch đã bị hủy";
        var body = completed
            ? $"Chiến dịch {campaign.Code} - {campaign.Name} đã hoàn tất."
            : $"Chiến dịch {campaign.Code} - {campaign.Name} đã bị hủy.";
        if (!completed && !string.IsNullOrWhiteSpace(reason))
        {
            body += $" Lý do: {reason}";
        }

        return cancelledCountsByAssignee
            .Where(item => item.Count > 0)
            .Select(item => new NotificationDraft(
                item.AssigneeId,
                NotificationType.CampaignDecided,
                title,
                ClampBody($"{body} {item.Count} công việc của bạn trong chiến dịch đã bị hủy."),
                NotificationSeverity.Important,
                NotificationRelatedType.Campaign,
                campaign.Id))
            .ToList();
    }

    /// <summary>A RUNNING campaign's end date has passed: the owner (CreatedBy) is asked to complete or cancel it, once.</summary>
    public static NotificationDraft CampaignEndReminder(BusinessCampaign campaign)
    {
        return new NotificationDraft(
            campaign.CreatedBy!.Value,
            NotificationType.CampaignEndReminder,
            "Chiến dịch đã quá hạn kết thúc",
            ClampBody($"Chiến dịch {campaign.Code} - {campaign.Name} đã quá ngày kết thúc ({campaign.EndDate:dd/MM/yyyy}) nhưng vẫn đang chạy. Vui lòng hoàn tất hoặc hủy chiến dịch."),
            NotificationSeverity.Important,
            NotificationRelatedType.Campaign,
            campaign.Id);
    }

    /// <summary>Evaluation profile approved or rejected by Branch Manager -> System Admins hear the decision.</summary>
    public static List<NotificationDraft> EvaluationProfileDecided(
        EvaluationProfile profile,
        Guid? reviewerEmployeeId,
        IEnumerable<Guid> adminEmployeeIds,
        bool approved,
        string? reason = null)
    {
        var title = approved ? "Hồ sơ đánh giá đã được phê duyệt" : "Hồ sơ đánh giá bị từ chối";
        var body = approved
            ? $"Hồ sơ đánh giá {profile.Code} - {profile.Name} (v{profile.Version}) đã được phê duyệt và kích hoạt."
            : $"Hồ sơ đánh giá {profile.Code} - {profile.Name} (v{profile.Version}) bị từ chối: {reason}";

        return adminEmployeeIds
            .Where(id => id != reviewerEmployeeId)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.EvaluationProfileDecided,
                title,
                ClampBody(body),
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationProfile,
                profile.Id,
                reviewerEmployeeId))
            .ToList();
    }

    /// <summary>One summary notification to Branch Managers when an Admin batch-submits KPIs for approval.</summary>
    public static List<NotificationDraft> KpisBatchSubmitted(
        IReadOnlyList<KpiDefinition> submitted,
        Guid senderEmployeeId,
        IEnumerable<Guid> branchManagerEmployeeIds)
    {
        var count = submitted.Count;
        var title = count == 1
            ? "Có KPI mới chờ phê duyệt"
            : $"Có {count} KPI mới chờ phê duyệt";
        var body = count == 1
            ? $"KPI {submitted[0].Code} - {submitted[0].Name} đã được gửi chờ bạn phê duyệt."
            : $"Hệ thống có {count} KPI mới ({FormatCodePreview(submitted.Select(k => k.Code))}) đang chờ bạn phê duyệt.";
        var relatedId = count == 1 ? submitted[0].Id : (Guid?)null;

        return branchManagerEmployeeIds
            .Where(id => id != senderEmployeeId)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.KpiSubmitted,
                ClampTitle(title),
                ClampBody(body),
                NotificationSeverity.Important,
                NotificationRelatedType.Kpi,
                relatedId,
                senderEmployeeId))
            .ToList();
    }

    /// <summary>One summary notification to Branch Managers when an Admin schedules active KPIs to end after the current quarter.</summary>
    public static List<NotificationDraft> KpisBatchDeactivated(
        IReadOnlyList<KpiDefinition> deactivated,
        EvaluationPeriod effectiveToQuarter,
        string reason,
        Guid senderEmployeeId,
        IEnumerable<Guid> branchManagerEmployeeIds)
    {
        var count = deactivated.Count;
        var title = count == 1
            ? $"KPI {deactivated[0].Code} ngừng hiệu lực sau kỳ {effectiveToQuarter.Code}"
            : $"{count} KPI ngừng hiệu lực sau kỳ {effectiveToQuarter.Code}";
        var body = count == 1
            ? $"KPI {deactivated[0].Code} - {deactivated[0].Name} sẽ ngừng áp dụng từ kỳ sau (kết thúc sau {effectiveToQuarter.Code}). Lý do: {reason}"
            : $"Các KPI ({FormatCodePreview(deactivated.Select(k => k.Code))}) sẽ ngừng áp dụng từ kỳ sau (kết thúc sau {effectiveToQuarter.Code}). Lý do: {reason}";
        var relatedId = count == 1 ? deactivated[0].Id : (Guid?)null;

        return branchManagerEmployeeIds
            .Where(id => id != senderEmployeeId)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.KpiDeactivated,
                ClampTitle(title),
                ClampBody(body),
                NotificationSeverity.Important,
                NotificationRelatedType.Kpi,
                relatedId,
                senderEmployeeId))
            .ToList();
    }

    /// <summary>One summary notification to Branch Managers when an Admin batch-submits Evaluation Profiles.</summary>
    public static List<NotificationDraft> EvaluationProfilesBatchSubmitted(
        IReadOnlyList<EvaluationProfile> submitted,
        Guid? senderEmployeeId,
        IEnumerable<Guid> branchManagerEmployeeIds)
    {
        var count = submitted.Count;
        var title = count == 1
            ? "Có hồ sơ đánh giá mới chờ phê duyệt"
            : $"Có {count} hồ sơ đánh giá mới chờ phê duyệt";
        var body = count == 1
            ? $"Hồ sơ đánh giá {submitted[0].Code} - {submitted[0].Name} (v{submitted[0].Version}) đã được gửi chờ bạn phê duyệt."
            : $"Hệ thống có {count} hồ sơ đánh giá mới ({FormatCodePreview(submitted.Select(p => $"{p.Code} v{p.Version}"))}) đang chờ bạn phê duyệt.";
        var relatedId = count == 1 ? submitted[0].Id : (Guid?)null;

        return branchManagerEmployeeIds
            .Where(id => !senderEmployeeId.HasValue || id != senderEmployeeId.Value)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.EvaluationProfileSubmitted,
                ClampTitle(title),
                ClampBody(body),
                NotificationSeverity.Important,
                NotificationRelatedType.EvaluationProfile,
                relatedId,
                senderEmployeeId))
            .ToList();
    }

    private static string FormatCodePreview(IEnumerable<string> codes)
    {
        var list = codes.Take(5).ToList();
        var joined = string.Join(", ", list);
        return codes.Skip(5).Any() ? $"{joined}, …" : joined;
    }

    /// <summary>Security or unhandled runtime exception alert routed to active System Administrators.</summary>
    public static List<NotificationDraft> SystemAlertForAdmins(
        IEnumerable<Guid> adminEmployeeIds,
        string title,
        string body,
        Guid? excludeEmployeeId = null)
    {
        return adminEmployeeIds
            .Where(id => id != excludeEmployeeId)
            .Distinct()
            .Select(id => new NotificationDraft(
                id,
                NotificationType.SystemAlert,
                ClampTitle(title),
                ClampBody(body),
                NotificationSeverity.Important))
            .ToList();
    }

    private static string DescribeMismatchReason(string? reason) => reason switch
    {
        "EMPLOYEE_MISMATCH" => "sai mã nhân viên",
        "PRODUCT_MISMATCH" => "sai mã sản phẩm",
        "CUSTOMER_MISMATCH" => "sai mã CIF khách hàng",
        "TRANSACTION_BEFORE_HANDOVER" => "giao dịch trước thời điểm bàn giao",
        "REFERRER_MISMATCH" => "sai người giới thiệu",
        "METRIC_TYPE_MISMATCH" => "lệch loại chỉ số",
        "NO_IMPORT_TIMEOUT" => "quá hạn chờ dữ liệu Core Banking",
        WorkTransactionService.ReasonReviewDismissed => "quản lý đã bỏ qua giao dịch",
        _ => reason ?? "không khớp",
    };

    private static string ClampTitle(string value) => value.Length > MaxTitleLength ? value[..MaxTitleLength] : value;

    internal static string ClampBody(string value) => value.Length > MaxBodyLength ? value[..MaxBodyLength] : value;

    private static string Describe(Work work) => $"{work.Code} - {work.Title}";

    private static NotificationDraft ForHandover(Guid recipientId, NotificationType type, string title, string body, NotificationSeverity severity, TaskHandover handover)
        => new(recipientId, type, title, body, severity, NotificationRelatedType.Handover, handover.Id);

    private static NotificationDraft ForWork(Guid recipientId, string title, string body, NotificationSeverity severity, Work work)
        => new(recipientId, NotificationType.WorkOverdue, title, body, severity, NotificationRelatedType.Work, work.Id);
}
