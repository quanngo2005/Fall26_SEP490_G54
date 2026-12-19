using ClosedXML.Excel;
using G54.BLL.Common.Export;

namespace G54.UnitTests;

public sealed class ExcelExportHelperTests
{
    [Fact]
    public void CreateWorkbook_SetsStandardSegoeUiFontAndSize10()
    {
        using var workbook = ExcelExportHelper.CreateWorkbook();

        Assert.Equal("Segoe UI", workbook.Style.Font.FontName);
        Assert.Equal(10d, workbook.Style.Font.FontSize);
    }

    [Fact]
    public void WriteTable_AppliesStandardLayoutPaletteFreezeAndSanitization()
    {
        using var workbook = ExcelExportHelper.CreateWorkbook();
        var sheet = workbook.AddWorksheet("Chi tiet");

        object?[][] rows =
        [
            ["NV001", "=SUM(A1:A2)", 105.5m, 12],
            ["NV002", "+123", 88.0m, 8],
            ["NV003", "-ABC", null, 0],
            ["NV004", "@cmd", 95.25m, 10],
        ];

        ExcelExportHelper.WriteTable(
            sheet,
            "BÁO CÁO CHI TIẾT",
            "Đơn vị CN-HN · Kỳ 2026-11",
            ["Mã NV", "Ghi chú", "Điểm", "Số việc"],
            rows,
            [null, null, "#,##0.##", "#,##0"],
            autoFilter: true);

        Assert.Equal("BÁO CÁO CHI TIẾT", sheet.Cell(1, 1).GetString());
        Assert.True(sheet.Range(1, 1, 1, 4).IsMerged());
        Assert.True(sheet.Cell(1, 1).Style.Font.Bold);
        Assert.Equal(14d, sheet.Cell(1, 1).Style.Font.FontSize);

        Assert.Equal("Đơn vị CN-HN · Kỳ 2026-11", sheet.Cell(2, 1).GetString());
        Assert.True(sheet.Range(2, 1, 2, 4).IsMerged());
        Assert.True(sheet.Cell(2, 1).Style.Font.Italic);

        Assert.Equal("Mã NV", sheet.Cell(3, 1).GetString());
        Assert.Equal(XLColor.White, sheet.Cell(3, 1).Style.Font.FontColor);
        Assert.Equal(ExcelExportHelper.HeaderFill, sheet.Cell(3, 1).Style.Fill.BackgroundColor);
        Assert.Equal(3, sheet.SheetView.SplitRow);

        // Formula-injection neutralization on strings starting with =, +, -, @
        Assert.False(sheet.Cell(4, 2).HasFormula);
        Assert.True(sheet.Cell(4, 2).Style.IncludeQuotePrefix);
        Assert.True(sheet.Cell(5, 2).Style.IncludeQuotePrefix);
        Assert.True(sheet.Cell(6, 2).Style.IncludeQuotePrefix);
        Assert.True(sheet.Cell(7, 2).Style.IncludeQuotePrefix);

        // Zebra fill on odd data row indices (row 5 and row 7)
        Assert.Equal(ExcelExportHelper.ZebraFill, sheet.Cell(5, 1).Style.Fill.BackgroundColor);
        Assert.Equal(ExcelExportHelper.ZebraFill, sheet.Cell(7, 1).Style.Fill.BackgroundColor);

        // Null renders blank and AutoFilter is enabled
        Assert.True(sheet.Cell(6, 3).IsEmpty());
        Assert.True(sheet.AutoFilter.IsEnabled);
    }

    [Fact]
    public void WriteTable_WithEmptyRows_StillStylesHeaderAndBorders()
    {
        using var workbook = ExcelExportHelper.CreateWorkbook();
        var sheet = workbook.AddWorksheet("Rong");

        ExcelExportHelper.WriteTable(
            sheet,
            "DANH SÁCH RỖNG",
            "Không có dữ liệu",
            ["Cột 1", "Cột 2"],
            []);

        Assert.Equal("Cột 1", sheet.Cell(3, 1).GetString());
        Assert.Equal(XLBorderStyleValues.Thin, sheet.Cell(3, 1).Style.Border.TopBorder);
        Assert.True(sheet.Cell(4, 1).IsEmpty());
    }

    [Theory]
    [InlineData("A1", "#E2F0D9", "#375623")]
    [InlineData("A2", "#E2F0D9", "#375623")]
    [InlineData("B", "#DDEBF7", "#1F4E78")]
    [InlineData("C", "#FFF2CC", "#7F6000")]
    [InlineData("D", "#FCE4D6", "#C00000")]
    public void StyleBadge_AndTierTone_AppliesExpectedPalette(string tier, string expectedFill, string expectedFont)
    {
        using var workbook = ExcelExportHelper.CreateWorkbook();
        var cell = workbook.AddWorksheet("Badge").Cell(1, 1);
        cell.Value = tier;

        ExcelExportHelper.StyleBadge(cell, ExcelExportHelper.TierTone(tier));

        Assert.Equal(XLColor.FromHtml(expectedFill), cell.Style.Fill.BackgroundColor);
        Assert.Equal(XLColor.FromHtml(expectedFont), cell.Style.Font.FontColor);
        Assert.True(cell.Style.Font.Bold);
        Assert.Equal(XLAlignmentHorizontalValues.Center, cell.Style.Alignment.Horizontal);
    }
}
