using ClosedXML.Excel;
using G54.BLL.Dtos.TargetAllocation;

namespace G54.BLL.Services.Import.BranchYearTarget;

/// <summary>
/// The workbook of <c>GET /target-assignments/import/template</c>. Sheet 1 is filled in: a KPI code and the number assigned
/// to the branch; the name, unit, formula and the two years before are looked up in sheet 2 (every KPI of the
/// system, read only), and each row is checked while typing. <c>KpiTargetSheetReader</c> reads sheet 1.
/// Excel calculates the look-ups when it opens the file: a row's unit is only known once it was saved in Excel.
/// </summary>
public static class BranchYearTargetTemplateWriter
{
    public const string InputSheetName = "Nhập chỉ tiêu";
    public const string DictionarySheetName = "Từ điển KPI";

    private const string LowerIsBetter = "Càng thấp càng tốt";
    private const string RetiredLabel = "Ngừng dùng";
    private const int DictionaryHeaderRow = 4;
    private const int FirstDictionaryRow = DictionaryHeaderRow + 1;
    private const int InputHeaderRow = 7;
    private const int FirstInputRow = InputHeaderRow + 1;

    /// <summary>Empty rows after the listed KPIs, for codes added or pasted.</summary>
    private const int SpareRows = 20;

    private const string Navy = "#002B49";
    private const string Grey = "#475569";
    private const string Blue = "#1D4ED8";
    private const string Yellow = "#F2B705";
    private const string Red = "#BE123C";
    private const string Ink = "#0F172A";
    private const string Muted = "#64748B";
    private const string PlainHeader = "#E8EEF5";
    private const string BlueHeader = "#E0EAFF";

    public static byte[] Write(KpiDictionaryDto dictionary)
    {
        using var workbook = new XLWorkbook();
        workbook.Style.Font.FontName = "Calibri";
        workbook.Style.Font.FontSize = 11;
        var input = workbook.Worksheets.Add(InputSheetName);
        var lookup = workbook.Worksheets.Add(DictionarySheetName);
        WriteDictionary(lookup, dictionary);
        WriteInput(input, dictionary);
        foreach (var sheet in workbook.Worksheets)
        {
            sheet.ShowGridLines = false;
            sheet.Protect().AllowElement(XLSheetProtectionElements.AutoFilter | XLSheetProtectionElements.Sort | XLSheetProtectionElements.FormatColumns);
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    // ---------------------------------------------------------------- dictionary

    private static void WriteDictionary(IXLWorksheet sheet, KpiDictionaryDto dictionary)
    {
        Title(sheet, "Từ điển KPI");
        sheet.Cell(2, 1).Value = "Toàn bộ KPI trong hệ thống, chỉ để tra cứu.";
        sheet.Cell(2, 1).Style.Font.FontColor = XLColor.FromHtml(Muted);
        sheet.TabColor = XLColor.FromHtml(Navy);

        Band(sheet, DictionaryHeaderRow - 1, 1, 9, "Định nghĩa KPI", Navy);
        Band(sheet, DictionaryHeaderRow - 1, 10, 11, $"Năm {dictionary.Year - 2}", Grey);
        Band(sheet, DictionaryHeaderRow - 1, 12, 13, $"Năm {dictionary.Year - 1}", Blue);
        string[] headers =
        [
            "Mã KPI", "Tên KPI", "Nhóm", "Đơn vị", "Công thức tính", "Khi chia cho phòng", "Chiều", "Định nghĩa", "Trạng thái",
            "Chỉ tiêu", "Thực đạt", "Chỉ tiêu", "Thực đạt",
        ];
        for (var i = 0; i < headers.Length; i++)
        {
            Header(sheet.Cell(DictionaryHeaderRow, i + 1), headers[i], i < 11 ? PlainHeader : BlueHeader, Ink);
        }

        var row = FirstDictionaryRow;
        foreach (var kpi in dictionary.Kpis)
        {
            string[] texts =
            [
                kpi.Code, kpi.Name, kpi.GroupName, UnitOf(kpi), kpi.Formula ?? DefaultFormula(kpi.AggregationType), DepartmentRule(kpi.AggregationType),
                DirectionLabel(kpi.Direction), kpi.Description ?? string.Empty, kpi.IsActive ? "Đang dùng" : RetiredLabel,
            ];
            for (var i = 0; i < texts.Length; i++)
            {
                sheet.Cell(row, i + 1).Value = texts[i];
            }

            for (var i = 0; i < kpi.History.Count; i++)
            {
                SetNumber(sheet.Cell(row, 10 + (i * 2)), kpi.History[i].Target, kpi);
                SetNumber(sheet.Cell(row, 11 + (i * 2)), kpi.History[i].Actual, kpi);
            }

            row++;
        }

        var last = LastDictionaryRow(dictionary);
        var body = sheet.Range(FirstDictionaryRow, 1, last, headers.Length);
        Grid(body);
        sheet.Range(FirstDictionaryRow, 1, last, 1).Style.Font.Bold = true;
        NumberFormat(sheet.Range(FirstDictionaryRow, 10, last, 13));
        sheet.Range(DictionaryHeaderRow, 1, last, headers.Length).SetAutoFilter();
        sheet.SheetView.Freeze(DictionaryHeaderRow, 2);
        Widths(sheet, 23, 38, 18, 12, 56, 30, 20, 58, 13, 13, 13, 13, 13);
    }

    // ---------------------------------------------------------------- input

    private static void WriteInput(IXLWorksheet sheet, KpiDictionaryDto dictionary)
    {
        var year = dictionary.Year;
        var active = dictionary.Kpis.Where(k => k.IsActive).ToList();
        var last = FirstInputRow + active.Count + SpareRows - 1;
        var codes = $"'{DictionarySheetName}'!$A${FirstDictionaryRow}:$A${LastDictionaryRow(dictionary)}";
        var states = $"'{DictionarySheetName}'!$I${FirstDictionaryRow}:$I${LastDictionaryRow(dictionary)}";
        var table = $"'{DictionarySheetName}'!$A${FirstDictionaryRow}:$M${LastDictionaryRow(dictionary)}";
        var typedCodes = $"$A${FirstInputRow}:$A${last}";
        var checks = $"$M${FirstInputRow}:$M${last}";

        Title(sheet, $"Chỉ tiêu được giao năm {year}");
        sheet.TabColor = XLColor.FromHtml(Yellow);
        sheet.Cell(2, 1).Value = "Mã chi nhánh:";
        sheet.Cell(2, 2).Value = dictionary.BranchCode;
        sheet.Cell(2, 2).Style.Font.Bold = true;
        sheet.Cell(3, 1).Value = "Điền cột vàng: số tổng của cả chi nhánh. KPI nào không được giao thì để trống. "
            + $"Cột So với {year - 1} lấy chỉ tiêu {year} so với thực đạt {year - 1}.";
        sheet.Range(2, 1, 3, 1).Style.Font.FontColor = XLColor.FromHtml(Muted);
        sheet.Cell(4, 1).FormulaA1 = $"\"Đã điền \"&COUNT($K${FirstInputRow}:$K${last})&\"/{active.Count}     Xem lại \"&COUNTIF({checks},\"Xem lại*\")"
            + $"&\"     Lỗi \"&COUNTIF({checks},\"Lỗi*\")&\"     Thiếu \"&SUMPRODUCT((COUNTIF({typedCodes},{codes})=0)*({states}<>\"{RetiredLabel}\"))&\" KPI\"";
        sheet.Cell(4, 1).Style.Font.Bold = true;

        Band(sheet, InputHeaderRow - 1, 1, 4, "KPI", Navy);
        Band(sheet, InputHeaderRow - 1, 5, 7, $"Năm {year - 2}", Grey);
        Band(sheet, InputHeaderRow - 1, 8, 10, $"Năm {year - 1}", Blue);
        Band(sheet, InputHeaderRow - 1, 11, 13, $"Năm {year}", Yellow, "#3B2F00");
        Header(sheet.Cell(InputHeaderRow - 1, 15), "KPI còn thiếu", Red, "#FFFFFF");
        string[] headers =
        [
            "Mã KPI", "Tên KPI", "Đơn vị", "Công thức tính", "Chỉ tiêu", "Thực đạt", "% đạt", "Chỉ tiêu", "Thực đạt", "% đạt",
            "Chỉ tiêu", $"So với {year - 1}", "Kiểm tra",
        ];
        for (var i = 0; i < headers.Length; i++)
        {
            var fill = i is 0 or 10 ? "#FFE9A3" : i < 7 ? PlainHeader : i < 10 ? BlueHeader : "#FFF6DC";
            Header(sheet.Cell(InputHeaderRow, i + 1), headers[i], fill, Ink);
        }

        Header(sheet.Cell(InputHeaderRow, 15), "Mã bị xoá khỏi danh sách", "#FFE4E6", Ink);

        for (var row = FirstInputRow; row <= last; row++)
        {
            if (row - FirstInputRow < active.Count)
            {
                var kpi = active[row - FirstInputRow];
                sheet.Cell(row, 1).Value = kpi.Code;
                SetNumber(sheet.Cell(row, 11), kpi.Target, kpi);
                sheet.Cell(row, 15).AsRange().FormulaArrayA1 =
                    $"IFERROR(INDEX({codes},SMALL(IF((COUNTIF({typedCodes},{codes})=0)*({states}<>\"{RetiredLabel}\"),ROW({codes})-{FirstDictionaryRow - 1}),{row - FirstInputRow + 1})),\"\")";
            }

            WriteFormulas(sheet, row, table, codes, typedCodes);
        }

        var body = sheet.Range(FirstInputRow, 1, last, headers.Length);
        Grid(body);
        foreach (var column in new[] { 1, 11 })
        {
            var cells = sheet.Range(FirstInputRow, column, last, column);
            cells.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFFBEB");
            cells.Style.Protection.Locked = false;
        }

        sheet.Range(FirstInputRow, 11, last, 11).Style.Font.Bold = true;
        sheet.Range(FirstInputRow, 15, last, 15).Style.Font.FontColor = XLColor.FromHtml(Red);
        NumberFormat(sheet.Range(FirstInputRow, 5, last, 6));
        NumberFormat(sheet.Range(FirstInputRow, 8, last, 9));
        NumberFormat(sheet.Range(FirstInputRow, 11, last, 11));
        sheet.Range(FirstInputRow, 7, last, 7).Style.NumberFormat.Format = "0.0%";
        sheet.Range(FirstInputRow, 10, last, 10).Style.NumberFormat.Format = "0.0%";
        sheet.Range(FirstInputRow, 12, last, 12).Style.NumberFormat.Format = "+0.0%;-0.0%;0.0%";
        Validate(sheet, last, codes);
        Highlight(sheet.Range(FirstInputRow, 13, last, 13));

        sheet.Range(InputHeaderRow, 1, last, headers.Length).SetAutoFilter();
        sheet.SheetView.Freeze(InputHeaderRow, 2);
        Widths(sheet, 23, 38, 12, 56, 12, 12, 10, 12, 12, 10, 15, 14, 31, 2, 26);
    }

    private static void WriteFormulas(IXLWorksheet sheet, int row, string table, string codes, string typedCodes)
    {
        string Look(int column) => $"VLOOKUP($A{row},{table},{column},FALSE)";
        string Shown(int column) => $"IF($A{row}=\"\",\"\",IFERROR(IF({Look(column)}=\"\",\"\",{Look(column)}),\"\"))";
        string Achieved(string target, string actual) =>
            $"IF(AND(ISNUMBER(${target}{row}),ISNUMBER(${actual}{row})),IF({Look(7)}=\"{LowerIsBetter}\","
            + $"IF(${actual}{row}<=${target}{row},1,${target}{row}/${actual}{row}),IF(${target}{row}=0,\"\",${actual}{row}/${target}{row})),\"\")";

        // name, unit, formula, then last-but-one year and last year (target, actual)
        foreach (var (column, source) in new[] { (2, 2), (3, 4), (4, 5), (5, 10), (6, 11), (8, 12), (9, 13) })
        {
            sheet.Cell(row, column).FormulaA1 = Shown(source);
        }

        sheet.Cell(row, 7).FormulaA1 = Achieved("E", "F");
        sheet.Cell(row, 10).FormulaA1 = Achieved("H", "I");
        sheet.Cell(row, 12).FormulaA1 = $"IF(AND(ISNUMBER($K{row}),ISNUMBER($I{row})),IF($I{row}=0,\"\",$K{row}/$I{row}-1),\"\")";

        var lower = $"{Look(7)}=\"{LowerIsBetter}\"";
        (string When, string Text)[] rules =
        [
            ($"COUNTIF({codes},$A{row})=0", "Lỗi: mã không có trong từ điển"),
            ($"COUNTIF({typedCodes},$A{row})>1", "Lỗi: trùng mã"),
            ($"$K{row}=\"\"", "Không giao"),
            ($"{Look(9)}=\"{RetiredLabel}\"", "Lỗi: KPI ngừng dùng"),
            ($"NOT(ISNUMBER($K{row}))", "Lỗi: phải là số"),
            ($"$K{row}<0", "Lỗi: số âm"),
            ($"AND($C{row}=\"%\",$K{row}>100)", "Lỗi: quá 100%"),
            ($"AND($C{row}=\"điểm/5\",$K{row}>5)", "Lỗi: quá 5 điểm"),
            ($"AND($K{row}=0,NOT({lower}))", "Lỗi: phải lớn hơn 0"),
            ($"$L{row}=\"\"", "Hợp lệ"),
            ($"ABS($L{row})>0.3", "Xem lại: chênh trên 30%"),
            ($"IF({lower},$L{row}>0,$L{row}<0)", "Xem lại: dễ hơn thực đạt năm trước"),
        ];
        var check = string.Concat(rules.Select(r => $"IF({r.When},\"{r.Text}\",")) + "\"Hợp lệ\"" + new string(')', rules.Length);
        sheet.Cell(row, 13).FormulaA1 = $"IF($A{row}=\"\",IF($K{row}=\"\",\"\",\"Lỗi: thiếu mã KPI\"),{check})";
    }

    private static void Validate(IXLWorksheet sheet, int last, string codes)
    {
        var code = sheet.Range(FirstInputRow, 1, last, 1).CreateDataValidation();
        code.List($"={codes}", true);
        code.ErrorTitle = "Sai mã KPI";
        code.ErrorMessage = $"Chọn mã trong danh sách, xem trang {DictionarySheetName}.";

        var number = sheet.Range(FirstInputRow, 11, last, 11).CreateDataValidation();
        number.Custom($"AND(ISNUMBER(K{FirstInputRow}),K{FirstInputRow}>=0,OR(C{FirstInputRow}<>\"%\",K{FirstInputRow}<=100),OR(C{FirstInputRow}<>\"điểm/5\",K{FirstInputRow}<=5))");
        number.ErrorTitle = "Số chưa đúng";
        number.ErrorMessage = "Nhập số không âm. KPI phần trăm từ 0 đến 100, ví dụ 98. KPI thang 5 điểm tối đa 5.";
    }

    private static void Highlight(IXLRange checks)
    {
        var first = checks.FirstCell().Address.ToString();
        var ok = checks.AddConditionalFormat().WhenIsTrue($"{first}=\"Hợp lệ\"");
        ok.Font.SetBold().Font.SetFontColor(XLColor.FromHtml("#047857"));
        checks.AddConditionalFormat().WhenIsTrue($"{first}=\"Không giao\"").Font.SetFontColor(XLColor.FromHtml("#94A3B8"));
        var look = checks.AddConditionalFormat().WhenIsTrue($"LEFT({first},7)=\"Xem lại\"");
        look.Font.SetBold().Font.SetFontColor(XLColor.FromHtml("#B45309")).Fill.SetBackgroundColor(XLColor.FromHtml("#FFF1D6"));
        var error = checks.AddConditionalFormat().WhenIsTrue($"LEFT({first},3)=\"Lỗi\"");
        error.Font.SetBold().Font.SetFontColor(XLColor.FromHtml(Red)).Fill.SetBackgroundColor(XLColor.FromHtml("#FFF1F2"));
    }

    // ---------------------------------------------------------------- texts and styles

    private static int LastDictionaryRow(KpiDictionaryDto dictionary) => FirstDictionaryRow + Math.Max(dictionary.Kpis.Count, 1) - 1;

    private static bool IsMoney(KpiDictionaryItemDto kpi) => string.Equals(kpi.Unit.Trim(), "VND", StringComparison.OrdinalIgnoreCase);

    /// <summary>Money is typed in million VND; the import converts it back.</summary>
    private static string UnitOf(KpiDictionaryItemDto kpi) => IsMoney(kpi) ? "triệu VND" : kpi.Unit;

    private static string DirectionLabel(string direction) => direction switch
    {
        "LOWER_BETTER" => LowerIsBetter,
        "ON_TARGET" => "Càng sát càng tốt",
        _ => "Càng cao càng tốt",
    };

    private static string DefaultFormula(string aggregation) => aggregation switch
    {
        "SUM" => "Cộng dồn các kỳ trong năm",
        "AVG" => "Trung bình các kỳ trong năm",
        "RATIO" => "Tổng tử số ÷ Tổng mẫu số",
        _ => "Số cuối kỳ",
    };

    private static string DepartmentRule(string aggregation) => aggregation switch
    {
        "SUM" or "BALANCE" => "Tổng các phòng = số chi nhánh",
        "AVG" or "RATIO" => "Mỗi phòng một mức riêng",
        _ => "Chỉ tính cho chi nhánh",
    };

    private static void SetNumber(IXLCell cell, decimal? value, KpiDictionaryItemDto kpi)
    {
        if (value is { } number)
        {
            cell.Value = IsMoney(kpi) ? number / 1_000_000m : number;
        }
    }

    private static void Title(IXLWorksheet sheet, string text)
    {
        sheet.Cell(1, 1).Value = text;
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(XLColor.FromHtml(Ink));
    }

    private static void Band(IXLWorksheet sheet, int row, int from, int to, string text, string fill, string font = "#FFFFFF")
    {
        Header(sheet.Cell(row, from), text, fill, font);
        sheet.Range(row, from, row, to).Merge();
        sheet.Row(row).Height = 22;
        sheet.Row(row + 1).Height = 30;
    }

    private static void Header(IXLCell cell, string text, string fill, string font)
    {
        cell.Value = text;
        cell.Style.Font.SetBold().Font.SetFontColor(XLColor.FromHtml(font)).Fill.SetBackgroundColor(XLColor.FromHtml(fill));
        cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText();
        Grid(cell.AsRange());
    }

    private static void Grid(IXLRange range)
    {
        range.Style.Border.SetInsideBorder(XLBorderStyleValues.Thin).Border.SetOutsideBorder(XLBorderStyleValues.Thin);
        range.Style.Border.SetInsideBorderColor(XLColor.FromHtml("#D9E0E8")).Border.SetOutsideBorderColor(XLColor.FromHtml("#D9E0E8"));
        range.Style.Alignment.SetVertical(XLAlignmentVerticalValues.Center);
    }

    /// <summary>Whole numbers, with two decimals only where the value has some (3.5%, 4.6 points), whatever KPI the row holds.</summary>
    private static void NumberFormat(IXLRange range)
    {
        range.Style.NumberFormat.Format = "#,##0";
        foreach (var column in range.Columns())
        {
            var first = column.FirstCell().Address.ToString();
            column.AddConditionalFormat().WhenIsTrue($"AND(ISNUMBER({first}),{first}<>ROUND({first},0),ABS({first})<1000)").NumberFormat.Format = "#,##0.00";
        }
    }

    private static void Widths(IXLWorksheet sheet, params double[] widths)
    {
        for (var i = 0; i < widths.Length; i++)
        {
            sheet.Column(i + 1).Width = widths[i];
        }
    }
}
