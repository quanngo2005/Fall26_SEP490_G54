using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>A branch year number that came from the Excel file is an assigned number: only another import changes it.</summary>
public sealed partial class TargetSetupServiceTests
{
    /// <summary>A DRAFT plan of 2028 with one KPI whose branch number was imported.</summary>
    private static async Task<(int Year, Guid RowId)> ImportedPlanAsync(Fixture f, decimal value = 1000m)
    {
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);
        var row = await f.Db.TargetAssignments.SingleAsync(t => t.EvaluationPeriod.Code == "2028" && t.ParentAssignmentId == null);
        row.TargetValue = value;
        row.ValueSource = TargetValueSources.Imported;
        await f.Db.SaveChangesAsync();
        return (year, row.Id);
    }

    private static Task<YearPlanDto> SaveCellAsync(Fixture f, int year, Guid? departmentId, decimal? value, string? source) =>
        f.Service.SaveYearPlanCellsAsync(new SaveYearPlanCellsRequest(
            f.BranchId, year, [new YearPlanCellInput(f.NonRatioKpiId, departmentId, value, source)]), f.UserId, CancellationToken.None);

    [Theory]
    [InlineData(900, "USER")]
    [InlineData(900, "IMPORTED")]
    [InlineData(null, null)]
    public async Task SaveYearPlanCells_ChangingOrClearingAnImportedBranchNumber_Throws409AndKeepsIt(int? value, string? source)
    {
        var f = await CreateAsync();
        var (year, rowId) = await ImportedPlanAsync(f);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => SaveCellAsync(f, year, null, value, source));

        Assert.Equal(ErrorCodes.TargetYearNumberImported, ex.ErrorCode);
        Assert.Contains("KPI_REVENUE", ex.Message, StringComparison.Ordinal);
        var row = await f.Db.TargetAssignments.AsNoTracking().SingleAsync(t => t.Id == rowId);
        Assert.Equal((1000m, TargetValueSources.Imported), (row.TargetValue, row.ValueSource));
    }

    [Theory]
    [InlineData("USER")]
    [InlineData("SUGGESTED")]
    [InlineData("IMPORTED")]
    [InlineData(null)]
    public async Task SaveYearPlanCells_SameImportedBranchNumber_IsKeptAsImported(string? source)
    {
        var f = await CreateAsync();
        var (year, _) = await ImportedPlanAsync(f);

        var plan = await SaveCellAsync(f, year, null, 1000m, source);

        Assert.Equal(new YearPlanValueDto(1000m, "IMPORTED"), Assert.Single(plan.Kpis).Year);
    }

    [Fact]
    public async Task SaveYearPlanCells_ClientCannotMarkABranchNumberAsImported()
    {
        var f = await CreateAsync();
        var year = await AddYearAsync(f, 2028);
        await f.Service.CreateYearPlanAsync(new CreateYearPlanRequest(f.BranchId, year, [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => SaveCellAsync(f, year, null, 900m, "imported"));

        Assert.Equal(ErrorCodes.ValidationError, ex.ErrorCode);
    }

    [Fact]
    public async Task SaveYearPlanCells_DepartmentNumbersOfAnImportedKpi_StayEditable()
    {
        var f = await CreateAsync();
        var (year, _) = await ImportedPlanAsync(f);
        var (deptA, _) = await AddStaffedDepartmentsAsync(f, f.NonRatioKpiId);

        await SaveCellAsync(f, year, deptA, 600m, null);
        var plan = await SaveCellAsync(f, year, deptA, 700m, null);

        Assert.Equal(700m, Assert.Single(plan.Kpis).Departments.Single(d => d.DepartmentId == deptA).Year.Value);
    }

    [Fact]
    public async Task UpdateYearPlanKpis_RemovingAnImportedKpi_Throws409AndKeepsIt()
    {
        var f = await CreateAsync();
        var (year, rowId) = await ImportedPlanAsync(f);

        var ex = await Assert.ThrowsAsync<ConflictException>(() => f.Service.UpdateYearPlanKpisAsync(
            new UpdateYearPlanKpisRequest(f.BranchId, year, [f.RatioKpiId], [f.NonRatioKpiId]), f.UserId, CancellationToken.None));

        Assert.Equal(ErrorCodes.TargetYearNumberImported, ex.ErrorCode);
        Assert.Equal(rowId, (await f.Db.TargetAssignments.SingleAsync(t => t.EvaluationPeriod.Code == "2028")).Id);
    }

    [Fact]
    public async Task DeleteYearPlan_WithImportedNumbers_IsStillAllowed()
    {
        var f = await CreateAsync();
        var (year, _) = await ImportedPlanAsync(f);

        await f.Service.DeleteYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        Assert.False(await f.Db.TargetAssignments.AnyAsync(t => t.EvaluationPeriod.Code == "2028"));
    }

    [Theory]
    [InlineData(TargetValueSources.Imported, true)]
    [InlineData(TargetValueSources.Suggested, false)]
    [InlineData(TargetValueSources.User, false)]
    public async Task GetKpiDictionary_PrefillsOnlyImportedNumbers(string source, bool prefilled)
    {
        var f = await CreateAsync();
        var (year, rowId) = await ImportedPlanAsync(f);
        (await f.Db.TargetAssignments.SingleAsync(t => t.Id == rowId)).ValueSource = source;
        await f.Db.SaveChangesAsync();

        var dictionary = await f.Service.GetKpiDictionaryAsync(f.BranchId, year, f.UserId, CancellationToken.None);

        Assert.Equal(prefilled ? 1000m : null, dictionary.Kpis.Single(k => k.Code == "KPI_REVENUE").Target);
    }
}
