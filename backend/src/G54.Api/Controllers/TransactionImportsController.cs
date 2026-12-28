using G54.Api.Authorization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Employee;
using G54.BLL.Dtos.TransactionImport;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace G54.Api.Controllers;

/// <summary>Admin import of Core Banking transactions. Contract: docs/api/TRANSACTION_IMPORT_CONTRACT.md.</summary>
[ApiController]
[Route("transaction-imports")]
[Authorize]
[HasPermission("transaction-import", "manage", PermissionScopes.All)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ApiResponse>(StatusCodes.Status403Forbidden)]
public sealed partial class TransactionImportsController(
    ITransactionImportService service,
    IWorkTransactionService workTransactions,
    IOptions<SystemParametersOptions> parameters,
    ITransactionImportTemplateProvider templateProvider,
    ILogger<TransactionImportsController> logger) : ControllerBase
{
    private const string XlsxExtension = ".xlsx";

    [HttpGet("template")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult GetTemplate() =>
        File(templateProvider.GetTemplate(), EvidenceFileValidator.ContentTypeFor(XlsxExtension), "transaction-import-template.xlsx");

    /// <summary>Active units a confirmed day can cover; the import permission is enough, `employee:read` is not needed.</summary>
    [HttpGet("departments")]
    [ProducesResponseType<ApiResponse<IReadOnlyList<DepartmentOptionDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DepartmentOptionDto>>>> ListDepartments(CancellationToken cancellationToken)
    {
        var result = await service.ListDepartmentsAsync(cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType<ApiResponse<ImportBatchDto>>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApiResponse<ImportBatchDto>>> Import(
        IFormFile? file, [FromForm] DateOnly? dataCompleteThrough, [FromForm] Guid? coveredDepartmentId, CancellationToken cancellationToken)
    {
        var maxMb = parameters.Value.ImportMaxFileMb;
        if (file is null || file.Length == 0 || file.Length > maxMb * 1024 * 1024 ||
            !file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(ApiResponse.Fail(
                ErrorCodes.ImportInvalidFile,
                $"File must be a non-empty .xlsx of at most {maxMb} MB.",
                traceId: HttpContext.TraceIdentifier,
                status: StatusCodes.Status400BadRequest));
        }

        if (dataCompleteThrough.HasValue != coveredDepartmentId.HasValue)
        {
            return BadRequest(ApiResponse.Fail(
                ErrorCodes.ValidationError,
                "dataCompleteThrough and coveredDepartmentId must be sent together.",
                traceId: HttpContext.TraceIdentifier,
                status: StatusCodes.Status400BadRequest));
        }

        var coverage = dataCompleteThrough is DateOnly through && coveredDepartmentId is Guid departmentId
            ? new ImportCoverageDto(through, departmentId)
            : null;
        await using var stream = file.OpenReadStream();
        var result = await service.ImportAsync(file.FileName, stream, User.GetRequiredUserId(), coverage, cancellationToken);
        try
        {
            result = result with { Reconcile = await workTransactions.ReconcileBatchAsync(result.Id, cancellationToken) };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The batch is already saved: report it as created with "reconcile": null. Codes left IN_REVIEW are
            // retried by the next import (WORK_TRANSACTION_CONTRACT.md).
            LogReconcileFailed(logger, ex, result.Id);
        }
        // ApiResponse.Ok fixes the envelope status at 200; keep it in step with the 201 HTTP status.
        return Created($"/transaction-imports/{result.Id}", new ApiResponse<ImportBatchDto>
        {
            Success = true,
            Status = StatusCodes.Status201Created,
            Data = result,
            Message = SuccessMessages.Created,
            TraceId = HttpContext.TraceIdentifier,
        });
    }

    [HttpGet]
    [ProducesResponseType<ApiResponse<PagedResult<ImportBatchDto>>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<ImportBatchDto>>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var result = await service.ListBatchesAsync(page, pageSize, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<ImportBatchDto>>> Get(Guid id, CancellationToken cancellationToken)
    {
        var result = await service.GetBatchAsync(id, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{id:guid}/errors")]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<PagedResult<ImportRowErrorDto>>>> ListErrors(
        Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var result = await service.ListErrorsAsync(id, page, pageSize, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [HttpGet("{id:guid}/transactions")]
    [ProducesResponseType<ApiResponse>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<PagedResult<ImportedTransactionDto>>>> ListTransactions(
        Guid id, [FromQuery] string? employeeCode, [FromQuery] string? productCode,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var result = await service.ListTransactionsAsync(id, employeeCode, productCode, page, pageSize, cancellationToken);
        return Ok(ApiResponse.Ok(result, traceId: HttpContext.TraceIdentifier));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Reconcile failed after transaction import batch {BatchId}")]
    private static partial void LogReconcileFailed(ILogger logger, Exception exception, Guid batchId);
}
