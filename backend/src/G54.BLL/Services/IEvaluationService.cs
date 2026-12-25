using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.EvaluationPeriod;

namespace G54.BLL.Services;

public interface IEvaluationService
{
    Task<EvaluationFormDto> GetEvaluationFormAsync(
        Guid employeeId,
        Guid periodId,
        Guid currentUserId,
        Guid? comparePeriodId = null,
        CancellationToken cancellationToken = default);

    Task<EvaluationFormExportDto> ExportEvaluationFormAsync(
        Guid employeeId,
        Guid periodId,
        Guid currentUserId,
        Guid? comparePeriodId = null,
        CancellationToken cancellationToken = default);

    Task<EvaluationResultDto> SubmitEvaluationAsync(
        SubmitEvaluationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EvaluationPeriodOptionDto>> GetEvaluationPeriodsAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepartmentEmployeeEvaluationSummaryDto>> GetDepartmentEmployeesForEvaluationAsync(
        Guid periodId,
        Guid? departmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<DepartmentEvaluationDashboardDto> GetDepartmentEvaluationDashboardAsync(
        Guid? periodId,
        Guid? comparePeriodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<DepartmentEvaluationDashboardExportDto> ExportDepartmentEvaluationDashboardAsync(
        Guid? periodId,
        Guid? comparePeriodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<DepartmentEvaluationDashboardDto> GetBranchEvaluationDashboardAsync(
        Guid? periodId,
        Guid? comparePeriodId,
        Guid? departmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<DepartmentEvaluationDashboardExportDto> ExportBranchEvaluationDashboardAsync(
        Guid? periodId,
        Guid? comparePeriodId,
        Guid? departmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<CalibrationOverviewDto> GetDepartmentCalibrationAsync(
        Guid periodId,
        Guid? departmentId,
        Guid? positionId,
        Guid currentUserId,
        bool includeSubDepartments = false,
        CancellationToken cancellationToken = default);

    Task<CalibrationSubmitResultDto> SubmitDepartmentCalibrationAsync(
        SubmitCalibrationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<CalibrationSubmitResultDto> SaveBranchCalibrationAdjustmentsAsync(
        SubmitCalibrationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<RankingBoardOverviewDto> GetRankingBoardAsync(
        Guid periodId,
        Guid? departmentId,
        Guid? comparePeriodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<RankingBoardOverviewDto> SaveRankingBoardDraftAsync(
        SaveRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<RankingBoardOverviewDto> AutoAssignRankingBoardAsync(
        AutoAssignRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<RankingBoardSendResultDto> SendRankingBoardToDirectorAsync(
        SaveRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<RankingBoardExportDto> ExportRankingBoardAsync(
        Guid periodId,
        Guid? departmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<RankingCompareDto> GetRankingCompareAsync(
        Guid periodId,
        Guid employeeId1,
        Guid employeeId2,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<BranchApprovalOverviewDto> GetBranchApprovalOverviewAsync(
        Guid periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<CalibrationDecisionResultDto> RejectDepartmentCalibrationAsync(
        Guid departmentId,
        RejectCalibrationRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<DepartmentApprovalResultDto> ApproveDepartmentCalibrationAsync(
        Guid departmentId,
        ApproveDepartmentRankingRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<PreCloseCheckOverviewDto> GetPreCloseCheckAsync(
        Guid periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    /// <summary>Locks every period past its autoLockAt as the system (P5Z-01), one transaction per period; returns those locked.</summary>
    Task<IReadOnlyList<Guid>> LockDuePeriodsAsync(CancellationToken cancellationToken = default);

    /// <summary>Locks one ended period by hand before its autoLockAt, once every branch sharing it is done (contract section 5.1).</summary>
    Task<LockPeriodResultDto> LockPeriodAsync(Guid periodId, Guid currentUserId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 5D item 10: reminds branch managers, department managers and QA once per period that it locks within
    /// <c>preCloseCheckDays</c>. Returns the periods reminded.
    /// </summary>
    Task<IReadOnlyList<Guid>> SendPreCloseRemindersAsync(CancellationToken cancellationToken = default);

    Task<BulkCalculateResultDto> BulkCalculateDepartmentAsync(
        BulkCalculateRankingBoardRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<PublishDepartmentNumbersResultDto> PublishDepartmentNumbersAsync(
        PublishDepartmentNumbersRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<PublishPeriodResultDto> PublishPeriodResultsAsync(
        PublishPeriodRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<PeriodRankingRatioConfigDto> GetPeriodRankingRatioConfigAsync(
        Guid periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<PeriodRankingRatioConfigDto> UpdatePeriodRankingRatioConfigAsync(
        UpdatePeriodRankingRatioConfigRequestDto request,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<BranchEvaluationPeriodsOverviewDto> GetBranchEvaluationPeriodsOverviewAsync(
        int? year,
        string? periodType,
        string? status,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<PersonalEvaluationViewDto> GetPersonalEvaluationAsync(
        Guid? periodId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PersonalCriteriaLedgerItemDto>> GetPersonalCriteriaLedgerAsync(
        Guid periodId,
        Guid criteriaId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
