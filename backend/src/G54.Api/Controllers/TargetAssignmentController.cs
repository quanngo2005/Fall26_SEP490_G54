using G54.Api.Authorization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Dtos.TargetImport;
using G54.BLL.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace G54.Api.Controllers;

[ApiController]
[Route("target-assignments")]
[HasPermission("target", "manage", PermissionScopes.Dept)]
public sealed class TargetAssignmentController(
    ITargetImportService importService,
    ITargetSetupService setupService,
    ITargetPlanDraftService draftService,
    IOptions<SystemParametersOptions>? parameters = null) : ControllerBase
{
    private const int HardRequestLimitMb = 50;
    private const string XlsxExtension = ".xlsx";
    private int MaxFileMb => Math.Max(1, parameters?.Value.TargetImportMaxFileMb ?? 10);

    [HttpGet("import/template")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetImportTemplate([FromQuery] Guid branchId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var dictionary = await setupService.GetKpiDictionaryAsync(branchId, year, User.GetRequiredUserId(), cancellationToken);
        return File(importService.BuildTemplate(dictionary), EvidenceFileValidator.ContentTypeFor(XlsxExtension), $"Mau-nhap-chi-tieu-{year}.xlsx");
    }

    [HttpPost("import/preview")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(HardRequestLimitMb * 1024 * 1024)]
    [ProducesResponseType<ApiResponse<TargetImportPreviewDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<TargetImportPreviewDto>>> PreviewImport(
        [FromQuery] Guid branchId,
        [FromQuery] int year,
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!await IsAcceptedFileAsync(file))
        {
            return InvalidFile();
        }

        await using var stream = file!.OpenReadStream();
        var result = await importService.PreviewAsync(branchId, year, file.FileName, stream, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("import/commit")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(HardRequestLimitMb * 1024 * 1024)]
    [ProducesResponseType<ApiResponse<TargetImportCommitResultDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TargetImportCommitResultDto>>> CommitImport(
        [FromQuery] Guid branchId,
        [FromQuery] int year,
        IFormFile? file,
        [FromForm] bool removeKpisNotInFile,
        CancellationToken cancellationToken)
    {
        if (!await IsAcceptedFileAsync(file))
        {
            return InvalidFile();
        }

        await using var stream = file!.OpenReadStream();
        var result = await importService.CommitAsync(branchId, year, file.FileName, stream, removeKpisNotInFile, User.GetRequiredUserId(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, ApiResponse.Ok(result, "Import year targets succeeded.", HttpContext.TraceIdentifier));
    }

    [HttpGet("setup")]
    [ProducesResponseType<ApiResponse<TargetSetupDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<TargetSetupDto>>> GetSetup(
        [FromQuery] Guid branchId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        // Phase 2: Use TargetSetupService for full state (Phase 1 returns "IMPORT" step if no branch-year)
        var result = await setupService.GetSetupAsync(branchId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    // =========================================================================
    // Year plan: KPIs of the year, year numbers (branch + departments), quarters (contract "Year plan")
    // =========================================================================

    [HttpGet("year-plans")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<YearPlanSummaryDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<YearPlanSummaryDto>>>> ListYearPlans(
        [FromQuery] Guid branchId, CancellationToken cancellationToken)
    {
        var result = await setupService.ListYearPlansAsync(branchId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<YearPlanSummaryDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("year-plan")]
    [ProducesResponseType<ApiResponse<YearPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<YearPlanDto>>> GetYearPlan(
        [FromQuery] Guid branchId, [FromQuery] int year, [FromQuery] Guid[]? withKpis, CancellationToken cancellationToken)
    {
        var result = await setupService.GetYearPlanAsync(branchId, year, withKpis ?? [], User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("year-plan/employees")]
    [ProducesResponseType<ApiResponse<YearPlanEmployeesDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<YearPlanEmployeesDto>>> GetYearPlanEmployees(
        [FromQuery] Guid branchId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var result = await setupService.GetYearPlanEmployeesAsync(branchId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("plan-completion")]
    [ProducesResponseType<ApiResponse<PlanCompletionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<PlanCompletionDto>>> GetPlanCompletion(
        [FromQuery] Guid departmentId, [FromQuery] int year, [FromQuery] int? quarter, CancellationToken cancellationToken)
    {
        var result = await setupService.GetPlanCompletionAsync(departmentId, year, quarter, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("year-plan")]
    [ProducesResponseType<ApiResponse<YearPlanDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<YearPlanDto>>> CreateYearPlan(
        [FromBody] CreateYearPlanRequest request, CancellationToken cancellationToken)
    {
        var result = await setupService.CreateYearPlanAsync(request, User.GetRequiredUserId(), cancellationToken);
        var response = new ApiResponse<YearPlanDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            Message = SuccessMessages.GetMessage(SuccessMessages.Created),
            TraceId = HttpContext.TraceIdentifier,
        };
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpDelete("year-plan")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteYearPlan(
        [FromQuery] Guid branchId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        await setupService.DeleteYearPlanAsync(branchId, year, User.GetRequiredUserId(), cancellationToken);
        return NoContent();
    }

    [HttpPut("year-plan/kpis")]
    [ProducesResponseType<ApiResponse<YearPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<YearPlanDto>>> UpdateYearPlanKpis(
        [FromBody] UpdateYearPlanKpisRequest request, CancellationToken cancellationToken)
    {
        var result = await setupService.UpdateYearPlanKpisAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("year-plan/departments")]
    [ProducesResponseType<ApiResponse<YearPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<YearPlanDto>>> UpdateYearPlanDepartments(
        [FromBody] UpdateYearPlanDepartmentsRequest request, CancellationToken cancellationToken)
    {
        var result = await setupService.UpdateYearPlanDepartmentsAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("year-plan/cells")]
    [ProducesResponseType<ApiResponse<YearPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<YearPlanDto>>> SaveYearPlanCells(
        [FromBody] SaveYearPlanCellsRequest request, CancellationToken cancellationToken)
    {
        var result = await setupService.SaveYearPlanCellsAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("year-plan/quarters")]
    [ProducesResponseType<ApiResponse<YearPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<YearPlanDto>>> SaveYearPlanQuarters(
        [FromBody] SaveYearPlanQuartersRequest request, CancellationToken cancellationToken)
    {
        var result = await setupService.SaveYearPlanQuartersAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPut("year-plan/months")]
    [ProducesResponseType<ApiResponse<YearPlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<YearPlanDto>>> SaveYearPlanMonths(
        [FromBody] SaveYearPlanMonthsRequest request, CancellationToken cancellationToken)
    {
        var result = await setupService.SaveYearPlanMonthsAsync(request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    // =========================================================================
    // Plan drafts: saved versions of the year plan (contract "Plan drafts")
    // =========================================================================

    [HttpGet("year-plan/drafts")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<TargetPlanDraftItemDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TargetPlanDraftItemDto>>>> ListYearPlanDrafts(
        [FromQuery] Guid branchId, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var result = await draftService.ListAsync(branchId, year, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<IReadOnlyList<TargetPlanDraftItemDto>>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("year-plan/drafts/{draftId:guid}")]
    [ProducesResponseType<ApiResponse<TargetPlanDraftDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<TargetPlanDraftDto>>> GetYearPlanDraft(Guid draftId, CancellationToken cancellationToken)
    {
        var result = await draftService.GetAsync(draftId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanDraftDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("year-plan/drafts")]
    [ProducesResponseType<ApiResponse<TargetPlanDraftDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TargetPlanDraftDto>>> CreateYearPlanDraft(
        [FromBody] CreateTargetPlanDraftRequest request, CancellationToken cancellationToken)
    {
        var result = await draftService.CreateAsync(request, User.GetRequiredUserId(), cancellationToken);
        var response = new ApiResponse<TargetPlanDraftDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            Message = SuccessMessages.GetMessage(SuccessMessages.Created),
            TraceId = HttpContext.TraceIdentifier,
        };
        return StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPut("year-plan/drafts/{draftId:guid}")]
    [ProducesResponseType<ApiResponse<TargetPlanDraftDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<TargetPlanDraftDto>>> UpdateYearPlanDraft(
        Guid draftId, [FromBody] UpdateTargetPlanDraftRequest request, CancellationToken cancellationToken)
    {
        var result = await draftService.UpdateAsync(draftId, request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse<TargetPlanDraftDto>.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpDelete("year-plan/drafts/{draftId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteYearPlanDraft(Guid draftId, CancellationToken cancellationToken)
    {
        await draftService.DeleteAsync(draftId, User.GetRequiredUserId(), cancellationToken);
        return NoContent();
    }

    [HttpGet("{branchYearId:guid}/allocations")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<KpiAllocationDto>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<KpiAllocationDto>>>> GetAllAllocations(
        Guid branchYearId,
        CancellationToken cancellationToken)
    {
        var result = await setupService.GetAllAllocationsAsync(branchYearId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost("{branchYearId:guid}/publish")]
    [ProducesResponseType<ApiResponse<PublishResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<PublishResultDto>>> Publish(
        Guid branchYearId,
        CancellationToken cancellationToken)
    {
        var result = await setupService.PublishAsync(branchYearId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, "Published successfully.", HttpContext.TraceIdentifier));
    }

    // =========================================================================
    // Phase 3: Tier 3 employee allocation and publish (docs/api/TARGET_ALLOCATION_CONTRACT.md, Phase 3)
    // deptYearId already pins department + KPI + year (one dept-year row per KPI per department), so there is
    // no separate kpiId route segment here (unlike the branch-year anchor, which covers several KPI rows).
    // =========================================================================

    [HttpPost("{deptYearId:guid}/publish-employees")]
    [ProducesResponseType<ApiResponse<PublishEmployeesResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<PublishEmployeesResultDto>>> PublishEmployees(
        Guid deptYearId,
        CancellationToken cancellationToken)
    {
        var result = await setupService.PublishEmployeesAsync(deptYearId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, "Published successfully.", HttpContext.TraceIdentifier));
    }

    // =========================================================================
    // Mid-term adjustment (Target Allocation v3, D12/D13): the only way to change a published target.
    // =========================================================================

    [HttpPut("{deptYearId:guid}/employee-allocation/adjust")]
    [ProducesResponseType<ApiResponse<EmployeeAllocationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<EmployeeAllocationDto>>> AdjustEmployeeAllocation(
        Guid deptYearId,
        [FromBody] AdjustEmployeeAllocationRequest request,
        CancellationToken cancellationToken)
    {
        var result = await setupService.AdjustEmployeeAllocationAsync(deptYearId, request, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã điều chỉnh chỉ tiêu nhân viên.", HttpContext.TraceIdentifier));
    }

    [HttpPost("{branchYearId:guid}/departments/{departmentId:guid}/remind")]
    [ProducesResponseType<ApiResponse<RemindDepartmentManagerResultDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<RemindDepartmentManagerResultDto>>> RemindDepartmentManager(
        Guid branchYearId,
        Guid departmentId,
        CancellationToken cancellationToken)
    {
        var result = await setupService.RemindDepartmentManagerAsync(branchYearId, departmentId, User.GetRequiredUserId(), cancellationToken);
        return Ok(ApiResponse.Ok(result, "Đã gửi nhắc nhở.", HttpContext.TraceIdentifier));
    }

    private async Task<bool> IsAcceptedFileAsync(IFormFile? file) =>
        file is not null && file.Length > 0 && file.Length <= (long)MaxFileMb * 1024 * 1024 && await IsValidXlsxAsync(file);

    private BadRequestObjectResult InvalidFile() => BadRequest(ApiResponse.Fail(
        ErrorCodes.ValidationError,
        $"File phải là .xlsx hợp lệ, không rỗng, tối đa {MaxFileMb} MB.",
        traceId: HttpContext.TraceIdentifier,
        status: StatusCodes.Status400BadRequest));

    private static async Task<bool> IsValidXlsxAsync(IFormFile file)
    {
        if (!string.Equals(Path.GetExtension(file.FileName), XlsxExtension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var header = new byte[EvidenceFileValidator.HeaderLength];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAsync(header);
        return EvidenceFileValidator.HasValidSignature(XlsxExtension, header.AsSpan(0, read));
    }
}
