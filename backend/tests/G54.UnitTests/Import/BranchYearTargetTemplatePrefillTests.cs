using ClosedXML.Excel;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services.Import.BranchYearTarget;

namespace G54.UnitTests.Import;

/// <summary>The year-target template: an input sheet that looks its KPIs up in a dictionary of every KPI.</summary>
public sealed class BranchYearTargetTemplatePrefillTests
{
    private static KpiDictionaryItemDto Kpi(string code, string unit, string aggregation, bool active = true, decimal? target = null, string? formula = null) =>
        new(code, $"Tên {code}", "Kinh doanh", unit, formula, aggregation, "HIGHER_BETTER", "Định nghĩa", active,
            [new KpiDictionaryYearDto(2025, 800_000_000m, 820_000_000m), new KpiDictionaryYearDto(2026, 900_000_000m, null)], target);

    private static XLWorkbook Write(params KpiDictionaryItemDto[] more) => new(new MemoryStream(BranchYearTargetTemplateWriter.Write(new KpiDictionaryDto("CN-HN", 2027,
    [
        Kpi("KPI_CASA", "VND", "SUM", target: 1_000_000_000m, formula: "Cuối kỳ − đầu kỳ"),
        Kpi("KPI_OLD", "KH", "SUM", active: false),
        Kpi("KPI_ACTIVE", "KH", "NO_AGGREGATION"),
        .. more,
    ]))));

    [Fact]
    public void InputSheet_ListsTheActiveKpisUnderOneBandPerYear()
    {
        using var workbook = Write();
        var sheet = workbook.Worksheet(BranchYearTargetTemplateWriter.InputSheetName);

        Assert.Equal("CN-HN", sheet.Cell(2, 2).GetString());
        Assert.Equal(("Năm 2025", "Năm 2026", "Năm 2027"), (sheet.Cell(6, 5).GetString(), sheet.Cell(6, 8).GetString(), sheet.Cell(6, 11).GetString()));
        Assert.Equal(("Mã KPI", "Chỉ tiêu", "So với 2026"), (sheet.Cell(7, 1).GetString(), sheet.Cell(7, 11).GetString(), sheet.Cell(7, 12).GetString()));
        Assert.Equal(("KPI_CASA", "KPI_ACTIVE", ""), (sheet.Cell(8, 1).GetString(), sheet.Cell(9, 1).GetString(), sheet.Cell(10, 1).GetString()));
        Assert.Equal(1000m, sheet.Cell(8, 11).GetValue<decimal>());
        Assert.True(sheet.Cell(9, 11).IsEmpty());
    }

    [Fact]
    public void Workbook_SpeaksOfAssignedTargets_NotOfTheHeadOffice()
    {
        using var workbook = Write();

        Assert.Equal("Chỉ tiêu được giao năm 2027", workbook.Worksheet(BranchYearTargetTemplateWriter.InputSheetName).Cell(1, 1).GetString());
        Assert.DoesNotContain(workbook.Worksheets.SelectMany(s => s.CellsUsed(c => !c.HasFormula)),
            c => c.GetString().Contains("hội sở", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void InputSheet_OnlyTheCodeAndTheNumberCanBeTyped()
    {
        using var workbook = Write();
        var sheet = workbook.Worksheet(BranchYearTargetTemplateWriter.InputSheetName);

        Assert.True(sheet.Protection.IsProtected);
        Assert.False(sheet.Cell(8, 1).Style.Protection.Locked);
        Assert.False(sheet.Cell(8, 11).Style.Protection.Locked);
        Assert.True(sheet.Cell(8, 2).Style.Protection.Locked);
        Assert.Equal(2, sheet.DataValidations.Count());
    }

    [Fact]
    public void DictionarySheet_HoldsEveryKpiWithItsFormulaAndPastYears()
    {
        using var workbook = Write();
        var sheet = workbook.Worksheet(BranchYearTargetTemplateWriter.DictionarySheetName);

        Assert.Equal("triệu VND", sheet.Cell(5, 4).GetString());
        Assert.Equal("Cuối kỳ − đầu kỳ", sheet.Cell(5, 5).GetString());
        Assert.Equal((800m, 820m, 900m), (sheet.Cell(5, 10).GetValue<decimal>(), sheet.Cell(5, 11).GetValue<decimal>(), sheet.Cell(5, 12).GetValue<decimal>()));
        Assert.True(sheet.Cell(5, 13).IsEmpty());
        Assert.Equal("Ngừng dùng", sheet.Cell(6, 9).GetString());
        Assert.Equal(("Số cuối kỳ", "Chỉ tính cho chi nhánh"), (sheet.Cell(7, 5).GetString(), sheet.Cell(7, 6).GetString()));
    }

    [Fact]
    public void DictionarySheet_SaysThatABalanceIsSharedOutToTheDepartments()
    {
        using var workbook = Write(Kpi("KPI_LOAN_OUTSTANDING", "VND", "BALANCE"));
        var sheet = workbook.Worksheet(BranchYearTargetTemplateWriter.DictionarySheetName);

        Assert.Equal(("Số cuối kỳ", "Tổng các phòng = số chi nhánh"), (sheet.Cell(8, 5).GetString(), sheet.Cell(8, 6).GetString()));
    }
}
