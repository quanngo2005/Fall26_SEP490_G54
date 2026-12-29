using ClosedXML.Excel;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Dtos.TargetImport;
using G54.BLL.Services.Import.BranchYearTarget;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests.Import;

/// <summary>What a commit does to the numbers already in the plan: the file's become assigned numbers, proposals give way.</summary>
public sealed partial class BranchYearTargetImportDefinitionTests
{
    private static async Task<TargetAssignment> AddBranchYearAsync(Fixture f, string kpiCode, decimal value, string? source)
    {
        var kpi = await f.Db.KpiDefinitions.SingleAsync(k => k.Code == kpiCode);
        var row = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            DepartmentId = f.BranchId,
            KpiDefinitionId = kpi.Id,
            EvaluationPeriodId = f.YearPeriodId,
            TargetValue = value,
            ValueSource = source,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
        };
        f.Db.TargetAssignments.Add(row);
        await f.Db.SaveChangesAsync();
        return row;
    }

    private static async Task<TargetAssignment> AddBelowAsync(
        Fixture f, TargetAssignment parent, TargetSplitDimension split, decimal value, string? source)
    {
        var row = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parent.Id,
            SplitDimension = split,
            DepartmentId = split == TargetSplitDimension.Org ? Guid.NewGuid() : parent.DepartmentId,
            KpiDefinitionId = parent.KpiDefinitionId,
            EvaluationPeriodId = parent.EvaluationPeriodId,
            TargetValue = value,
            ValueSource = source,
            Version = 1,
            Status = TargetAssignmentStatus.Draft,
        };
        f.Db.TargetAssignments.Add(row);
        await f.Db.SaveChangesAsync();
        return row;
    }

    private static async Task<TargetImportCommitResultDto> CommitRowsAsync(
        Fixture f, bool removeKpisNotInFile, params (string Code, string Unit, string Value)[] rows)
    {
        using var file = BuildWorkbook(2026, rows);
        return await f.Service.CommitAsync(f.BranchId, 2026, "giao.xlsx", file, removeKpisNotInFile, Guid.NewGuid(), CancellationToken.None);
    }

    private static async Task<(decimal Value, string? Source)> StoredAsync(Fixture f, TargetAssignment row)
    {
        var stored = await f.Db.TargetAssignments.AsNoTracking().SingleAsync(t => t.Id == row.Id);
        return (stored.TargetValue, stored.ValueSource);
    }

    [Theory]
    [InlineData(TargetValueSources.Suggested)]
    [InlineData(TargetValueSources.User)]
    [InlineData(null)]
    public async Task CommitAsync_SameNumberAsStored_BecomesAnAssignedNumber(string? source)
    {
        var f = await CreateAsync();
        var row = await AddBranchYearAsync(f, "KPI_NEW_CUST", 1200m, source);
        var department = await AddBelowAsync(f, row, TargetSplitDimension.Org, 700m, TargetValueSources.Suggested);

        var result = await CommitRowsAsync(f, false, ("KPI_NEW_CUST", "KH", "1200"));

        Assert.Equal((1200m, TargetValueSources.Imported), await StoredAsync(f, row));
        Assert.Equal((700m, TargetValueSources.Suggested), await StoredAsync(f, department)); // the number did not change
        Assert.False(result.NeedsReview);
    }

    [Theory]
    [InlineData(TargetValueSources.Suggested, 0, TargetValueSources.Empty)]
    [InlineData(TargetValueSources.User, 50, TargetValueSources.User)]
    [InlineData(TargetValueSources.Imported, 50, TargetValueSources.Imported)]
    public async Task CommitAsync_KpiNotInFile_OnlyAProposedNumberIsCleared(string source, double expected, string expectedSource)
    {
        var f = await CreateAsync();
        var row = await AddBranchYearAsync(f, "KPI_ACC_OPEN", 50m, source);

        await CommitRowsAsync(f, false, ("KPI_NEW_CUST", "KH", "1200"));

        Assert.Equal(((decimal)expected, expectedSource), await StoredAsync(f, row));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitAsync_KpiWithAnErrorRow_IsNeitherClearedNorRemoved(bool remove)
    {
        var f = await CreateAsync();
        var row = await AddBranchYearAsync(f, "KPI_ACC_OPEN", 50m, TargetValueSources.Suggested);

        var result = await CommitRowsAsync(f, remove, ("KPI_NEW_CUST", "KH", "1200"), ("KPI_ACC_OPEN", "KH", "60")); // wrong unit

        Assert.Equal(1, result.Skipped);
        Assert.Equal((50m, TargetValueSources.Suggested), await StoredAsync(f, row));
    }

    [Fact]
    public async Task CommitAsync_ChangedNumber_ClearsProposedDepartmentNumbersWithTheirQuartersAndMonths_KeepsTypedOnes()
    {
        var f = await CreateAsync();
        var row = await AddBranchYearAsync(f, "KPI_NEW_CUST", 1000m, TargetValueSources.Suggested);
        var proposed = await AddBelowAsync(f, row, TargetSplitDimension.Org, 600m, TargetValueSources.Suggested);
        var quarter = await AddBelowAsync(f, proposed, TargetSplitDimension.Period, 150m, TargetValueSources.User);
        var month = await AddBelowAsync(f, quarter, TargetSplitDimension.Period, 50m, TargetValueSources.User);
        var typed = await AddBelowAsync(f, row, TargetSplitDimension.Org, 400m, TargetValueSources.User);
        var typedQuarter = await AddBelowAsync(f, typed, TargetSplitDimension.Period, 100m, TargetValueSources.User);

        var result = await CommitRowsAsync(f, false, ("KPI_NEW_CUST", "KH", "1200"));

        Assert.True(result.NeedsReview); // the typed number stays and no longer adds up
        Assert.Equal((0m, TargetValueSources.Empty), await StoredAsync(f, proposed));
        Assert.False(await f.Db.TargetAssignments.AnyAsync(t => t.Id == quarter.Id || t.Id == month.Id));
        Assert.Equal((400m, TargetValueSources.User), await StoredAsync(f, typed));
        Assert.Equal((100m, TargetValueSources.User), await StoredAsync(f, typedQuarter));
    }

    [Fact]
    public async Task CommitAsync_ClearedProposal_ClearsItsProposedDepartmentNumbersToo()
    {
        var f = await CreateAsync();
        var row = await AddBranchYearAsync(f, "KPI_ACC_OPEN", 50m, TargetValueSources.Suggested);
        var proposed = await AddBelowAsync(f, row, TargetSplitDimension.Org, 30m, TargetValueSources.Suggested);
        var typed = await AddBelowAsync(f, row, TargetSplitDimension.Org, 20m, TargetValueSources.User);

        await CommitRowsAsync(f, false, ("KPI_NEW_CUST", "KH", "1200"));

        Assert.Equal((0m, TargetValueSources.Empty), await StoredAsync(f, row));
        Assert.Equal((0m, TargetValueSources.Empty), await StoredAsync(f, proposed));
        Assert.Equal((20m, TargetValueSources.User), await StoredAsync(f, typed));
    }

    [Fact]
    public async Task CommitAsync_RemoveKpisNotInFile_RemovesThemWithEverythingBelow_EvenAnAssignedNumber()
    {
        var f = await CreateAsync();
        var typed = await AddBranchYearAsync(f, "KPI_ACC_OPEN", 50m, TargetValueSources.User);
        var department = await AddBelowAsync(f, typed, TargetSplitDimension.Org, 50m, TargetValueSources.User);
        await AddBelowAsync(f, department, TargetSplitDimension.Period, 10m, null);
        await AddBranchYearAsync(f, "KPI_REFERRAL", 7m, TargetValueSources.Imported);
        await AddBranchYearAsync(f, "KPI_ACTIVE_CUST", 9m, TargetValueSources.User);

        // listed in the file without a number: not given to the branch, so not in the file
        await CommitRowsAsync(f, true, ("KPI_NEW_CUST", "KH", "1200"), ("KPI_ACTIVE_CUST", "KH", ""));

        var left = Assert.Single(await f.Db.TargetAssignments.Include(t => t.KpiDefinition).ToListAsync());
        Assert.Equal("KPI_NEW_CUST", left.KpiDefinition.Code);
        Assert.Contains("KPI_REFERRAL", (await f.Db.AuditLogs.SingleAsync()).NewValues, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PreviewAsync_KpisNotInFile_TellWhetherTheyHoldNumbersPeopleEntered()
    {
        var f = await CreateAsync();
        await AddBranchYearAsync(f, "KPI_ACC_OPEN", 50m, TargetValueSources.Suggested);
        await AddBranchYearAsync(f, "KPI_REFERRAL", 7m, TargetValueSources.Imported);
        await AddBranchYearAsync(f, "KPI_ACTIVE_CUST", 9m, TargetValueSources.User);
        var split = await AddBranchYearAsync(f, "KPI_CARD_DEBIT", 9m, TargetValueSources.Suggested);
        await AddBelowAsync(f, split, TargetSplitDimension.Org, 9m, TargetValueSources.Suggested);
        var given = await AddBranchYearAsync(f, "KPI_CARD_CREDIT", 0m, TargetValueSources.Empty);
        await AddBelowAsync(f, given, TargetSplitDimension.Org, 0m, TargetValueSources.Empty); // given to a department, no number
        var quarters = await AddBranchYearAsync(f, "KPI_EBANK_ACTIVE", 9m, TargetValueSources.Imported);
        await AddBelowAsync(f, quarters, TargetSplitDimension.Period, 3m, null);
        using var file = BuildWorkbook(2026, ("KPI_NEW_CUST", "KH", "1200"));

        var preview = await f.Service.PreviewAsync(f.BranchId, 2026, "giao.xlsx", file, Guid.NewGuid(), CancellationToken.None);

        var typed = preview.KpisNotInFile.ToDictionary(k => k.KpiCode, k => k.HasTypedNumbers);
        Assert.Equal(6, typed.Count);
        Assert.False(typed["KPI_ACC_OPEN"]);
        Assert.False(typed["KPI_REFERRAL"]);
        Assert.True(typed["KPI_ACTIVE_CUST"]);
        Assert.True(typed["KPI_CARD_DEBIT"]);
        Assert.False(typed["KPI_CARD_CREDIT"]);
        Assert.True(typed["KPI_EBANK_ACTIVE"]);
    }

    [Fact]
    public void Read_TemplateOfAnotherYear_SaysTheYearColumnIsMissing()
    {
        using var stream = FilledTemplate(2027, ("KPI_NEW_CUST", "KH", 1200));

        var ex = Assert.Throws<BusinessRuleException>(() => KpiTargetSheetReader.Read(stream, 2030, 500));

        Assert.Equal(ErrorCodes.TargetImportYearColumnMissing, ex.ErrorCode);
        Assert.Contains("2030", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2026)]
    [InlineData(2025)]
    public void Read_TemplateOfALaterYear_DoesNotTakeItsHistoryColumnsForThePlan(int planYear)
    {
        using var stream = FilledTemplate(2027, ("KPI_NEW_CUST", "KH", 1200));

        var ex = Assert.Throws<BusinessRuleException>(() => KpiTargetSheetReader.Read(stream, planYear, 500));

        Assert.Equal(ErrorCodes.TargetImportYearColumnMissing, ex.ErrorCode);
    }

    [Fact]
    public async Task DashForTheYearWithoutQuarters_IsAnErrorRow_AndDoesNotBreakTheCommit()
    {
        var f = await CreateAsync();
        var row = await AddBranchYearAsync(f, "KPI_ACC_OPEN", 50m, TargetValueSources.Suggested);

        var result = await CommitRowsAsync(f, true, ("KPI_NEW_CUST", "KH", "1200"), ("KPI_ACC_OPEN", "TK", "-"));

        Assert.Equal((1, 1), (result.Committed, result.Skipped));
        Assert.Equal((50m, TargetValueSources.Suggested), await StoredAsync(f, row));
    }

    [Fact]
    public async Task PreviewAsync_ZeroForAKpiWithNoNumberYet_IsAnUpdate_AsTheCommitWritesIt()
    {
        var f = await CreateAsync();
        await AddBranchYearAsync(f, "KPI_RISK_SEVERE", 0m, TargetValueSources.Empty);
        using var file = BuildWorkbook(2026, ("KPI_RISK_SEVERE", "vụ", "0"));

        var preview = await f.Service.PreviewAsync(f.BranchId, 2026, "giao.xlsx", file, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal("UPDATE", Assert.Single(preview.Rows).Action);
    }

    [Fact]
    public async Task PreviewAsync_MonthsTypedUnderAProposedQuarter_CountAsTypedNumbers()
    {
        var f = await CreateAsync();
        var row = await AddBranchYearAsync(f, "KPI_ACC_OPEN", 50m, TargetValueSources.Suggested);
        var quarter = await AddBelowAsync(f, row, TargetSplitDimension.Period, 15m, TargetValueSources.Suggested);
        await AddBelowAsync(f, quarter, TargetSplitDimension.Period, 5m, null);
        using var file = BuildWorkbook(2026, ("KPI_NEW_CUST", "KH", "1200"));

        var preview = await f.Service.PreviewAsync(f.BranchId, 2026, "giao.xlsx", file, Guid.NewGuid(), CancellationToken.None);

        Assert.True(Assert.Single(preview.KpisNotInFile).HasTypedNumbers);
    }

    [Fact]
    public async Task CommitAsync_NumberOfAKpiThatDoesNotAddUp_IsRepeatedInItsQuarters()
    {
        var f = await CreateAsync();
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Code == "KPI_NEW_CUST")).AggregationType = KpiAggregationType.NoAggregation;
        var row = await AddBranchYearAsync(f, "KPI_NEW_CUST", 1000m, TargetValueSources.User);
        var quarter = await AddBelowAsync(f, row, TargetSplitDimension.Period, 1000m, null);

        await CommitRowsAsync(f, false, ("KPI_NEW_CUST", "KH", "1200.0000"));

        Assert.Equal((1200m, TargetValueSources.Imported), await StoredAsync(f, row));
        Assert.Equal(1200m, (await StoredAsync(f, quarter)).Value);
    }

    [Fact]
    public async Task PreviewAsync_TemplateDownloadedWithTheOldWording_IsStillRead()
    {
        var f = await CreateAsync();
        using var workbook = new XLWorkbook(FilledTemplate(2026, ("KPI_NEW_CUST", "KH", 1200)));
        var sheet = workbook.Worksheet(BranchYearTargetTemplateWriter.InputSheetName);
        sheet.Cell(1, 1).Value = "Chỉ tiêu hội sở giao năm 2026";
        sheet.Cell(3, 1).Value = "Điền cột vàng: số tổng của cả chi nhánh. Hội sở không giao KPI nào thì để trống.";
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var preview = await f.Service.PreviewAsync(f.BranchId, 2026, "mau.xlsx", stream, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(1200m, Assert.Single(preview.Rows).Value);
    }
}
