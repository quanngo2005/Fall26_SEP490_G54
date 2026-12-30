using System.Globalization;
using ClosedXML.Excel;
using G54.BLL.Common.Export;
using G54.BLL.Dtos.Reconciliation;
using G54.DAL.Entities;

namespace G54.BLL.Services;

/// <summary>The Excel export of the reconciliation list (the same rows and filters, every page).</summary>
public sealed partial class ReconciliationService
{
    private static readonly string[] ExportHeaders =
    [
        "Mã việc", "Tên công việc", "Mã nhân viên", "Nhân viên", "Vị trí", "Phòng ban", "Mã giao dịch", "Mã khách hàng (CIF)",
        "Mã người giới thiệu", "Sản phẩm", "Số tiền (VND)", "Ngày giao dịch", "Nộp lúc", "Trạng thái", "Lý do",
    ];

    private static readonly string?[] ExportFormats =
    [
        null, null, null, null, null, null, null, null,
        null, null, "#,##0", null, null, null, null,
    ];

    public async Task<ReconciliationExportDto> ExportAsync(
        Guid userId,
        ReconciliationFilterDto filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var status = ParseStatus(filter.Status);
        var scope = await ResolveScopeAsync(userId, cancellationToken);
        var filtered = await FilteredAsync(filter, scope.Departments, cancellationToken);
        var query = status is null ? filtered : filtered.Where(t => t.Status == status);
        var items = await LoadItemsAsync(query, 0, MaxExportRows, cancellationToken);

        var nowText = time.GetUtcNow().ToOffset(BusinessOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var subtitle = $"Xuất lúc {nowText} · {items.Count} dòng · Nguồn: file giao dịch Core Banking đã nhập vào hệ thống";

        var rows = items.Select(item => new object?[]
        {
            item.WorkCode,
            item.WorkTitle,
            item.EmployeeCode,
            item.EmployeeName,
            item.JobTitle ?? string.Empty,
            item.DepartmentName ?? string.Empty,
            item.TransactionCode,
            item.CustomerCif ?? string.Empty,
            item.ReferEmployeeCode ?? string.Empty,
            item.ProductCode ?? string.Empty,
            item.Amount,
            item.TransactionDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? string.Empty,
            item.SubmittedAt.ToOffset(BusinessOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            StatusLabel(item.Status),
            ReasonLabel(item.Reason),
        }).ToArray();

        using var workbook = ExcelExportHelper.CreateWorkbook();
        var sheet = workbook.Worksheets.Add("Đối soát");
        ExcelExportHelper.WriteTable(
            sheet,
            "KẾT QUẢ ĐỐI SOÁT GIAO DỊCH",
            subtitle,
            ExportHeaders,
            rows,
            ExportFormats,
            maxColumnWidth: 48,
            autoFilter: true);

        for (var r = 0; r < items.Count; r++)
        {
            var row = ExcelExportHelper.HeaderRow + 1 + r;
            var statusTone = items[r].Status switch
            {
                WorkTransactionStatus.Matched => ExcelExportHelper.GoodTone,
                WorkTransactionStatus.NotMatched => ExcelExportHelper.BadTone,
                _ => ExcelExportHelper.WarnTone,
            };
            ExcelExportHelper.StyleBadge(sheet.Cell(row, 14), statusTone);

            if (items[r].Status == WorkTransactionStatus.NotMatched)
            {
                sheet.Cell(row, 15).Style.Font.FontColor = XLColor.FromHtml("#C00000");
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var stamp = time.GetUtcNow().ToOffset(BusinessOffset).ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        return new ReconciliationExportDto(stream.ToArray(), $"doi-soat-{stamp}.xlsx");
    }

    private static string StatusLabel(string status) => status switch
    {
        WorkTransactionStatus.Matched => "Đã khớp",
        WorkTransactionStatus.NotMatched => "Không khớp",
        _ => "Chờ đối chiếu",
    };

    /// <summary>Vietnamese label of a reason code; the QA dashboard uses it too, so both screens say the same.</summary>
    internal static string ReasonLabel(string? reason) => reason switch
    {
        null or "" => string.Empty,
        "EMPLOYEE_MISMATCH" => "Sai mã nhân viên",
        "PRODUCT_MISMATCH" => "Sai sản phẩm",
        "CUSTOMER_MISMATCH" => "Sai mã CIF khách hàng",
        "REFERRER_MISMATCH" => "Sai mã người giới thiệu",
        "TRANSACTION_BEFORE_HANDOVER" => "Giao dịch trước thời điểm bàn giao",
        "METRIC_TYPE_MISMATCH" => "Loại chỉ số không phù hợp",
        NoImportedTransaction => "Chưa có trong file giao dịch",
        "KPI_TARGET_NOT_ASSIGNED" => "Nhân viên chưa được giao chỉ tiêu KPI",
        "KPI_AGGREGATION_NOT_SUPPORTED" => "KPI này chưa hỗ trợ tính từ giao dịch",
        "PERIOD_LOCKED" => "Kỳ đánh giá đã khóa",
        TransactionReviewReason.FinalEvaluation => "Đánh giá của kỳ đã chốt",
        TransactionReviewReason.WorkClosed => "Công việc đã hủy",
        WorkTransactionService.ReasonReviewDismissed => "Quản lý đã bỏ qua giao dịch",
        "REFERRER_NOT_CREDITED" => "Đã khớp, người giới thiệu chưa có chỉ tiêu KPI",
        WorkTransactionService.ReasonNoImportTimeout => "Quá hạn chờ dữ liệu Core Banking",
        _ => reason,
    };
}
