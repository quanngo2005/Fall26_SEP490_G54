using System.Globalization;
using G54.BLL.Common.Export;
using G54.BLL.Dtos.Dashboard;

namespace G54.BLL.Services;

public sealed partial class MyDashboardService
{
    private static readonly string[] SalesKpiHeader =
    [
        "Mã KPI", "KPI", "Đơn vị", "Chiều", "Chỉ tiêu", "Thực đạt", "Tỷ lệ đạt (%)", "Khoảng cách đến ngưỡng", "Cần đạt/ngày",
        "Số lượt", "Trạng thái", "Tạm tính", "Chờ duyệt (hồ sơ)", "Chờ duyệt (giá trị)", "Bị trả lại (hồ sơ)",
        "Bị trả lại (giá trị)",
    ];

    private static readonly string?[] SalesKpiFormats =
    [
        null, null, null, null, "#,##0.##", "#,##0.##", "0.00", "#,##0.##", "#,##0.##", "#,##0", null, null, "#,##0",
        "#,##0.##", "#,##0", "#,##0.##",
    ];

    public async Task<MySalesExportDto> ExportSalesAsync(
        Guid accountId, Guid? periodId, CancellationToken cancellationToken = default)
    {
        // Same query as the screen, so the file and the dashboard always show the same numbers and scope.
        var dashboard = await GetSalesAsync(accountId, periodId, cancellationToken);
        var subtitle = string.Create(CultureInfo.InvariantCulture,
            $"{dashboard.Employee.FullName} · {dashboard.Employee.DepartmentName} · Kỳ {dashboard.Period.Code} · " +
            $"Dữ liệu giao dịch đến {Format(dashboard.DataDate)} · Đánh giá dịch vụ đến {Format(dashboard.QualityDate)} · " +
            $"Xuất lúc {time.GetUtcNow():yyyy-MM-dd HH:mm} UTC");

        using var workbook = ExcelExportHelper.CreateWorkbook();
        foreach (var scope in dashboard.Scopes)
        {
            var rows = scope.Kpis.Select(k => new object?[]
            {
                k.Code, k.Name, k.Unit, k.Direction, k.Target, k.Actual, k.AchievementRate, k.Gap, k.RequiredDailyPace,
                k.SampleCount, k.Status, k.IsPartial ? "Có" : "Không", k.PendingCount, k.PendingValue, k.ReturnedCount,
                k.ReturnedValue,
            }).ToArray();
            var scopeSubtitle = string.Create(CultureInfo.InvariantCulture,
                $"{subtitle} · {Format(scope.StartDate)} – {Format(scope.EndDate)} · " +
                $"Ngày làm việc {scope.ElapsedWorkingDays}/{scope.TotalWorkingDays}, " +
                $"kỳ vọng {(scope.ExpectedRate.HasValue ? scope.ExpectedRate.Value.ToString("0.##", CultureInfo.InvariantCulture) + "%" : "—")}");
            ExcelExportHelper.WriteTable(workbook.AddWorksheet(SalesScopeSheet(scope.Scope)),
                $"KPI cá nhân · {SalesScopeSheet(scope.Scope)}", scopeSubtitle, SalesKpiHeader, rows, SalesKpiFormats);
        }

        var trend = dashboard.Trend.Select(t => new object?[]
        {
            t.Code, t.StartDate, t.BusinessRate, t.BusinessRate.HasValue ? null : "Chưa có dữ liệu",
        }).ToArray();
        ExcelExportHelper.WriteTable(workbook.AddWorksheet("Xu huong"), "Xu hướng 6 tháng", subtitle,
            ["Kỳ", "Từ ngày", "Tỷ lệ kinh doanh (%)", "Ghi chú"], trend, [null, "dd/MM/yyyy", "0.00", null]);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var code = new string(dashboard.Period.Code.Where(char.IsLetterOrDigit).ToArray());
        return new MySalesExportDto(stream.ToArray(), $"dashboard-ca-nhan-{code}.xlsx");

        static string Format(DateOnly? date) =>
            date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
    }

    private static string SalesScopeSheet(string scope) => scope switch
    {
        "MONTH" => "Thang",
        "WEEK" => "Tuan",
        _ => "Ngay",
    };
}
