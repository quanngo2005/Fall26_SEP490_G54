using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Import.Parsing;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Common.Import.Template;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Employee;
using G54.BLL.Dtos.TransactionImport;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.BLL.Services;

public sealed class TransactionImportService(
    IUnitOfWork uow,
    TimeProvider clock,
    IExcelSheetReader reader,
    IOptions<SystemParametersOptions> parameters,
    INotifier? notifier = null) : ITransactionImportService
{
    public async Task<ImportBatchDto> ImportAsync(
        string fileName, Stream excel, Guid userId, ImportCoverageDto? coverage = null, CancellationToken ct = default)
    {
        await ImportBatchSupport.EnsureCoverageValidAsync(uow, coverage, clock.GetBusinessToday(), ct);
        var (rows, fields) = ReadRows(excel, coverage);
        var importerEmployeeId = await ImportBatchSupport.ResolveEmployeeIdAsync(uow, userId, ct);
        var employees = await LoadEmployeesAsync(rows, ct);
        var products = await LoadProductCodesAsync(ct);
        var dates = rows.Where(r => r.Date is not null).Select(r => r.Date!.Value).ToList();
        var productKpis = await LoadProductKpisAsync(dates, ct);
        var lockedPeriods = await ImportBatchSupport.LoadLockedPeriodsAsync(uow, dates, ct);
        lockedPeriods.AddRange(await LoadHardLockedPeriodsAsync(dates, ct));
        var finalPeriods = await LoadFinalPeriodsAsync(employees.Values.Select(e => e.Id).ToList(), dates, ct);

        // A concurrent import of the same codes can win the unique index between our read and our insert:
        // reload what exists and classify the rows again, once, instead of failing the whole request.
        // Overlapping codes inserted in different orders can also deadlock; the aborted import is retried the same way,
        // after a short random pause so imports aborted together do not collide again in lockstep.
        // Npgsql's execution strategy wraps a transient failure in InvalidOperationException, so match on the SQLSTATE.
        for (var attempt = 0; ; attempt++)
        {
            var existing = await LoadExistingAsync(rows, ct);
            var (batch, errors) = Build(fileName, importerEmployeeId ?? userId, coverage, rows, fields, employees, products, productKpis, lockedPeriods, finalPeriods, existing);
            await uow.ImportBatches.AddAsync(batch, ct);
            try
            {
                await uow.SaveChangesAsync(ct);
                if (errors.Count > 0 && importerEmployeeId is { } recipientId && notifier is not null)
                {
                    await notifier.TryPublishAsync(
                        [AutomaticNotifications.ImportCompletedWithErrors(recipientId, "giao dịch Core Banking", batch.FileName, batch.ImportedRows, batch.ErrorRows, batch.Id)],
                        ct);
                }

                return ImportBatchSupport.ToDto(batch, errors) with { ReviewRows = batch.Transactions.Count(t => t.ReviewStatus is not null) };
            }
            catch (Exception ex) when (attempt < 4 && (PostgresConflict.IsUniqueViolation(ex) || PostgresConflict.IsDeadlock(ex)))
            {
                ImportBatchSupport.Detach(uow, batch);
                if (PostgresConflict.IsDeadlock(ex))
                {
                    await Task.Delay(Random.Shared.Next(50, 250), ct);
                }
            }
        }
    }

    public Task<IReadOnlyList<DepartmentOptionDto>> ListDepartmentsAsync(CancellationToken ct = default) =>
        ImportBatchSupport.ListDepartmentsAsync(uow, ct);

    public Task<PagedResult<ImportBatchDto>> ListBatchesAsync(int page, int pageSize, CancellationToken ct = default) =>
        ImportBatchSupport.ListBatchesAsync(uow, ImportFileType.Transaction, page, pageSize, ct);

    public Task<ImportBatchDto> GetBatchAsync(Guid id, CancellationToken ct = default) =>
        ImportBatchSupport.GetBatchAsync(uow, ImportFileType.Transaction, id, ct);

    public Task<PagedResult<ImportRowErrorDto>> ListErrorsAsync(
        Guid batchId, int page, int pageSize, CancellationToken ct = default) =>
        ImportBatchSupport.ListErrorsAsync(uow, ImportFileType.Transaction, batchId, page, pageSize, ct);

    public async Task<PagedResult<ImportedTransactionDto>> ListTransactionsAsync(
        Guid batchId, string? employeeCode, string? productCode, int page, int pageSize, CancellationToken ct = default)
    {
        await ImportBatchSupport.EnsureBatchExistsAsync(uow, ImportFileType.Transaction, batchId, ct);
        var query = uow.ImportedTransactions.Query().Where(t => t.ImportBatchId == batchId);
        if (!string.IsNullOrWhiteSpace(employeeCode))
        {
            query = query.Where(t => t.Employee.EmployeeCode == employeeCode.Trim());
        }

        if (!string.IsNullOrWhiteSpace(productCode))
        {
            query = query.Where(t => t.ProductCode == productCode.Trim());
        }

        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(t => t.TransactionCode).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(t => new ImportedTransactionDto(
                t.Id,
                t.TransactionCode,
                t.Employee.EmployeeCode,
                t.ProductCode,
                t.TransactionDate,
                t.Amount,
                t.Denominator,
                t.ReferEmployeeCode,
                t.CustomerCode))
            .ToListAsync(ct);
        return new PagedResult<ImportedTransactionDto>(items, total, page, pageSize);
    }

    private async Task<List<(DateOnly Start, DateOnly End)>> LoadHardLockedPeriodsAsync(List<DateOnly> dates, CancellationToken ct)
    {
        if (dates.Count == 0)
        {
            return [];
        }

        var min = dates.Min();
        var max = dates.Max();
        var periods = await uow.EvaluationPeriods.Query().AsNoTracking()
            .Where(p => p.HardLockedThrough != null && p.StartDate <= max && p.EndDate >= min)
            .Select(p => new { p.StartDate, p.EndDate, Through = p.HardLockedThrough!.Value })
            .ToListAsync(ct);
        return periods.Select(p =>
        {
            var monthEnd = new DateOnly(p.Through.Year, p.Through.Month, DateTime.DaysInMonth(p.Through.Year, p.Through.Month));
            return (p.StartDate, p.EndDate < monthEnd ? p.EndDate : monthEnd);
        }).ToList();
    }

    // Employees whose evaluation is already FINAL, with the period it covers.
    private async Task<ILookup<Guid, (DateOnly Start, DateOnly End)>> LoadFinalPeriodsAsync(
        List<Guid> employeeIds, List<DateOnly> dates, CancellationToken ct)
    {
        var found = new List<(Guid EmployeeId, DateOnly Start, DateOnly End)>();
        if (dates.Count > 0)
        {
            var min = dates.Min();
            var max = dates.Max();
            foreach (var chunk in employeeIds.Chunk(ImportBatchSupport.LookupChunk))
            {
                var rows = await uow.Repository<PerformanceEvaluation>().Query().AsNoTracking()
                    .Where(e => chunk.Contains(e.EmployeeId) && e.Status == PerformanceEvaluationStatus.Final
                        && e.EvaluationPeriod.StartDate <= max && e.EvaluationPeriod.EndDate >= min)
                    .Select(e => new { e.EmployeeId, e.EvaluationPeriod.StartDate, e.EvaluationPeriod.EndDate })
                    .ToListAsync(ct);
                found.AddRange(rows.Select(r => (r.EmployeeId, r.StartDate, r.EndDate)));
            }
        }

        return found.ToLookup(f => f.EmployeeId, f => (f.Start, f.End));
    }

    // Row order: required/format/employee/product/refer, then duplicates (BR-08). A new row of a locked period (BR-29) or a
    // FINAL evaluation is kept for the review queue instead of being refused (WORK_LIFECYCLE_CONTRACT.md §4).
    private (ImportBatch Batch, List<ImportRowErrorDto> Errors) Build(
        string fileName,
        Guid userId,
        ImportCoverageDto? coverage,
        List<Row> rows,
        FieldNames fields,
        Dictionary<string, EmployeeLookup> employees,
        HashSet<string> products,
        ILookup<string, WorkTypeKpi> productKpis,
        List<(DateOnly Start, DateOnly End)> lockedPeriods,
        ILookup<Guid, (DateOnly Start, DateOnly End)> finalPeriods,
        Dictionary<string, ImportedTransaction> existing)
    {
        var errors = new List<ImportRowErrorDto>();
        var batch = new ImportBatch
        {
            Id = Guid.NewGuid(),
            FileName = fileName.Length > 255 ? fileName[..255] : fileName,
            FileType = ImportFileType.Transaction,
            TotalRows = rows.Count,
            ImportedBy = userId,
            ImportedAt = clock.GetUtcNow(),
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = 0;
        var businessToday = clock.GetBusinessToday();
        foreach (var row in rows)
        {
            var error = Validate(row, fields, employees, products, productKpis[row.ProductCode]);

            // KPI-CALC P3D-03: a row dated after the business date is rejected on its own; the other rows still import.
            if (error is null && row.Date!.Value > businessToday)
            {
                error = (fields.TransactionDate, ErrorCodes.FutureTransactionDate,
                    $"'{fields.TransactionDate}' ({row.Date.Value:dd/MM/yyyy}) sau ngày nghiệp vụ {businessToday:dd/MM/yyyy}; dòng này không được ghi nhận.");
            }

            if (error is not null)
            {
                errors.Add(ImportBatchSupport.RowError(row.Number, error.Value.Field, error.Value.Code, error.Value.Message));
                continue;
            }

            var employee = employees[row.EmployeeCode];
            if (existing.TryGetValue(row.TransactionCode, out var current))
            {
                if (SameValues(current, row, employee.Id))
                {
                    duplicates++;
                }
                else
                {
                    errors.Add(ImportBatchSupport.RowError(
                        row.Number,
                        fields.TransactionCode,
                        ImportBatchSupport.ConflictingDuplicateCode,
                        $"Mã giao dịch '{row.TransactionCode}' đã tồn tại trên hệ thống với thông tin khác."));
                }

                continue;
            }

            if (!seen.Add(row.TransactionCode))
            {
                errors.Add(ImportBatchSupport.RowError(
                    row.Number,
                    fields.TransactionCode,
                    "DUPLICATE_IN_FILE",
                    $"Mã giao dịch '{row.TransactionCode}' bị trùng lặp trong file."));
                continue;
            }

            var reviewReason = ImportBatchSupport.IsLocked(lockedPeriods, row.Date!.Value) ? TransactionReviewReason.LockedPeriod
                : ImportBatchSupport.IsLocked(finalPeriods[employee.Id], row.Date.Value) ? TransactionReviewReason.FinalEvaluation
                : null;
            batch.Transactions.Add(new ImportedTransaction
            {
                Id = Guid.NewGuid(),
                ImportBatchId = batch.Id,
                TransactionCode = row.TransactionCode,
                CustomerCode = row.CustomerCode,
                EmployeeId = employee.Id,
                ProductCode = products.TryGetValue(row.ProductCode, out var canonicalProduct) ? canonicalProduct : row.ProductCode,
                TransactionDate = row.Date.Value,
                Amount = row.Amount!.Value,
                Denominator = row.Denominator,
                ReferEmployeeCode = row.ReferEmployeeCode is not null && employees.TryGetValue(row.ReferEmployeeCode, out var refer)
                    ? refer.Code
                    : row.ReferEmployeeCode,
                ReviewReason = reviewReason,
                ReviewStatus = reviewReason is null ? null : TransactionReviewStatus.Waiting,
            });
        }

        ImportBatchSupport.Complete(batch, batch.Transactions.Count, duplicates, errors, coverage);
        return (batch, errors);
    }

    private static bool SameValues(ImportedTransaction current, Row row, Guid employeeId) =>
        current.EmployeeId == employeeId
        && string.Equals(current.ProductCode, row.ProductCode, StringComparison.OrdinalIgnoreCase)
        && string.Equals(current.CustomerCode, row.CustomerCode, StringComparison.OrdinalIgnoreCase)
        && current.TransactionDate == row.Date
        && current.Amount == row.Amount
        && current.Denominator == row.Denominator
        && string.Equals(current.ReferEmployeeCode, row.ReferEmployeeCode, StringComparison.OrdinalIgnoreCase);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper(), using database collation rather than CLR culture.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    private async Task<Dictionary<string, EmployeeLookup>> LoadEmployeesAsync(List<Row> rows, CancellationToken ct)
    {
        var codes = rows
            .SelectMany(r => new[] { r.EmployeeCode, r.ReferEmployeeCode })
            .Where(c => !string.IsNullOrEmpty(c))
            .Select(c => c!.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var employees = new Dictionary<string, EmployeeLookup>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in codes.Chunk(ImportBatchSupport.LookupChunk))
        {
            var upperChunk = chunk.ToList();
            var found = await uow.Employees.Query().AsNoTracking()
                .Where(e => upperChunk.Contains(e.EmployeeCode.ToUpper()))
                .Select(e => new EmployeeLookup(e.Id, e.EmployeeCode, e.Status))
                .ToListAsync(ct);
            foreach (var e in found)
            {
                employees[e.Code] = e;
            }
        }

        return employees;
    }

    private async Task<HashSet<string>> LoadProductCodesAsync(CancellationToken ct)
    {
        var productCodes = await uow.Repository<WorkType>().Query().AsNoTracking()
            .Where(w => w.ProductCode != null && w.ProductCode != string.Empty)
            .Select(w => w.ProductCode!)
            .Distinct()
            .ToListAsync(ct);
        return new HashSet<string>(productCodes, StringComparer.OrdinalIgnoreCase);
    }

    private async Task<ILookup<string, WorkTypeKpi>> LoadProductKpisAsync(List<DateOnly> dates, CancellationToken ct)
    {
        if (dates.Count == 0)
        {
            return Array.Empty<WorkTypeKpi>().ToLookup(_ => string.Empty);
        }

        var from = dates.Min();
        var to = dates.Max();
        var mappings = await uow.WorkTypeKpis.Query().AsNoTracking()
            .Include(m => m.WorkType)
            .Include(m => m.KpiDefinition)
            .Where(m => m.WorkType.ProductCode != null && m.KpiDefinition.DataSource == KpiDataSource.Transaction
                && m.EffectiveFrom <= to && (m.EffectiveTo == null || m.EffectiveTo >= from))
            .ToListAsync(ct);
        return mappings.ToLookup(m => m.WorkType.ProductCode!, StringComparer.OrdinalIgnoreCase);
    }

    // Codes in the file are already upper-cased; rows imported before that may be stored in another case.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1311:Specify a culture or use an invariant version", Justification = "Translated to PostgreSQL upper().")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Npgsql translates only the parameterless ToUpper() to SQL upper().")]
    private async Task<Dictionary<string, ImportedTransaction>> LoadExistingAsync(List<Row> rows, CancellationToken ct)
    {
        var existing = new Dictionary<string, ImportedTransaction>(StringComparer.OrdinalIgnoreCase);
        foreach (var chunk in rows.Select(r => r.TransactionCode).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(ImportBatchSupport.LookupChunk))
        {
            var found = await uow.ImportedTransactions.Query().AsNoTracking()
                .Where(t => chunk.Contains(t.TransactionCode.ToUpper()))
                .ToListAsync(ct);
            foreach (var t in found)
            {
                existing[t.TransactionCode] = t;
            }
        }

        return existing;
    }

    private static (string Field, string Code, string Message)? Validate(
        Row row,
        FieldNames fields,
        Dictionary<string, EmployeeLookup> employees,
        HashSet<string> products,
        IEnumerable<WorkTypeKpi> productKpis)
    {
        if (row.TransactionCode.Length == 0)
        {
            return Missing(fields.TransactionCode);
        }

        if (fields.HasCustomerCode && string.IsNullOrEmpty(row.CustomerCode))
        {
            return Missing(fields.CustomerCode);
        }

        if (row.EmployeeCode.Length == 0)
        {
            return Missing(fields.EmployeeCode);
        }

        if (row.ProductCode.Length == 0)
        {
            return Missing(fields.ProductCode);
        }

        if (row.RawDate.Length == 0)
        {
            return Missing(fields.TransactionDate);
        }

        if (row.RawAmount.Length == 0)
        {
            return Missing(fields.Amount);
        }

        if (row.TransactionCode.Length > 100)
        {
            return (fields.TransactionCode, "INVALID_VALUE", $"'{fields.TransactionCode}' không được vượt quá 100 ký tự.");
        }

        if (row.CustomerCode is { Length: > 50 })
        {
            return (fields.CustomerCode, "INVALID_VALUE", $"'{fields.CustomerCode}' không được vượt quá 50 ký tự.");
        }

        if (row.ProductCode.Length > 100)
        {
            return (fields.ProductCode, "INVALID_VALUE", $"'{fields.ProductCode}' không được vượt quá 100 ký tự.");
        }

        if (row.Date is null)
        {
            return (fields.TransactionDate, "INVALID_VALUE", $"'{fields.TransactionDate}' không đúng định dạng ngày (dd/MM/yyyy hoặc yyyy-MM-dd).");
        }

        // The file has no KPI or work identifier. A negative amount needs an unambiguous signed mapping.
        var kpis = productKpis.Where(m => m.EffectiveFrom <= row.Date && (m.EffectiveTo == null || m.EffectiveTo >= row.Date))
            .Select(m => m.KpiDefinition).ToArray();
        if (row.Amount is null || (row.Amount < 0m && (kpis.Length == 0 || kpis.Any(k => !VerifiedResultRecorder.AllowsSignedActual(k)))))
        {
            return (fields.Amount, "INVALID_VALUE", $"'{fields.Amount}' phải là số không âm (>= 0).");
        }

        if (row.RawDenominator.Length > 0 && row.Denominator is null or <= 0)
        {
            return (fields.Denominator, "INVALID_VALUE", $"'{fields.Denominator}' phải là số lớn hơn 0.");
        }

        if (row.Denominator is null && kpis.Any(k => k.AggregationType == KpiAggregationType.Ratio))
        {
            return (fields.Denominator, "INVALID_VALUE", $"'{fields.Denominator}' phải là số lớn hơn 0.");
        }

        if (row.Denominator.HasValue && kpis.Any(k => k.AggregationType is not (KpiAggregationType.Ratio or KpiAggregationType.Avg)))
        {
            return (fields.Denominator, "INVALID_VALUE", "Chỉ KPI dạng tỷ lệ (RATIO) hoặc trung bình (AVG) được nhập mẫu số.");
        }

        if (row.ReferEmployeeCode is { Length: > 50 })
        {
            return (fields.ReferEmployeeCode, "INVALID_VALUE", $"'{fields.ReferEmployeeCode}' không được vượt quá 50 ký tự.");
        }

        if (!employees.TryGetValue(row.EmployeeCode, out var employee))
        {
            return (fields.EmployeeCode, "EMPLOYEE_NOT_FOUND", $"Mã nhân viên '{row.EmployeeCode}' không tồn tại.");
        }

        if (employee.Status == EmployeeStatus.Terminated)
        {
            return (fields.EmployeeCode, "EMPLOYEE_TERMINATED", $"Nhân viên '{row.EmployeeCode}' đã nghỉ việc (TERMINATED).");
        }

        if (!products.Contains(row.ProductCode))
        {
            return (fields.ProductCode, "PRODUCT_NOT_FOUND", $"Mã sản phẩm '{row.ProductCode}' không thuộc danh mục sản phẩm.");
        }

        if (row.ReferEmployeeCode is not null && !employees.ContainsKey(row.ReferEmployeeCode))
        {
            return (fields.ReferEmployeeCode, "REFER_EMPLOYEE_NOT_FOUND", $"Mã nhân viên giới thiệu '{row.ReferEmployeeCode}' không tồn tại.");
        }

        return null;

        static (string, string, string) Missing(string field) =>
            (field, "REQUIRED_FIELD_MISSING", $"'{field}' là bắt buộc nhập.");
    }

    private (List<Row> Rows, FieldNames Fields) ReadRows(Stream excel, ImportCoverageDto? coverage) => ImportBatchSupport.ReadRows(
        reader,
        excel,
        parameters.Value.ImportMaxRows,
        TransactionImportTemplateProvider.Template,
        coverage,
        (sheet, headerIndex) =>
        {
            var template = TransactionImportTemplateProvider.Template;
            var fields = new FieldNames(
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.TransactionCodeHeader, sheet.Headers, headerIndex),
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.TransactionDateHeader, sheet.Headers, headerIndex),
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.CustomerCodeHeader, sheet.Headers, headerIndex),
                ImportHeaderNormalizer.HasColumn(TransactionImportTemplateProvider.CustomerCodeHeader, headerIndex),
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.EmployeeCodeHeader, sheet.Headers, headerIndex),
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.ProductCodeHeader, sheet.Headers, headerIndex),
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.AmountHeader, sheet.Headers, headerIndex),
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.DenominatorHeader, sheet.Headers, headerIndex),
                ImportHeaderNormalizer.GetMatchedHeader(TransactionImportTemplateProvider.ReferEmployeeCodeHeader, sheet.Headers, headerIndex));

            var rows = new List<Row>(sheet.Rows.Count);
            foreach (var rawRow in sheet.Rows)
            {
                var mapped = template.MapRow(rawRow, headerIndex);
                var rawDate = mapped.TransactionDate ?? string.Empty;
                var rawAmount = mapped.Amount ?? string.Empty;
                var rawDenominator = mapped.Denominator ?? string.Empty;

                DateOnly? parsedDate = CellParsers.TryParseDate(rawDate, out var date) ? date : null;
                decimal? parsedAmount = CellParsers.TryParseAmount(rawAmount, out var amount) ? amount : null;
                decimal? parsedDenominator = CellParsers.TryParseAmount(rawDenominator, out var denominator) ? denominator : null;

                rows.Add(new Row(
                    rawRow.RowNumber,
                    WorkTransactionService.NormalizeCode(mapped.TransactionCode),
                    string.IsNullOrWhiteSpace(mapped.CustomerCode) ? null : mapped.CustomerCode,
                    mapped.EmployeeCode ?? string.Empty,
                    mapped.ProductCode ?? string.Empty,
                    rawDate,
                    rawAmount,
                    rawDenominator,
                    parsedDate,
                    parsedAmount,
                    parsedDenominator,
                    string.IsNullOrWhiteSpace(mapped.ReferEmployeeCode) ? null : mapped.ReferEmployeeCode));
            }

            return (rows, fields);
        });

    private sealed record EmployeeLookup(Guid Id, string Code, EmployeeStatus Status);

    private sealed record FieldNames(
        string TransactionCode,
        string TransactionDate,
        string CustomerCode,
        bool HasCustomerCode,
        string EmployeeCode,
        string ProductCode,
        string Amount,
        string Denominator,
        string ReferEmployeeCode);

    private sealed record Row(
        int Number,
        string TransactionCode,
        string? CustomerCode,
        string EmployeeCode,
        string ProductCode,
        string RawDate,
        string RawAmount,
        string RawDenominator,
        DateOnly? Date,
        decimal? Amount,
        decimal? Denominator,
        string? ReferEmployeeCode);
}
