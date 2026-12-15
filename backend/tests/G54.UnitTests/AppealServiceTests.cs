using System.Text;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Appeal;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class AppealServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task EligibleWorks_DetectsCifMismatchAndNoCoreTransaction()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var service = CreateService(ctx, data.Permissions);

        var eligible = await service.GetEligibleWorksAsync(data.Evaluation.Id, data.EmployeeAccount.Id, null);

        var mismatch = Assert.Single(eligible, w => w.WorkId == data.MismatchWork.Id);
        Assert.True(mismatch.HasDiscrepancy);
        Assert.Contains(WorkDiscrepancyCodes.CustomerCifMismatch, mismatch.DiscrepancyCodes);
        Assert.NotNull(mismatch.Kpis);
        Assert.Equal(2, mismatch.Kpis!.Count);
        Assert.Equal("KPI-CASA", mismatch.Kpis[0].KpiCode);
        Assert.Equal("KPI-CASA-2", mismatch.Kpis[1].KpiCode);

        var matched = Assert.Single(eligible, w => w.WorkId == data.MatchedWork.Id);
        Assert.False(matched.HasDiscrepancy);
        Assert.Empty(matched.DiscrepancyCodes);

        var risks = await service.GetEligibleRiskEventsAsync(data.Evaluation.Id, data.EmployeeAccount.Id);
        var risk = Assert.Single(risks);
        Assert.Equal("TSK-MIS-01", risk.WorkCode);
        Assert.Equal("Mở TK khách hàng lệch CIF", risk.WorkTitle);
        Assert.NotNull(risk.Evidences);
        var riskEvidence = Assert.Single(risk.Evidences!);
        Assert.Equal("risk-proof.pdf", riskEvidence.FileName);
    }

    [Fact]
    public async Task CreateWorkAppeal_RejectsMatchedWorkAndAcceptsMismatchedWork()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var service = CreateService(ctx, data.Permissions);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.Work,
                WorkId = data.MatchedWork.Id,
                Reason = "Muốn kiểm tra lại",
            }));
        Assert.Equal(ErrorCodes.AppealInvalidState, ex.ErrorCode);

        var created = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.Work,
                WorkId = data.MismatchWork.Id,
                Reason = "CIF trên Core Banking bị lệch với chứng từ khách hàng.",
                Files = [CreateFormFile("cif-proof.pdf", "proof")],
            });

        Assert.Equal("OPEN", created.Status);
        Assert.Equal(AppealTypes.Work, created.AppealType);
        Assert.Equal(data.MismatchWork.Id, created.WorkId);
        Assert.Single(created.Evidences);
        Assert.Empty(created.ResponseEvidences);

        var eval = await ctx.PerformanceEvaluations.AsNoTracking().SingleAsync(e => e.Id == data.Evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Disputed, eval.Status);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, eval.PreDisputeStatus);
    }

    [Fact]
    public async Task CreateAppeal_AllowsBothWorkAndRiskEventInSamePeriod_BlocksDuplicateSameTarget()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var service = CreateService(ctx, data.Permissions);

        await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.Work,
                WorkId = data.MismatchWork.Id,
                Reason = "Lệch CIF trên Core Banking",
            });

        var riskAppeal = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.RiskEvent,
                RiskEventId = data.RiskEvent.Id,
                Reason = "Sự kiện rủi ro đánh dấu nhầm hồ sơ",
            });
        Assert.Equal(AppealTypes.RiskEvent, riskAppeal.AppealType);
        Assert.Equal(data.RiskEvent.Id, riskAppeal.RiskEventId);

        var dup = await Assert.ThrowsAsync<ConflictException>(() => service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.RiskEvent,
                RiskEventId = data.RiskEvent.Id,
                Reason = "Gửi trùng",
            }));
        Assert.Equal(ErrorCodes.AppealAlreadyOpen, dup.ErrorCode);
    }

    [Fact]
    public async Task CreateAppeal_RespectsNonDefaultAppealWindowDaysConfig()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        // NumbersPublishedAt was 3 days ago; with non-default AppealWindowDays = 2, appeal must expire (422).
        data.Evaluation.NumbersPublishedAt = Now.AddDays(-3);
        await ctx.SaveChangesAsync();

        var service = CreateService(ctx, data.Permissions, new SystemParametersOptions { AppealWindowDays = 2, MinReasonLength = 10 });

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.RiskEvent,
                RiskEventId = data.RiskEvent.Id,
                Reason = "Nộp quá hạn theo cấu hình non-default 2 ngày",
            }));
        Assert.Equal(ErrorCodes.AppealWindowExpired, ex.ErrorCode);
    }

    [Fact]
    public async Task DmReturn_EndsAsReturned_ReleasesDisputed_AndAllowsNewAppealWithinWindow()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var service = CreateService(ctx, data.Permissions, new SystemParametersOptions { AppealWindowDays = 5, MinReasonLength = 15 });

        var appeal = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.RiskEvent,
                RiskEventId = data.RiskEvent.Id,
                Reason = "Khiếu nại lần 1",
            });

        // Non-default MinReasonLength = 15 enforced on DM return.
        await Assert.ThrowsAsync<ValidationException>(() => service.DmReviewAppealAsync(
            appeal.Id,
            data.DmAccount.Id,
            new DmReviewAppealRequestDto { Action = DmAppealActions.Return, Note = "Ngắn quá" }));

        var returned = await service.DmReviewAppealAsync(
            appeal.Id,
            data.DmAccount.Id,
            new DmReviewAppealRequestDto { Action = DmAppealActions.Return, Note = "Thiếu biên bản đối chiếu của khách hàng, vui lòng bổ sung." });

        Assert.Equal("RETURNED", returned.Status);
        var eval = await ctx.PerformanceEvaluations.AsNoTracking().SingleAsync(e => e.Id == data.Evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, eval.Status);

        // Employee can submit a fresh appeal for the same RiskEvent within the 5-day window.
        var refiled = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.RiskEvent,
                RiskEventId = data.RiskEvent.Id,
                Reason = "Đã bổ sung đầy đủ biên bản xác nhận.",
            });
        Assert.Equal("OPEN", refiled.Status);
    }

    [Fact]
    public async Task RiskEventFullFlow_DmForwardToQa_QaAccept_AutoReversesRiskEventAndRecalculatesEvaluation()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var fakeCalc = new FakeScoreCalculator(quantitativeScore: 95m, riskPenaltyAfterReverse: 0m);
        var service = CreateService(ctx, data.Permissions, calculator: fakeCalc);

        var appeal = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.RiskEvent,
                RiskEventId = data.RiskEvent.Id,
                Reason = "Hồ sơ đã hoàn thiện đúng quy trình, không vi phạm.",
            });

        var forwarded = await service.DmReviewAppealAsync(
            appeal.Id,
            data.DmAccount.Id,
            new DmReviewAppealRequestDto { Action = DmAppealActions.Forward, Note = "Chuyển QA đối chiếu lại." });
        Assert.Equal("FORWARDED_TO_QA", forwarded.Status);

        var qaDetail = await service.GetAppealByIdAsync(appeal.Id, data.QaAccount.Id);
        Assert.True(qaDetail.CanQaDecide);
        Assert.False(qaDetail.CanBmAct);

        var accepted = await service.QaDecideAppealAsync(
            appeal.Id,
            data.QaAccount.Id,
            new QaDecideAppealRequestDto
            {
                Decision = QaAppealDecisions.Accept,
                Note = "Xác nhận nhân viên đúng, rút sự kiện rủi ro.",
            });

        Assert.Equal("ACCEPTED", accepted.Status);
        var risk = await ctx.RiskEvents.AsNoTracking().SingleAsync(r => r.Id == data.RiskEvent.Id);
        Assert.Equal(RiskEventStatus.Dismissed, risk.Status);
        Assert.NotNull(risk.ReversedAt);
        Assert.Equal(data.Qa.Id, risk.ReversedBy);
        Assert.Empty(await ctx.PerformanceContributions.Where(c => c.RiskEventId == data.RiskEvent.Id).ToListAsync());

        var eval = await ctx.PerformanceEvaluations.AsNoTracking().SingleAsync(e => e.Id == data.Evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, eval.Status);
        Assert.Equal(95m, eval.TotalScore);
    }

    [Fact]
    public async Task QaReject_SavesResponseEvidenceAndKeepsRiskEventActive()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var service = CreateService(ctx, data.Permissions);

        var appeal = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.RiskEvent,
                RiskEventId = data.RiskEvent.Id,
                Reason = "Đề nghị xem lại",
            });
        await service.DmReviewAppealAsync(appeal.Id, data.DmAccount.Id, new DmReviewAppealRequestDto { Action = DmAppealActions.Forward });

        var rejected = await service.QaDecideAppealAsync(
            appeal.Id,
            data.QaAccount.Id,
            new QaDecideAppealRequestDto
            {
                Decision = QaAppealDecisions.Reject,
                Note = "Bằng chứng không hợp lệ, giữ nguyên biên bản vi phạm.",
                Files = [CreateFormFile("qa-audit.pdf", "audit")],
            });

        Assert.Equal("REJECTED", rejected.Status);
        Assert.Single(rejected.ResponseEvidences);
        Assert.True(rejected.ResponseEvidences[0].IsResponseEvidence);
        var risk = await ctx.RiskEvents.AsNoTracking().SingleAsync(r => r.Id == data.RiskEvent.Id);
        Assert.Equal(RiskEventStatus.Confirmed, risk.Status);
    }

    [Fact]
    public async Task WorkFullFlow_DmForwardToBm_BmSubmitToHeadOffice_SyncsCoreBankingAndRecalculatesEvaluation()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var fakeCalc = new FakeScoreCalculator(quantitativeScore: 98m, riskPenaltyAfterReverse: 0m);
        var service = CreateService(ctx, data.Permissions, calculator: fakeCalc);

        var appeal = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.Work,
                WorkId = data.MismatchWork.Id,
                Reason = "Mã CIF trên Core Banking bị sai, đính kèm chứng từ.",
            });

        var forwarded = await service.DmReviewAppealAsync(
            appeal.Id,
            data.DmAccount.Id,
            new DmReviewAppealRequestDto { Action = DmAppealActions.Forward, Note = "Đề nghị BM gửi Hội sở." });
        Assert.Equal("FORWARDED_TO_BM", forwarded.Status);

        var bmDetail = await service.GetAppealByIdAsync(appeal.Id, data.BmAccount.Id);
        Assert.True(bmDetail.CanBmAct);

        var syncResult = await service.SubmitWorkAppealsToHeadOfficeAsync(
            data.BmAccount.Id,
            new SubmitWorkAppealsToHeadOfficeRequestDto
            {
                PeriodId = data.Period.Id,
                Note = "Gửi Hội sở đồng bộ dữ liệu Core Banking.",
            });

        Assert.Equal(1, syncResult.ProcessedCount);
        Assert.Contains(data.MismatchWork.Code, syncResult.UpdatedWorkCodes);
        Assert.Equal("ACCEPTED", syncResult.Appeals[0].Status);
        Assert.NotNull(syncResult.Appeals[0].SubmittedToHoAt);

        var tx = await ctx.WorkTransactions.Include(t => t.ImportedTransaction).SingleAsync(t => t.WorkId == data.MismatchWork.Id);
        Assert.Equal(WorkTransactionStatus.Matched, tx.Status);
        Assert.Null(tx.Reason);
        Assert.Equal(data.MismatchWork.CustomerCif, tx.ImportedTransaction!.CustomerCode);

        var eval = await ctx.PerformanceEvaluations.AsNoTracking().SingleAsync(e => e.Id == data.Evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, eval.Status);
        Assert.Equal(98m, eval.TotalScore);
    }

    [Fact]
    public async Task BmRejectSingleWorkAppeal_RequiresReasonAndSavesOptionalResponseEvidence()
    {
        await using var ctx = CreateContext();
        var data = await SeedScenarioAsync(ctx);
        var service = CreateService(ctx, data.Permissions);

        var appeal = await service.CreateEvaluationAppealAsync(
            data.Evaluation.Id,
            data.EmployeeAccount.Id,
            new CreateEvaluationAppealRequestDto
            {
                AppealType = AppealTypes.Work,
                WorkId = data.MismatchWork.Id,
                Reason = "CIF bị lệch",
            });
        await service.DmReviewAppealAsync(appeal.Id, data.DmAccount.Id, new DmReviewAppealRequestDto { Action = DmAppealActions.Forward });

        var rejected = await service.BmRejectAppealAsync(
            appeal.Id,
            data.BmAccount.Id,
            new BmRejectAppealRequestDto
            {
                Note = "Chứng từ khách hàng không khớp chữ ký, từ chối chuyển Hội sở.",
                Files = [CreateFormFile("bm-check.pdf", "check")],
            });

        Assert.Equal("REJECTED", rejected.Status);
        Assert.Single(rejected.ResponseEvidences);
        var eval = await ctx.PerformanceEvaluations.AsNoTracking().SingleAsync(e => e.Id == data.Evaluation.Id);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, eval.Status);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"appeal-rework-{Guid.NewGuid()}")
            .Options;
        return new AppDbContext(options);
    }

    private static AppealService CreateService(
        AppDbContext ctx,
        FakePermissionService perms,
        SystemParametersOptions? options = null,
        IPerformanceScoreCalculator? calculator = null)
        => new(
            ctx,
            perms,
            new InMemoryStorageService(),
            NullLogger<AppealService>.Instance,
            new FixedTimeProvider(Now),
            Options.Create(options ?? new SystemParametersOptions()),
            notifier: null,
            scoreCalculator: calculator);

    private static FormFile CreateFormFile(string name, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "files", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf",
        };
    }

    private static async Task<ScenarioData> SeedScenarioAsync(AppDbContext ctx)
    {
        var branch = new Department { Id = Guid.NewGuid(), Code = "CN-HN", Name = "Chi nhánh HN", LevelType = DepartmentLevelType.Branch, Status = RecordStatus.Active, UpdatedAt = Now };
        var dept = new Department { Id = Guid.NewGuid(), Code = "KHCN", Name = "Phòng KHCN", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch.Id, Status = RecordStatus.Active, UpdatedAt = Now };
        var pos = new JobPosition { Id = Guid.NewGuid(), Code = "SO", Title = "Chuyên viên QHKH", Status = RecordStatus.Active, UpdatedAt = Now };
        ctx.Departments.AddRange(branch, dept);
        ctx.JobPositions.Add(pos);

        var emp = new Employee { Id = Guid.NewGuid(), EmployeeCode = "NV003", FullName = "Nguyễn Văn A", Email = "a@g54.vn", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var dm = new Employee { Id = Guid.NewGuid(), EmployeeCode = "NV010", FullName = "Trưởng phòng", Email = "dm@g54.vn", DepartmentId = dept.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var bm = new Employee { Id = Guid.NewGuid(), EmployeeCode = "NV001", FullName = "Giám đốc CN", Email = "bm@g54.vn", DepartmentId = branch.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        var qa = new Employee { Id = Guid.NewGuid(), EmployeeCode = "NV002", FullName = "QA Kiểm soát", Email = "qa@g54.vn", DepartmentId = branch.Id, JobPositionId = pos.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        emp.ManagerId = dm.Id;
        ctx.Employees.AddRange(emp, dm, bm, qa);

        var empAcc = new Account { Id = Guid.NewGuid(), EmployeeId = emp.Id, Username = "nv003", PasswordHash = "x", UpdatedAt = Now };
        var dmAcc = new Account { Id = Guid.NewGuid(), EmployeeId = dm.Id, Username = "dm", PasswordHash = "x", UpdatedAt = Now };
        var bmAcc = new Account { Id = Guid.NewGuid(), EmployeeId = bm.Id, Username = "bm", PasswordHash = "x", UpdatedAt = Now };
        var qaAcc = new Account { Id = Guid.NewGuid(), EmployeeId = qa.Id, Username = "qa", PasswordHash = "x", UpdatedAt = Now };
        ctx.Accounts.AddRange(empAcc, dmAcc, bmAcc, qaAcc);

        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2026-11",
            Name = "Tháng 11/2026",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(2026, 11, 1),
            EndDate = new DateOnly(2026, 11, 30),
            Status = PeriodStatus.Open,
            UpdatedAt = Now,
        };
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = pos.Id,
            Code = "PROF-SO",
            Name = "Profile SO",
            Version = 1,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            Status = EvaluationProfileStatus.Active,
            UpdatedAt = Now,
        };
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = emp.Id,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = profile.Id,
            DepartmentId = dept.Id,
            Status = PerformanceEvaluationStatus.Calculated,
            TotalScore = 80m,
            NumbersPublishedAt = Now.AddDays(-1),
            CalculatedAt = Now.AddDays(-1),
            UpdatedAt = Now,
        };
        ctx.EvaluationPeriods.Add(period);
        ctx.EvaluationProfiles.Add(profile);
        ctx.PerformanceEvaluations.Add(evaluation);

        var wt = new WorkType { Id = Guid.NewGuid(), Code = "WT-CASA", Name = "Mở TK CASA", ProductCode = "CASA", Status = RecordStatus.Active, UpdatedAt = Now };
        ctx.WorkTypes.Add(wt);
        var kpiGroup = new KpiGroup { Id = Guid.NewGuid(), Code = "GRP-1", Name = "Kinh doanh", UpdatedAt = Now };
        ctx.KpiGroups.Add(kpiGroup);
        var kpi1 = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = kpiGroup.Id, Code = "KPI-CASA", Name = "Mở TK CASA mới", Unit = "tài khoản", Status = KpiStatus.Active, UpdatedAt = Now };
        var kpi2 = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = kpiGroup.Id, Code = "KPI-CASA-2", Name = "Số dư CASA bình quân", Unit = "tỷ VND", Status = KpiStatus.Active, UpdatedAt = Now };
        ctx.KpiDefinitions.AddRange(kpi1, kpi2);
        ctx.WorkTypeKpis.AddRange(
            new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = wt.Id, KpiDefinitionId = kpi1.Id, IsRequired = true, Multiplier = 1m, EffectiveFrom = new DateOnly(2026, 1, 1), UpdatedAt = Now },
            new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = wt.Id, KpiDefinitionId = kpi2.Id, IsRequired = false, Multiplier = 1.5m, EffectiveFrom = new DateOnly(2026, 1, 1), UpdatedAt = Now });

        var mismatchWork = new Work
        {
            Id = Guid.NewGuid(),
            WorkTypeId = wt.Id,
            AssigneeEmployeeId = emp.Id,
            CreatedBy = dm.Id,
            Code = "TSK-MIS-01",
            Title = "Mở TK khách hàng lệch CIF",
            CustomerName = "Trần B",
            CustomerCif = "CIF-CORRECT",
            TargetValue = 100m,
            Status = WorkStatus.Submitted,
            Priority = WorkPriority.Medium,
            AssignedAt = Now.AddDays(-10),
            UpdatedAt = Now.AddDays(-5),
        };
        var matchedWork = new Work
        {
            Id = Guid.NewGuid(),
            WorkTypeId = wt.Id,
            AssigneeEmployeeId = emp.Id,
            CreatedBy = dm.Id,
            Code = "TSK-OK-01",
            Title = "Mở TK đã khớp",
            CustomerName = "Lê C",
            CustomerCif = "CIF-OK",
            TargetValue = 50m,
            Status = WorkStatus.Verified,
            Priority = WorkPriority.Medium,
            AssignedAt = Now.AddDays(-10),
            UpdatedAt = Now.AddDays(-5),
        };
        ctx.Works.AddRange(mismatchWork, matchedWork);

        var batch = new ImportBatch { Id = Guid.NewGuid(), FileName = "core.xlsx", TotalRows = 2, ImportedRows = 2, ImportedBy = bm.Id, ImportedAt = Now.AddDays(-4) };
        ctx.ImportBatches.Add(batch);
        var impMis = new ImportedTransaction { Id = Guid.NewGuid(), ImportBatchId = batch.Id, TransactionCode = "TX-MIS-1", CustomerCode = "CIF-WRONG", EmployeeId = emp.Id, ProductCode = "CASA", TransactionDate = new DateOnly(2026, 11, 20), Amount = 100m };
        var impOk = new ImportedTransaction { Id = Guid.NewGuid(), ImportBatchId = batch.Id, TransactionCode = "TX-OK-1", CustomerCode = "CIF-OK", EmployeeId = emp.Id, ProductCode = "CASA", TransactionDate = new DateOnly(2026, 11, 20), Amount = 50m };
        ctx.ImportedTransactions.AddRange(impMis, impOk);

        ctx.WorkTransactions.AddRange(
            new WorkTransaction { Id = Guid.NewGuid(), WorkId = mismatchWork.Id, TransactionCode = "TX-MIS-1", Status = WorkTransactionStatus.NotMatched, Reason = "CUSTOMER_MISMATCH", CreatedAt = Now.AddDays(-5), UpdatedAt = Now.AddDays(-4) },
            new WorkTransaction { Id = Guid.NewGuid(), WorkId = matchedWork.Id, TransactionCode = "TX-OK-1", Status = WorkTransactionStatus.Matched, ImportedTransactionId = impOk.Id, CreatedAt = Now.AddDays(-5), UpdatedAt = Now.AddDays(-4) });

        var riskEvent = new RiskEvent
        {
            Id = Guid.NewGuid(),
            CodeNo = 1,
            Code = "RSK-0001",
            EmployeeId = emp.Id,
            RecordedBy = qa.Id,
            WorkId = mismatchWork.Id,
            EventType = "COMPLIANCE",
            Description = "Thiếu chữ ký xác nhận",
            Severity = RiskEventSeverity.High,
            PenaltyPoints = 15m,
            Status = RiskEventStatus.Confirmed,
            OccurredAt = Now.AddDays(-8),
            RecordedAt = Now.AddDays(-7),
            UpdatedAt = Now.AddDays(-7),
        };
        ctx.RiskEvents.Add(riskEvent);
        ctx.Evidences.Add(new Evidence
        {
            Id = Guid.NewGuid(),
            RiskEventId = riskEvent.Id,
            FileName = "risk-proof.pdf",
            FilePath = "/mem/risk-proof.pdf",
            MimeType = "application/pdf",
            FileSize = 1024,
            UploadedAt = Now.AddDays(-7),
            UpdatedAt = Now.AddDays(-7),
        });
        ctx.PerformanceContributions.Add(new PerformanceContribution
        {
            Id = Guid.NewGuid(),
            RiskEventId = riskEvent.Id,
            EmployeeId = emp.Id,
            EvaluationPeriodId = period.Id,
            PerformanceEvaluationId = evaluation.Id,
            ComponentScore = -15m,
            UpdatedAt = Now.AddDays(-7),
        });

        await ctx.SaveChangesAsync();

        var perms = new FakePermissionService();
        perms.Grant(dmAcc.Id, "verification", "decide", PermissionScopes.Dept);
        perms.Grant(bmAcc.Id, "verification", "decide", PermissionScopes.Branch);
        perms.Grant(qaAcc.Id, "risk_event", "reverse", PermissionScopes.All);

        return new ScenarioData(empAcc, dmAcc, bmAcc, qaAcc, qa, period, evaluation, mismatchWork, matchedWork, riskEvent, perms);
    }

    private sealed record ScenarioData(
        Account EmployeeAccount,
        Account DmAccount,
        Account BmAccount,
        Account QaAccount,
        Employee Qa,
        EvaluationPeriod Period,
        PerformanceEvaluation Evaluation,
        Work MismatchWork,
        Work MatchedWork,
        RiskEvent RiskEvent,
        FakePermissionService Permissions);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InMemoryStorageService : IStorageService
    {
        public Task<IReadOnlyList<StoredFileMetadata>> UploadEvidenceFilesAsync(IEnumerable<IFormFile> files, CancellationToken cancellationToken = default)
        {
            var stored = files.Select(f => new StoredFileMetadata(f.FileName, $"/mem/{Guid.NewGuid():N}-{f.FileName}", f.ContentType, f.Length)).ToList();
            return Task.FromResult<IReadOnlyList<StoredFileMetadata>>(stored);
        }

        public Task DeleteEvidenceFilesAsync(IEnumerable<StoredFileMetadata> files, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<Stream> OpenEvidenceReadAsync(string filePath, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream());

        public Task<string> StoreCallRecordingAsync(IFormFile file, string relativePath, CancellationToken cancellationToken = default)
            => Task.FromResult("00");

        public Task<Stream> OpenCallRecordingReadAsync(string relativePath, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream>(new MemoryStream());

        public void DeleteCallRecording(string relativePath)
        {
        }
    }

    private sealed class FakePermissionService : IPermissionService
    {
        private readonly Dictionary<Guid, List<UserPermissionDto>> _map = [];

        public void Grant(Guid accountId, string resource, string action, string scope)
        {
            if (!_map.TryGetValue(accountId, out var list))
            {
                list = [];
                _map[accountId] = list;
            }

            list.Add(new UserPermissionDto(resource, action, scope));
        }

        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<UserPermissionDto>>(_map.GetValueOrDefault(accountId) ?? []);

        public Task<bool> HasPermissionAsync(Guid accountId, string resource, string action, string requiredScope, CancellationToken cancellationToken)
            => Task.FromResult(true);

        public Task InvalidateUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeScoreCalculator(decimal quantitativeScore, decimal riskPenaltyAfterReverse) : IPerformanceScoreCalculator
    {
        public Task<IReadOnlyDictionary<Guid, PerformanceScoreResult>> CalculateAsync(
            IReadOnlyCollection<PerformanceScoreSubject> subjects,
            EvaluationPeriod period,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyDictionary<Guid, PerformanceScoreResult> dict = subjects.ToDictionary(
                s => s.EmployeeId,
                s => new PerformanceScoreResult(
                    EmployeeId: s.EmployeeId,
                    Groups: [],
                    WeightedScore: quantitativeScore,
                    RiskEvents: [],
                    RiskPenalty: riskPenaltyAfterReverse,
                    TotalScore: Math.Max(0m, quantitativeScore - riskPenaltyAfterReverse),
                    QuantitativeScore: quantitativeScore));
            return Task.FromResult(dict);
        }
    }
}
