using System.Globalization;
using ClosedXML.Excel;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;

namespace G54.BLL.Common.Import.Reading;

/// <summary>
/// Reads the year-target sheet of the workbook (docs/design/BRANCH_YEAR_KPI_IMPORT_DESIGN.md, section 3.1).
/// The layout is located, not fixed: the sheet is the first one with a recognisable header row, columns are
/// matched by header aliases (ignoring case, accents, extra spaces, "(...)" notes, "*" and ":"), the quarter
/// ratio row is the nearest row above the header with numeric Q1-Q4 cells, and any row with a value in the KPI
/// code column is a data row. Formula cells use the value Excel last cached - re-evaluating them is unreliable
/// across sheets.
/// Two layouts are read: one header row with "Năm {year}" and optional Q1-Q4 (the file sent to the branch), and the downloaded
/// template, whose "Chỉ tiêu" column sits under a "Năm {year}" band. A cell shown as a percent (98%) is read as 98.
/// </summary>
public static class KpiTargetSheetReader
{
    /// <summary>A formula cell with no cached value is reported as this row's raw text, never as 0 (section 1.3).</summary>
    public const string FormulaNotCalculatedMarker = "#FORMULA_NOT_CALCULATED#";

    private const int MaxHeaderScanRows = 20;
    private const string BranchCodeLabel = "ma chi nhanh";
    private const string TargetLabel = "chi tieu";

    // Canonical headers of the ExcelSheetResult this reader produces; BranchYearTargetImportDefinition's
    // template matches these by exact text, independent of how each concept is titled in the source file.
    public const string KpiCodeColumn = "Mã KPI";
    public const string KpiNameColumn = "Tên KPI";
    public const string UnitColumn = "Đơn vị";
    public const string DirectionColumn = "Chiều";
    public const string WeightColumn = "Trọng số";
    public const string PreviousYearColumn = "Năm trước";
    public const string YearColumn = "Năm nay";
    public const string Q1Column = "Q1";
    public const string Q2Column = "Q2";
    public const string Q3Column = "Q3";
    public const string Q4Column = "Q4";
    public const string AggregationColumn = "Tổng hợp";

    /// <summary>Accepted header texts per canonical column, already normalized (see <see cref="Normalize"/>).
    /// The two year columns are matched separately because their header depends on the import year.</summary>
    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        [KpiCodeColumn] = ["ma kpi", "ma chi tieu", "kpi code"],
        [KpiNameColumn] = ["ten kpi", "ten chi tieu", "kpi name"],
        [UnitColumn] = ["don vi", "don vi tinh", "dvt", "unit"],
        [DirectionColumn] = ["chieu", "chieu huong", "direction"],
        [WeightColumn] = ["trong so", "weight"],
        [Q1Column] = ["q1", "quy 1", "quy i"],
        [Q2Column] = ["q2", "quy 2", "quy ii"],
        [Q3Column] = ["q3", "quy 3", "quy iii"],
        [Q4Column] = ["q4", "quy 4", "quy iv"],
        [AggregationColumn] = ["tong hop", "aggregation"],
    };

    private static readonly string[] CanonicalHeaders =
    [
        KpiCodeColumn, KpiNameColumn, UnitColumn, DirectionColumn, WeightColumn,
        PreviousYearColumn, YearColumn, Q1Column, Q2Column, Q3Column, Q4Column, AggregationColumn,
    ];

    private static readonly string[] QuarterColumns = [Q1Column, Q2Column, Q3Column, Q4Column];

    private static readonly string[] NumberColumns = [PreviousYearColumn, YearColumn, .. QuarterColumns];

    public static KpiTargetSheetResult Read(Stream excel, int year, int maxRows)
    {
        ExcelUploadGuard.EnsureUncompressedSizeWithinLimit(excel);
        using var workbook = new XLWorkbook(excel);
        if (workbook.Worksheets.Count == 0)
        {
            throw new ValidationException("File Excel không có worksheet nào.");
        }

        var (worksheet, headerRow) = workbook.Worksheets
            .Select(sheet => (Sheet: sheet, Row: FindHeaderRow(sheet, year)))
            .FirstOrDefault(found => found.Row is not null);
        if (worksheet is null || headerRow is not { } headerRowNumber)
        {
            // the KPI codes are there, so the layout is right and only the year differs (a template of another year)
            if (workbook.Worksheets.Any(sheet => KpiCodeRows(sheet).Count > 0))
            {
                throw YearColumnMissing(year);
            }

            throw new BusinessRuleException(ErrorCodes.ImportTemplateInvalid, "File không đúng mẫu quy định (không tìm thấy cột 'Mã KPI').", 400);
        }

        var sourceColumns = MapSourceColumns(worksheet, headerRowNumber, year);
        var quarterRatios = ReadQuarterRatios(worksheet, headerRowNumber, sourceColumns);
        var branchCodeRaw = ReadBranchCode(worksheet, headerRowNumber);

        var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? headerRowNumber;
        var rows = new List<RawRow>();
        for (var rowNumber = headerRowNumber + 1; rowNumber <= lastRow; rowNumber++)
        {
            if (string.IsNullOrWhiteSpace(GetCellText(worksheet.Cell(rowNumber, sourceColumns[KpiCodeColumn]))))
            {
                continue; // group header, total row or note - no KPI code, so not a data row
            }

            if (rows.Count >= maxRows)
            {
                throw new ValidationException($"File vượt quá số dòng tối đa cho phép ({maxRows}).");
            }

            var cells = CanonicalHeaders
                .Select(header => !sourceColumns.TryGetValue(header, out var col) ? null
                    : NumberColumns.Contains(header) ? GetNumberText(worksheet.Cell(rowNumber, col))
                    : GetCellText(worksheet.Cell(rowNumber, col)))
                .ToList();
            rows.Add(new RawRow(rowNumber, cells));
        }

        return new KpiTargetSheetResult(CanonicalHeaders, rows, quarterRatios, branchCodeRaw);
    }

    /// <summary>
    /// The header row has both a KPI-code and a Q1 header. The sample file also has a merged sub-header row
    /// above it ("Mã KPI" over the code/name columns, section 1 item 1) with no Q1, which this must skip. A file with no
    /// quarters is recognised by its code column and the target column of the year.
    /// </summary>
    private static int? FindHeaderRow(IXLWorksheet worksheet, int year)
    {
        var candidates = KpiCodeRows(worksheet);
        var header = candidates.FirstOrDefault(c => c.Texts.Any(t => Aliases[Q1Column].Contains(t.Text)));
        return header.Row > 0
            ? header.Row
            : candidates.Where(c => FindYearColumn(worksheet, c.Row, c.Texts, year) is not null).Select(c => (int?)c.Row).FirstOrDefault();
    }

    /// <summary>The top rows with a KPI-code header.</summary>
    private static List<(int Row, List<(string Text, int Column)> Texts)> KpiCodeRows(IXLWorksheet worksheet) =>
        Enumerable.Range(1, MaxHeaderScanRows)
            .Select(row => (Row: row, Texts: HeaderTexts(worksheet, row)))
            .Where(c => c.Texts.Any(t => Aliases[KpiCodeColumn].Contains(t.Text)))
            .ToList();

    private static BusinessRuleException YearColumnMissing(int year) =>
        new(ErrorCodes.TargetImportYearColumnMissing, $"File không có cột 'Năm {year}' của năm cần nhập.", 400);

    private static List<(string Text, int Column)> HeaderTexts(IXLWorksheet worksheet, int row) =>
        worksheet.Row(row).CellsUsed()
            .Select(cell => (Text: Normalize(GetCellText(cell) ?? string.Empty), Column: cell.Address.ColumnNumber))
            .Where(t => t.Text.Length > 0)
            .ToList();

    /// <summary>The "Năm {year}" column, else the "Chỉ tiêu" column under the "Năm {year}" band of the row above.</summary>
    private static int? FindYearColumn(IXLWorksheet worksheet, int headerRow, List<(string Text, int Column)> headers, int year)
    {
        var aliases = YearAliases(year);
        foreach (var (text, column) in headers)
        {
            if (aliases.Contains(text))
            {
                return column;
            }
        }

        return FindBandTargetColumn(worksheet, headerRow, headers, year);
    }

    /// <summary>The "Chỉ tiêu" column under the "Năm {year}" band: the layout of the downloaded template.</summary>
    private static int? FindBandTargetColumn(IXLWorksheet worksheet, int headerRow, List<(string Text, int Column)> headers, int year)
    {
        if (headerRow == 1)
        {
            return null;
        }

        var aliases = YearAliases(year);
        var bands = HeaderTexts(worksheet, headerRow - 1);
        var bandOf = (int column) => bands.Where(b => b.Column <= column).Select(b => b.Text).LastOrDefault();
        return headers
            .Where(h => h.Text == TargetLabel && aliases.Contains(bandOf(h.Column)))
            .Select(h => (int?)h.Column)
            .FirstOrDefault();
    }

    private static Dictionary<string, int> MapSourceColumns(IXLWorksheet worksheet, int headerRow, int year)
    {
        var byText = new Dictionary<string, int>();
        foreach (var cell in worksheet.Row(headerRow).CellsUsed())
        {
            var text = Normalize(GetCellText(cell) ?? string.Empty);
            if (text.Length > 0)
            {
                byText.TryAdd(text, cell.Address.ColumnNumber);
            }
        }

        int? Find(IEnumerable<string> aliases) =>
            aliases.Select(alias => byText.TryGetValue(alias, out var col) ? col : (int?)null).FirstOrDefault(col => col is not null);

        var columns = new Dictionary<string, int>();
        foreach (var (canonical, aliases) in Aliases)
        {
            if (Find(aliases) is { } col)
            {
                columns[canonical] = col;
            }
        }

        var headers = HeaderTexts(worksheet, headerRow);
        columns[YearColumn] = FindYearColumn(worksheet, headerRow, headers, year) ?? throw YearColumnMissing(year);

        // The template of a later year shows this year as looked-up history, proposed and typed numbers included:
        // read as input, they would all become assigned numbers.
        if (FindBandTargetColumn(worksheet, headerRow, headers, year + 1) is not null)
        {
            throw new BusinessRuleException(
                ErrorCodes.TargetImportYearColumnMissing, $"File là mẫu của năm sau, không phải mẫu nhập chỉ tiêu năm {year}.", 400);
        }

        if (FindYearColumn(worksheet, headerRow, headers, year - 1) is { } previousYearCol)
        {
            columns[PreviousYearColumn] = previousYearCol;
        }

        return columns;
    }

    private static string[] YearAliases(int year) => [$"nam {year}", $"{year}", $"chi tieu {year}"];

    /// <summary>Nearest row above the header whose Q1-Q4 cells are all numeric (D10); none means no file ratios.</summary>
    private static Dictionary<string, decimal> ReadQuarterRatios(
        IXLWorksheet worksheet, int headerRow, Dictionary<string, int> sourceColumns)
    {
        if (!QuarterColumns.All(sourceColumns.ContainsKey))
        {
            return [];
        }

        for (var row = headerRow - 1; row >= 1; row--)
        {
            var ratios = new Dictionary<string, decimal>();
            foreach (var quarter in QuarterColumns)
            {
                var text = GetCellText(worksheet.Cell(row, sourceColumns[quarter]));
                if (decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var ratio))
                {
                    ratios[quarter] = ratio;
                }
            }

            if (ratios.Count == QuarterColumns.Length)
            {
                return ratios;
            }
        }

        return [];
    }

    /// <summary>Optional <c>Mã chi nhánh:</c> label anywhere above the header, branch code in the next cell (G2).</summary>
    private static string? ReadBranchCode(IXLWorksheet worksheet, int headerRow)
    {
        for (var row = 1; row < headerRow; row++)
        {
            foreach (var cell in worksheet.Row(row).CellsUsed())
            {
                if (Normalize(GetCellText(cell) ?? string.Empty).StartsWith(BranchCodeLabel, StringComparison.Ordinal))
                {
                    var next = GetCellText(cell.CellRight())?.Trim();
                    return string.IsNullOrWhiteSpace(next) ? null : next;
                }
            }
        }

        return null;
    }

    private static string Normalize(string text) => Template.ImportHeaderNormalizer.Normalize(text);

    /// <summary>A number typed or shown as a percent is stored by Excel as a fraction: 98% is read as 98, the catalogue's unit.</summary>
    private static string? GetNumberText(IXLCell cell)
    {
        var text = GetCellText(cell);
        var format = cell.Style.NumberFormat;
        return (format.NumberFormatId is 9 or 10 || format.Format.Contains('%', StringComparison.Ordinal))
            && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fraction)
                ? (fraction * 100m).ToString(CultureInfo.InvariantCulture)
                : text;
    }

    /// <summary>Literal cells use <see cref="IXLCell.GetString"/>; formula cells use the cached value only
    /// (never ClosedXML's evaluator), per section 1.3. A formula with no cache yields <see cref="FormulaNotCalculatedMarker"/>.</summary>
    private static string? GetCellText(IXLCell cell)
    {
        if (!cell.HasFormula)
        {
            return cell.GetString();
        }

        var cached = cell.CachedValue;
        if (cached.IsBlank)
        {
            return FormulaNotCalculatedMarker;
        }

        if (cached.IsText)
        {
            return cached.GetText();
        }

        if (cached.IsNumber)
        {
            return cached.GetNumber().ToString(CultureInfo.InvariantCulture);
        }

        return cached.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Header/data rows in the engine's generic shape (canonical headers, mapped by header text rather than file
/// column letters), plus the two things no other import needs: the file's quarter split ratios and an
/// optional branch code cell, both read once per upload (D10, G2).
/// </summary>
public sealed record KpiTargetSheetResult(
    IReadOnlyList<string> Headers,
    IReadOnlyList<RawRow> Rows,
    IReadOnlyDictionary<string, decimal> QuarterRatios,
    string? BranchCodeRaw);
