using ClosedXML.Excel;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services.Import.BranchYearTarget;

/// <summary>
/// Generates the downloadable template for <c>GET /target-assignments/import/template?year[&amp;branchId]</c> (plan task
/// 1.7): same layout as the real sample file (docs/excels/KPI_Chi_nhanh_2025_chuan_hoa.xlsx) - an optional
/// branch-code cell, a quarter-ratio row, then the header row <see cref="KpiTargetSheetReader"/> looks for.
/// With a year plan the sheet is pre-filled with the plan's KPIs, plus two things the reader ignores: a trailing
/// "Trạng thái KPI" column and a second sheet "Phân bổ phòng ban" with the department numbers.
/// </summary>
public static class BranchYearTargetTemplateWriter
{
    public const string MainSheetName = "KPI Năm-Quý";
    public const string DepartmentSheetName = "Phân bổ phòng ban";

    private static readonly string[] Headers =
    [
        "Mã KPI", "Tên KPI", "Đơn vị", "Chiều", "Trọng số", null!, null!, "Q1", "Q2", "Q3", "Q4", "Tổng hợp",
    ];

    public static byte[] Write(int year) => Write(year, null, null);

    /// <summary>Template for <paramref name="year"/>, pre-filled from <paramref name="plan"/> when given.</summary>
    public static byte[] Write(int year, YearPlanDto? plan, string? branchCode)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add(MainSheetName);

        worksheet.Cell(1, 1).Value = "Mã chi nhánh:";
        worksheet.Cell(1, 1).Style.Font.Bold = true;
        if (branchCode is not null)
        {
            worksheet.Cell(1, 2).Value = branchCode;
        }

        worksheet.Cell(2, 2).Value = "Tỷ trọng phân bổ quý:";
        for (var quarter = 0; quarter < 4; quarter++)
        {
            worksheet.Cell(2, 8 + quarter).Value = 0.25;
        }

        for (var col = 0; col < Headers.Length; col++)
        {
            var header = Headers[col] switch
            {
                null => col == 5 ? $"Năm {year - 1}" : $"Năm {year}",
                var text => text,
            };
            var cell = worksheet.Cell(4, col + 1);
            cell.Value = header;
            cell.Style.Font.Bold = true;
        }

        if (plan is not null)
        {
            worksheet.Cell(4, Headers.Length + 1).Value = "Trạng thái KPI";
            worksheet.Cell(4, Headers.Length + 1).Style.Font.Bold = true;
            WriteKpiRows(worksheet, plan, year);
            WriteDepartmentSheet(workbook, plan, year, branchCode);
        }

        worksheet.Columns(1, Headers.Length + 1).AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void WriteKpiRows(IXLWorksheet worksheet, YearPlanDto plan, int year)
    {
        var row = 5;
        foreach (var kpi in plan.Kpis)
        {
            worksheet.Cell(row, 1).Value = kpi.Code;
            worksheet.Cell(row, 2).Value = kpi.Name;
            worksheet.Cell(row, 3).Value = kpi.Unit;
            worksheet.Cell(row, 4).Value = kpi.Direction;
            SetNumber(worksheet.Cell(row, 6), kpi.History.FirstOrDefault(h => h.Year == year - 1)?.Target);
            SetNumber(worksheet.Cell(row, 7), kpi.Year.Value);
            if (kpi.AggregationType == "SUM")
            {
                for (var q = 0; q < 4; q++)
                {
                    SetNumber(worksheet.Cell(row, 8 + q), kpi.Quarters[q].Value);
                }
            }

            worksheet.Cell(row, 12).Value = kpi.AggregationType;
            worksheet.Cell(row, 13).Value = kpi.Status;
            row++;
        }
    }

    private static void WriteDepartmentSheet(XLWorkbook workbook, YearPlanDto plan, int year, string? branchCode)
    {
        var sheet = workbook.Worksheets.Add(DepartmentSheetName);
        sheet.Cell(1, 1).Value = "Mã chi nhánh:";
        sheet.Cell(1, 1).Style.Font.Bold = true;
        if (branchCode is not null)
        {
            sheet.Cell(1, 2).Value = branchCode;
        }

        string[] fixedHeaders = ["Mã KPI", "Tên KPI", "Đơn vị", $"Năm {year}"];
        var headers = fixedHeaders.Concat(plan.Departments.Select(d => d.Name)).ToList();
        for (var col = 0; col < headers.Count; col++)
        {
            sheet.Cell(3, col + 1).Value = headers[col];
            sheet.Cell(3, col + 1).Style.Font.Bold = true;
        }

        var row = 4;
        foreach (var kpi in plan.Kpis.Where(k => k.AggregationType != "NO_AGGREGATION"))
        {
            sheet.Cell(row, 1).Value = kpi.Code;
            sheet.Cell(row, 2).Value = kpi.Name;
            sheet.Cell(row, 3).Value = kpi.Unit;
            SetNumber(sheet.Cell(row, 4), kpi.Year.Value);
            for (var d = 0; d < plan.Departments.Count; d++)
            {
                var cell = kpi.Departments.FirstOrDefault(c => c.DepartmentId == plan.Departments[d].Id);
                if (cell is null || !cell.Eligible)
                {
                    sheet.Cell(row, 5 + d).Value = "-";
                }
                else
                {
                    SetNumber(sheet.Cell(row, 5 + d), cell.Year.Value);
                }
            }

            row++;
        }

        sheet.Columns(1, headers.Count).AdjustToContents();
    }

    private static void SetNumber(IXLCell cell, decimal? value)
    {
        if (value is { } v)
        {
            cell.Value = v;
        }
    }
}
