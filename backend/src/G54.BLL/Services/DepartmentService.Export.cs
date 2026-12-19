using ClosedXML.Excel;
using G54.BLL.Common.Export;
using G54.BLL.Dtos.Department;

namespace G54.BLL.Services;

/// <summary>Excel export of SCR-PRF-02 / SCR-PRF-03 (docs/api/DEPARTMENT_CONTRACT.md, overview/export).</summary>
public sealed partial class DepartmentService
{
    public async Task<DepartmentOverviewExportDto> ExportOverviewAsync(
        Guid accountId,
        Guid departmentId,
        Guid? periodId,
        string? compare = null,
        CancellationToken cancellationToken = default)
    {
        var overview = await GetOverviewAsync(accountId, departmentId, periodId, compare, cancellationToken);
        var selection = await LoadMemberRowsAsync(
            accountId,
            departmentId,
            new DepartmentMemberFilterDto { PeriodId = overview.Period?.Id, Compare = compare, Sort = "CHANGE_DESC" },
            cancellationToken);
        var members = await BuildMembersAsync(selection, 0, selection.Rows.Count, cancellationToken);

        var subtitle = BuildOverviewSubtitle(overview);
        using var workbook = ExcelExportHelper.CreateWorkbook();
        WriteKpiSheet(workbook.AddWorksheet("KPI"), overview, subtitle);
        WriteMemberSheet(workbook.AddWorksheet("Can bo"), members, subtitle);
        if (overview.ChildUnits.Count > 0)
        {
            WriteChildUnitSheet(workbook.AddWorksheet("Don vi"), overview.ChildUnits, subtitle);
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var periodCode = overview.Period?.Code ?? "na";
        return new DepartmentOverviewExportDto(
            stream.ToArray(),
            $"hieu-suat-{overview.Department.Code}-{periodCode}.xlsx");
    }

    private static string BuildOverviewSubtitle(DepartmentOverviewDto overview)
    {
        var period = overview.Period?.Name ?? "Chưa có kỳ đánh giá";
        return $"{overview.Department.Code} · {overview.Department.Name} · Kỳ: {period} · Xuất ngày {overview.GeneratedAt:dd/MM/yyyy}";
    }

    private static void WriteKpiSheet(IXLWorksheet sheet, DepartmentOverviewDto overview, string subtitle)
    {
        var rows = overview.Performance.KpiGroups
            .SelectMany(group => group.Kpis.Select(kpi => new object?[]
            {
                group.Name ?? "Khác",
                kpi.Code,
                kpi.Name,
                kpi.Unit,
                kpi.TargetValue,
                kpi.ActualValue,
                kpi.CampaignActualValue,
                kpi.AchievementPercent,
            }))
            .ToArray();
        ExcelExportHelper.WriteTable(
            sheet,
            "CHI TIẾT CHỈ TIÊU KPI",
            subtitle,
            ["Nhóm", "Mã KPI", "Chỉ tiêu", "Đơn vị", "Kế hoạch", "Thực hiện", "Từ campaign", "% hoàn thành"],
            rows,
            [null, null, null, null, "#,##0.##", "#,##0.##", "#,##0.##", "#,##0.##"]);
    }

    private static void WriteMemberSheet(IXLWorksheet sheet, List<DepartmentMemberDto> members, string subtitle)
    {
        var groupNames = members
            .SelectMany(m => m.Groups)
            .OrderBy(g => g.DisplayOrder)
            .Select(g => g.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        string[] header =
        [
            "Mã cán bộ", "Họ tên", "Vị trí", "Trạng thái", "Trạng thái đánh giá",
            .. groupNames,
            "Tổng", "Việc mở", "Quá hạn", "Chờ duyệt",
        ];
        string?[] formats =
        [
            null, null, null, null, null,
            .. groupNames.Select(_ => (string?)"#,##0.##"),
            "#,##0.##", "#,##0", "#,##0", "#,##0",
        ];
        var rows = members
            .Select(m => new object?[]
            {
                m.EmployeeCode, m.FullName, m.JobPositionTitle, m.Status, m.EvaluationStatus,
            }
            .Concat(groupNames.Select(name => (object?)m.Groups.FirstOrDefault(g => g.Name == name)?.Score))
            .Concat(new object?[]
            {
                m.PerformanceScore,
                m.OpenWorkCount, m.OverdueWorkCount, m.PendingReviewCount,
            })
            .ToArray())
            .ToArray();
        ExcelExportHelper.WriteTable(sheet, "CHI TIẾT HIỆU SUẤT CÁN BỘ", subtitle, header, rows, formats);
    }

    private static void WriteChildUnitSheet(IXLWorksheet sheet, IReadOnlyList<DepartmentChildUnitDto> units, string subtitle)
    {
        var rows = units
            .Select(u => new object?[]
            {
                u.Code, u.Name, u.EmployeeCount, u.EvaluatedEmployeeCount, u.Average,
            })
            .ToArray();
        ExcelExportHelper.WriteTable(
            sheet,
            "CHI TIẾT HIỆU SUẤT ĐƠN VỊ TRỰC THUỘC",
            subtitle,
            ["Mã", "Đơn vị", "Cán bộ", "Đã chấm", "Hiệu suất"],
            rows,
            [null, null, "#,##0", "#,##0", "#,##0.##"]);
    }
}
