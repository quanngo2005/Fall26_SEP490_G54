using ClosedXML.Excel;

namespace G54.BLL.Common.Export;

/// <summary>
/// Shared Excel (.xlsx) workbook and table formatting helper so every export in the system
/// shares a consistent layout, typography, color palette, formula-injection guard, and sizing.
/// </summary>
public static class ExcelExportHelper
{
    public const int HeaderRow = 3;

    public static readonly XLColor HeaderFill = XLColor.FromHtml("#1F4E78");
    public static readonly XLColor ZebraFill = XLColor.FromHtml("#F2F6FA");
    public static readonly XLColor BorderColor = XLColor.FromHtml("#BFC9D6");
    public static readonly XLColor MutedText = XLColor.FromHtml("#6B7280");

    public static readonly (string Fill, string Font) GoodTone = ("#E2F0D9", "#375623");
    public static readonly (string Fill, string Font) InfoTone = ("#DDEBF7", "#1F4E78");
    public static readonly (string Fill, string Font) WarnTone = ("#FFF2CC", "#7F6000");
    public static readonly (string Fill, string Font) BadTone = ("#FCE4D6", "#C00000");
    public static readonly (string Fill, string Font) NeutralTone = ("#EDEDED", "#404040");

    public static XLWorkbook CreateWorkbook()
    {
        var workbook = new XLWorkbook();
        workbook.Style.Font.FontName = "Segoe UI";
        workbook.Style.Font.FontSize = 10;
        return workbook;
    }

    public static void WriteTable(
        IXLWorksheet sheet,
        string title,
        string subtitle,
        string[] header,
        object?[][] rows,
        string?[]? formats = null,
        int maxColumnWidth = 48,
        bool autoFilter = false)
    {
        var lastColumn = Math.Max(header.Length, 1);
        var lastRow = HeaderRow + rows.Length;

        sheet.Cell(1, 1).Value = title;
        var titleRange = sheet.Range(1, 1, 1, lastColumn).Merge();
        titleRange.Style.Font.Bold = true;
        titleRange.Style.Font.FontSize = 14;
        titleRange.Style.Font.FontColor = HeaderFill;
        titleRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(1).Height = 28;

        sheet.Cell(2, 1).Value = subtitle;
        var subtitleRange = sheet.Range(2, 1, 2, lastColumn).Merge();
        subtitleRange.Style.Font.Italic = true;
        subtitleRange.Style.Font.FontColor = MutedText;
        subtitleRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        for (var c = 0; c < header.Length; c++)
        {
            sheet.Cell(HeaderRow, c + 1).Value = header[c];
        }

        var headerRange = sheet.Range(HeaderRow, 1, HeaderRow, lastColumn);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Font.FontColor = XLColor.White;
        headerRange.Style.Fill.BackgroundColor = HeaderFill;
        headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        headerRange.Style.Alignment.WrapText = true;
        sheet.Row(HeaderRow).Height = 32;

        for (var i = 0; i < rows.Length; i++)
        {
            var r = HeaderRow + 1 + i;
            var row = rows[i];
            for (var c = 0; c < row.Length; c++)
            {
                var cell = sheet.Cell(r, c + 1);
                cell.Value = row[c] switch
                {
                    null => Blank.Value,
                    decimal d => d,
                    int n => n,
                    long l => l,
                    double dbl => dbl,
                    DateTime dt => dt,
                    DateOnly dOnly => dOnly.ToDateTime(TimeOnly.MinValue),
                    string text => SanitizeExcelString(text),
                    var other => SanitizeExcelString(other.ToString()),
                };

                if (formats is not null && c < formats.Length && formats[c] is { } format)
                {
                    cell.Style.NumberFormat.Format = format;
                }
            }

            if (i % 2 == 1)
            {
                sheet.Range(r, 1, r, lastColumn).Style.Fill.BackgroundColor = ZebraFill;
            }
        }

        var borderedLastRow = rows.Length > 0 ? lastRow : HeaderRow;
        var body = sheet.Range(HeaderRow, 1, borderedLastRow, lastColumn);
        body.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        body.Style.Border.OutsideBorderColor = BorderColor;
        body.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        body.Style.Border.InsideBorderColor = BorderColor;

        if (rows.Length > 0)
        {
            sheet.Range(HeaderRow + 1, 1, lastRow, lastColumn).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }

        if (autoFilter)
        {
            sheet.Range(HeaderRow, 1, Math.Max(lastRow, HeaderRow + 1), lastColumn).SetAutoFilter();
        }

        sheet.SheetView.FreezeRows(HeaderRow);
        for (var c = 1; c <= lastColumn; c++)
        {
            var column = sheet.Column(c);
            column.AdjustToContents(HeaderRow, Math.Min(borderedLastRow, HeaderRow + 200));
            column.Width = Math.Clamp(column.Width + 2, 14, maxColumnWidth);
        }
    }

    public static string SanitizeExcelString(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value[0] is '=' or '+' or '-' or '@'
            ? $"'{value}"
            : value;
    }

    public static void StyleBadge(IXLCell cell, (string Fill, string Font) tone)
    {
        cell.Style.Fill.BackgroundColor = XLColor.FromHtml(tone.Fill);
        cell.Style.Font.FontColor = XLColor.FromHtml(tone.Font);
        cell.Style.Font.Bold = true;
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    public static (string Fill, string Font) TierTone(string code) => code switch
    {
        _ when code.StartsWith('A') => GoodTone,
        "B" => InfoTone,
        "C" => WarnTone,
        _ => BadTone,
    };

    public static (string Fill, string Font) AlertTone(string label) => label switch
    {
        _ when label.Contains("PIP") => BadTone,
        _ when label.Contains("KHIẾU NẠI") => WarnTone,
        _ => NeutralTone,
    };

    public static (string Fill, string Font) StaffStatusTone(string label) => label switch
    {
        "Đã chốt" => GoodTone,
        "Khiếu nại" => WarnTone,
        "PIP 30 ngày" => BadTone,
        _ => NeutralTone,
    };
}
