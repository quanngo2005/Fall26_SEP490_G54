using G54.BLL.Common.Models;
using G54.BLL.Dtos.Appeal;

namespace G54.BLL.Services;

/// <summary>Two-level, two-type post-cutoff appeals (WORK &amp; RISK_EVENT). Contract: docs/api/APPEAL_CONTRACT.md.</summary>
public interface IAppealService
{
    /// <summary>Searches the employee's works in the evaluation period with instant Core Banking &amp; CIF comparison.</summary>
    Task<IReadOnlyList<EligibleAppealWorkDto>> GetEligibleWorksAsync(
        Guid evaluationId,
        Guid userId,
        string? search = null,
        CancellationToken cancellationToken = default);

    /// <summary>Lists the employee's active risk events in the evaluation period for appeal selection.</summary>
    Task<IReadOnlyList<AppealRiskEventDto>> GetEligibleRiskEventsAsync(
        Guid evaluationId,
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>Files a WORK or RISK_EVENT appeal against a department-locked performance evaluation within the appeal window.</summary>
    Task<AppealDetailDto> CreateEvaluationAppealAsync(
        Guid evaluationId,
        Guid userId,
        CreateEvaluationAppealRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>Withdraws an appeal that is still OPEN. Only the employee who filed it may withdraw.</summary>
    Task<AppealDetailDto> WithdrawAppealAsync(Guid appealId, Guid userId, CancellationToken cancellationToken = default);

    /// <summary>DM reviews an OPEN appeal: RETURN to employee (with reason) or FORWARD to BM (WORK) / QA (RISK_EVENT).</summary>
    Task<AppealDetailDto> DmReviewAppealAsync(
        Guid appealId,
        Guid userId,
        DmReviewAppealRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>QA decides a FORWARDED_TO_QA risk-event appeal: ACCEPT (auto-reverse RiskEvent &amp; recalculate eval) or REJECT (reason + optional files).</summary>
    Task<AppealDetailDto> QaDecideAppealAsync(
        Guid appealId,
        Guid userId,
        QaDecideAppealRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>BM rejects a single FORWARDED_TO_BM work appeal with mandatory reason and optional response evidence files.</summary>
    Task<AppealDetailDto> BmRejectAppealAsync(
        Guid appealId,
        Guid userId,
        BmRejectAppealRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>BM clicks "Gửi lên Hội sở": batch-updates Core Banking for all forwarded work appeals and recalculates evaluations.</summary>
    Task<HeadOfficeSyncResultDto> SubmitWorkAppealsToHeadOfficeAsync(
        Guid userId,
        SubmitWorkAppealsToHeadOfficeRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>Lists appeals visible to the caller based on role scope (Employee / DM / BM / QA / Admin).</summary>
    Task<PagedResult<AppealListItemDto>> GetAppealsAsync(
        Guid userId,
        AppealFilterDto filter,
        CancellationToken cancellationToken = default);

    /// <summary>Returns detailed appeal information when within the caller's visibility.</summary>
    Task<AppealDetailDto> GetAppealByIdAsync(Guid appealId, Guid userId, CancellationToken cancellationToken = default);
}
