using ClosedXML.Excel;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services.Import.BranchYearTarget;

namespace G54.UnitTests.Import;

/// <summary>The template pre-filled from a year plan keeps the importable layout and adds the department sheet.</summary>
public sealed class BranchYearTargetTemplatePrefillTests
{
    private static readonly Guid DeptA = Guid.NewGuid();
    private static readonly Guid DeptB = Guid.NewGuid();

    private static YearPlanDto Plan()
    {
        YearPlanValueDto V(decimal? v) => new(v, v is null ? null : "USER");
        var quarters = new[] { V(100m), V(200m), V(300m), V(400m) };
        var history = new[] { new YearPlanHistoryDto(2026, 900m, 950m, [null, null, null, null], [null, null, null, null]) };
        var sum = new YearPlanKpiDto(Guid.NewGuid(), "DU_NO", "Dư nợ", "VND", "SUM", "HIGHER_BETTER", "G", "Kinh doanh", Guid.NewGuid(), "DRAFT",
            V(1000m), quarters, history,
            [
                new YearPlanDepartmentCellDto(DeptA, true, 3, Guid.NewGuid(), V(600m), quarters, []),
                new YearPlanDepartmentCellDto(DeptB, false, 0, null, V(null), quarters, []),
            ]);
        var shared = new YearPlanKpiDto(Guid.NewGuid(), "TY_LE", "Tỷ lệ", "%", "NO_AGGREGATION", "LOWER_BETTER", "G", "Kinh doanh", Guid.NewGuid(), "DRAFT",
            V(null), [V(null), V(null), V(null), V(null)], [], []);
        return new YearPlanDto(Guid.NewGuid(), "CN-HN", 2027, true, "DRAFT", [2025, 2026],
            [new YearPlanDepartmentDto(DeptA, "A", "Phòng A"), new YearPlanDepartmentDto(DeptB, "B", "Phòng B")], [sum, shared], []);
    }

    [Fact]
    public void Write_WithPlan_PrefillsTheKpisInTheImportLayout()
    {
        using var workbook = new XLWorkbook(new MemoryStream(BranchYearTargetTemplateWriter.Write(2027, Plan(), "CN-HN")));
        var main = workbook.Worksheet(BranchYearTargetTemplateWriter.MainSheetName);

        Assert.Equal("CN-HN", main.Cell(1, 2).GetString());
        Assert.Equal("Năm 2027", main.Cell(4, 7).GetString());
        Assert.Equal("Trạng thái KPI", main.Cell(4, 13).GetString());
        Assert.Equal("DU_NO", main.Cell(5, 1).GetString());
        Assert.Equal("HIGHER_BETTER", main.Cell(5, 4).GetString());
        Assert.Equal(900m, main.Cell(5, 6).GetValue<decimal>());
        Assert.Equal(1000m, main.Cell(5, 7).GetValue<decimal>());
        Assert.Equal(400m, main.Cell(5, 11).GetValue<decimal>());
        Assert.Equal("SUM", main.Cell(5, 12).GetString());
        Assert.Equal("TY_LE", main.Cell(6, 1).GetString());
        Assert.True(main.Cell(6, 7).IsEmpty());
    }

    [Fact]
    public void Write_WithPlan_AddsTheDepartmentSheet()
    {
        using var workbook = new XLWorkbook(new MemoryStream(BranchYearTargetTemplateWriter.Write(2027, Plan(), "CN-HN")));
        var sheet = workbook.Worksheet(BranchYearTargetTemplateWriter.DepartmentSheetName);

        Assert.Equal("Phòng A", sheet.Cell(3, 5).GetString());
        Assert.Equal("DU_NO", sheet.Cell(4, 1).GetString());
        Assert.Equal(600m, sheet.Cell(4, 5).GetValue<decimal>());
        Assert.Equal("-", sheet.Cell(4, 6).GetString());
        Assert.True(sheet.Cell(5, 1).IsEmpty()); // the branch-wide KPI has no department numbers
    }

    [Fact]
    public void Write_WithoutPlan_KeepsTheEmptyTemplate()
    {
        using var workbook = new XLWorkbook(new MemoryStream(BranchYearTargetTemplateWriter.Write(2027)));

        Assert.Single(workbook.Worksheets);
        Assert.True(workbook.Worksheet(1).Cell(5, 1).IsEmpty());
    }
}
