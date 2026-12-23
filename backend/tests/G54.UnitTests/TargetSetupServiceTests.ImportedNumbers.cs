using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>A branch year number that came from the Excel file is only a starting point: it can be changed by hand.</summary>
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
    [InlineData(900, "USER", "USER")]
    [InlineData(900, "IMPORTED", "IMPORTED")] // an undo or a saved version brings the source back
    [InlineData(null, null, null)]
    public async Task SaveYearPlanCells_ImportedBranchNumber_CanBeChangedOrCleared(int? value, string? source, string? saved)
    {
        var f = await CreateAsync();
        var (year, _) = await ImportedPlanAsync(f);

        var plan = await SaveCellAsync(f, year, null, value, source);

        Assert.Equal(new YearPlanValueDto(value, saved), Assert.Single(plan.Kpis).Year);
    }

    [Fact]
    public async Task UpdateYearPlanKpis_CanRemoveAnImportedKpi()
    {
        var f = await CreateAsync();
        var (year, _) = await ImportedPlanAsync(f);

        var plan = await f.Service.UpdateYearPlanKpisAsync(
            new UpdateYearPlanKpisRequest(f.BranchId, year, [f.RatioKpiId], [f.NonRatioKpiId]), f.UserId, CancellationToken.None);

        Assert.Equal(f.RatioKpiId, Assert.Single(plan.Kpis).KpiId);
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
