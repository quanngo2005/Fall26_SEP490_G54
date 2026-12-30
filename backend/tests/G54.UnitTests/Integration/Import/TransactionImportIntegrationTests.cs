using System.Net;
using System.Text.Json;
using G54.DAL.Entities;
using G54.UnitTests.Import;
using Microsoft.EntityFrameworkCore;
using static G54.UnitTests.Integration.Import.XlsxBuilder;

namespace G54.UnitTests.Integration.Import;

/// <summary>
/// Core Banking transaction import (<c>POST /transaction-imports</c>) over HTTP against PostgreSQL.
/// Plan: docs/plans/IMPORT_INTEGRATION_TEST_PLAN.md section B. Seeded employees NV001-NV021 and the product catalog
/// (WorkType.ProductCode) come from the demo seed. Built files use per-test transaction codes in the seeded 2026
/// periods (the API's fixed business date is 31/10/2026); a test that changes a shared period restores it in <c>finally</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TransactionImportIntegrationTests(ImportApiFixture api) : IClassFixture<ImportApiFixture>
{
    private const string Admin = "NV013";
    private const string Staff = "NV004";
    private const string Url = "/transaction-imports";

    private static string NewCode(string tag = "") => $"IT{tag}{Guid.NewGuid():N}"[..16].ToUpperInvariant();

    private static List<JsonElement> Errors(ApiResult result) =>
        [.. result.Data.GetProperty("errors").EnumerateArray().OrderBy(e => e.GetProperty("row").GetInt32())];

    private Task<ImportedTransaction?> StoredAsync(string code) =>
        api.QueryAsync(db => db.ImportedTransactions.AsNoTracking().Include(t => t.Employee).SingleOrDefaultAsync(t => t.TransactionCode == code));

    // B1 + B2 + B3 (one test: the sample's codes are fixed, so import and re-import must run in this order)
    [ImportIntegrationFact]
    public async Task B1_Sample_Imports19Flags4StoresValuesThenReimportIsAllDuplicates()
    {
        await api.SetEmployeeStatusAsync("NV006", EmployeeStatus.Terminated);
        await api.SetPeriodStatusAsync(ImportApiFixture.September, PeriodStatus.Locked);
        try
        {
            await ImportSampleAsync();
        }
        finally
        {
            await api.SetPeriodStatusAsync(ImportApiFixture.September, PeriodStatus.Open);
        }
    }

    private async Task ImportSampleAsync()
    {
        var sample = SampleFiles.Read(SampleFiles.Transactions);

        var result = await api.PostFileAsync(Url, sample, Admin, "06_Giao_dich.xlsx");

        api.AssertStatus(result, HttpStatusCode.Created);
        Assert.Equal(23, result.Data.GetProperty("totalRows").GetInt32());
        Assert.Equal(19, result.Data.GetProperty("importedRows").GetInt32());
        Assert.Equal(1, result.Data.GetProperty("reviewRows").GetInt32());
        Assert.Equal(4, result.Data.GetProperty("errorRows").GetInt32());
        var errors = Errors(result);
        Assert.Equal([20, 22, 23, 24], errors.Select(e => e.GetProperty("row").GetInt32()));
        Assert.Equal(["DUPLICATE_IN_FILE", "EMPLOYEE_NOT_FOUND", "INVALID_VALUE", "EMPLOYEE_TERMINATED"],
            errors.Select(e => e.GetProperty("code").GetString()));
        Assert.Equal("Mã giao dịch*", errors[0].GetProperty("field").GetString());
        Assert.Equal("Số tiền (VND)*", errors[2].GetProperty("field").GetString());

        // B2: stored values and the batch listings
        var stored = await StoredAsync("TXS0001");
        Assert.NotNull(stored);
        Assert.Equal(new DateOnly(2026, 10, 1), stored.TransactionDate);
        Assert.Equal(1000000m, stored.Amount);
        Assert.Equal("KHS001", stored.CustomerCode);
        Assert.Equal("NV001", stored.Employee.EmployeeCode);
        var batchId = result.Data.GetProperty("id").GetGuid();
        var filtered = await api.SendAsync(HttpMethod.Get, $"{Url}/{batchId}/transactions?employeeCode=NV012&pageSize=50", Admin);
        api.AssertStatus(filtered, HttpStatusCode.OK);
        Assert.Equal(["TXS0012", "TXS0013", "TXS0014"],
            filtered.Data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("transactionCode").GetString()));
        var listedErrors = await api.SendAsync(HttpMethod.Get, $"{Url}/{batchId}/errors", Admin);
        Assert.Equal(4, listedErrors.Data.GetProperty("totalCount").GetInt32());

        // B3: the same file again
        var again = await api.PostFileAsync(Url, sample, Admin, "06_Giao_dich.xlsx");
        api.AssertStatus(again, HttpStatusCode.Created);
        Assert.Equal(0, again.Data.GetProperty("importedRows").GetInt32());
        Assert.Equal(19, again.Data.GetProperty("duplicateRows").GetInt32());
        Assert.Equal(19, await api.QueryAsync(db => db.ImportedTransactions.CountAsync(t => t.TransactionCode.StartsWith(TransactionSampleWorkbook.CodePrefix))));
    }

    // B4
    [ImportIntegrationFact]
    public async Task B4_SameCodeWithDifferentAmount_IsConflictingDuplicateAndKeepsTheFirstRow()
    {
        var code = NewCode();
        api.AssertStatus(await api.PostFileAsync(Url, Transactions(Tx(code, "05/10/2026", "NV001", "DEPOSIT", 100m)), Admin), HttpStatusCode.Created);

        var result = await api.PostFileAsync(Url, Transactions(Tx(code, "05/10/2026", "NV001", "DEPOSIT", 200m)), Admin);

        api.AssertStatus(result, HttpStatusCode.Created);
        Assert.Equal("CONFLICTING_DUPLICATE", Assert.Single(Errors(result)).GetProperty("code").GetString());
        Assert.Equal(100m, (await StoredAsync(code))!.Amount);
    }

    // B5: existing codes are matched with upper() on PostgreSQL; a code in another case is not a new row
    [ImportIntegrationFact]
    public async Task B5_CodeInAnotherCase_IsTheSameTransaction()
    {
        var code = NewCode();
        var legacy = code.ToLowerInvariant();
        await api.WithDbAsync(async db =>
        {
            var admin = await db.Accounts.Where(a => a.Employee.EmployeeCode == Admin).Select(a => a.Id).SingleAsync();
            var nv001 = await db.Employees.Where(e => e.EmployeeCode == "NV001").Select(e => e.Id).SingleAsync();
            var batch = new ImportBatch { Id = Guid.NewGuid(), FileName = "legacy.xlsx", ImportedBy = admin, ImportedAt = DateTimeOffset.UtcNow, TotalRows = 1, ImportedRows = 1 };
            batch.Transactions.Add(new ImportedTransaction
            {
                Id = Guid.NewGuid(),
                ImportBatchId = batch.Id,
                TransactionCode = legacy, // stored before codes were upper-cased
                EmployeeId = nv001,
                ProductCode = "DEPOSIT",
                TransactionDate = new DateOnly(2026, 10, 5),
                Amount = 100m,
                CustomerCode = "KH1",
            });
            db.ImportBatches.Add(batch);
            await db.SaveChangesAsync();
        });

        var same = await api.PostFileAsync(Url, Transactions(Tx(code, "05/10/2026", "NV001", "DEPOSIT", 100m)), Admin);
        var different = await api.PostFileAsync(Url, Transactions(Tx(code, "05/10/2026", "NV001", "DEPOSIT", 999m)), Admin);

        api.AssertStatus(same, HttpStatusCode.Created);
        Assert.Equal(1, same.Data.GetProperty("duplicateRows").GetInt32());
        Assert.Equal("CONFLICTING_DUPLICATE", Assert.Single(Errors(different)).GetProperty("code").GetString());
        Assert.Equal(1, await api.QueryAsync(db => db.ImportedTransactions.CountAsync(t => t.TransactionCode == code || t.TransactionCode == legacy)));
    }

    // B6
    [ImportIntegrationFact]
    public async Task B6_LegacyEnglishHeaders_ImportWithoutCustomerCode()
    {
        var code = NewCode();
        var file = Build(
            ["transaction_code", "employee_code", "product_code", "transaction_date", "amount", "denominator", "refer_employee_code"],
            [code.ToLowerInvariant(), "NV002", "TRANSFER", "2026-10-07", 3500000m, null, null]);

        var result = await api.PostFileAsync(Url, file, Admin);

        api.AssertStatus(result, HttpStatusCode.Created);
        Assert.Equal(1, result.Data.GetProperty("importedRows").GetInt32());
        var stored = await StoredAsync(code); // stored upper-cased
        Assert.NotNull(stored);
        Assert.Null(stored.CustomerCode);
        Assert.Equal(new DateOnly(2026, 10, 7), stored.TransactionDate);
    }

    // B7
    [ImportIntegrationFact]
    public async Task B7_DateAndAmountCells_RealDateTextDateAndFormattedAmountsParseTheSame()
    {
        var realDate = NewCode("A");
        var textDate = NewCode("B");
        var dayFirst = NewCode("C");
        var commaAmount = NewCode("D");
        var badAmount = NewCode("E");
        var badDate = NewCode("F");
        var file = Transactions(
            Tx(realDate, new DateTime(2026, 10, 5), "NV001", "DEPOSIT", 15000000m),
            Tx(textDate, "05/10/2026", "NV001", "DEPOSIT", "15.000.000"),
            Tx(dayFirst, "09/10/2026", "NV001", "DEPOSIT", "1"),
            Tx(commaAmount, "2026-10-05", "NV001", "DEPOSIT", "15,000,000"),
            Tx(badAmount, "05/10/2026", "NV001", "DEPOSIT", "abc"),
            Tx(badDate, "31/02/2026", "NV001", "DEPOSIT", 1m));

        var result = await api.PostFileAsync(Url, file, Admin);

        api.AssertStatus(result, HttpStatusCode.Created);
        Assert.Equal(4, result.Data.GetProperty("importedRows").GetInt32());
        Assert.Equal(new DateOnly(2026, 10, 5), (await StoredAsync(realDate))!.TransactionDate);
        Assert.Equal(new DateOnly(2026, 10, 5), (await StoredAsync(textDate))!.TransactionDate);
        // dd/MM, never MM/dd (10/05 became 09/10: May is past its auto-lock on the business date, N21).
        Assert.Equal(new DateOnly(2026, 10, 9), (await StoredAsync(dayFirst))!.TransactionDate);
        Assert.Equal(15000000m, (await StoredAsync(textDate))!.Amount);
        Assert.Equal(15000000m, (await StoredAsync(commaAmount))!.Amount);
        var errors = Errors(result);
        Assert.Equal(["Số tiền (VND)*", "Ngày GD*"], errors.Select(e => e.GetProperty("field").GetString()));
        Assert.All(errors, e => Assert.Equal("INVALID_VALUE", e.GetProperty("code").GetString()));
    }

    // B8: a row is kept for review when ANY month, quarter or year containing its date is LOCKED or CLOSED. The seeded
    // October 2026 < Q4 < 2026 are used; September (Q3) is outside the month and the quarter.
    [ImportIntegrationTheory]
    [InlineData(PeriodType.Month, PeriodStatus.Locked, true)]
    [InlineData(PeriodType.Quarter, PeriodStatus.Locked, true)]
    [InlineData(PeriodType.Year, PeriodStatus.Locked, true)]
    [InlineData(PeriodType.Month, PeriodStatus.Closed, true)]
    [InlineData(PeriodType.Year, PeriodStatus.Closed, true)]
    [InlineData(PeriodType.Quarter, PeriodStatus.InReview, false)]
    [InlineData(PeriodType.Month, PeriodStatus.Open, false)]
    public async Task B8_PeriodLock_EachPeriodTypeSendsRowsInsideItToReview(PeriodType lockedType, PeriodStatus status, bool review)
    {
        var periodId = lockedType switch
        {
            PeriodType.Month => ImportApiFixture.October,
            PeriodType.Quarter => ImportApiFixture.Q4,
            _ => ImportApiFixture.Year2026,
        };
        var inside = NewCode("I");
        var outsideQuarter = NewCode("O");
        await api.SetPeriodStatusAsync(periodId, status);
        try
        {
            var result = await api.PostFileAsync(Url, Transactions(
                Tx(inside, "15/10/2026", "NV001", "DEPOSIT", 1m),
                Tx(outsideQuarter, "15/09/2026", "NV001", "DEPOSIT", 1m)), Admin);

            api.AssertStatus(result, HttpStatusCode.Created);
            Assert.Empty(Errors(result));
            Assert.Equal(review ? TransactionReviewReason.LockedPeriod : null, (await StoredAsync(inside))!.ReviewReason);
            // September is outside the month and quarter; only a locked/closed year also covers it.
            var yearLocked = lockedType == PeriodType.Year && review;
            Assert.Equal(yearLocked ? TransactionReviewReason.LockedPeriod : null, (await StoredAsync(outsideQuarter))!.ReviewReason);
        }
        finally
        {
            await api.SetPeriodStatusAsync(periodId, PeriodStatus.Open);
        }
    }

    // N21: August 2026 is past its autoLockAt on the business date (31/08 + 60 days < 31/10). Even reopened, its row is
    // stored for review without credit, and the period ends up locked by the system.
    [ImportIntegrationFact]
    public async Task B8b_OverduePeriodStillOpen_KeepsTheRowForReview()
    {
        var august = await api.QueryAsync(db => db.EvaluationPeriods
            .Where(p => p.PeriodType == PeriodType.Month && p.StartDate == new DateOnly(2026, 8, 1)).Select(p => p.Id).SingleAsync());
        await api.SetPeriodStatusAsync(august, PeriodStatus.Open);
        var code = NewCode("D");

        var result = await api.PostFileAsync(Url, Transactions(Tx(code, "15/08/2026", "NV001", "DEPOSIT", 1m)), Admin);

        api.AssertStatus(result, HttpStatusCode.Created);
        Assert.Equal(1, result.Data.GetProperty("reviewRows").GetInt32());
        var stored = (await StoredAsync(code))!;
        Assert.Equal((TransactionReviewReason.LockedPeriod, TransactionReviewStatus.Waiting), (stored.ReviewReason, stored.ReviewStatus));
        Assert.Equal(PeriodStatus.Locked, await api.QueryAsync(db => db.EvaluationPeriods.Where(p => p.Id == august).Select(p => p.Status).SingleAsync()));
    }

    // B9
    [ImportIntegrationFact]
    public async Task B9_ProductCatalogAndReferEmployee_AreValidated()
    {
        var unknownProduct = NewCode("P");
        var unknownRefer = NewCode("R");
        var validRefer = NewCode("V");
        var file = Transactions(
            Tx(unknownProduct, "05/10/2026", "NV001", "LOAN", 1m),
            Tx(unknownRefer, "05/10/2026", "NV001", "DEPOSIT", 1m, refer: "NV999"),
            Tx(validRefer, "05/10/2026", "NV001", "deposit", 1m, refer: "nv002"));

        var result = await api.PostFileAsync(Url, file, Admin);

        api.AssertStatus(result, HttpStatusCode.Created);
        Assert.Equal(["PRODUCT_NOT_FOUND", "REFER_EMPLOYEE_NOT_FOUND"], Errors(result).Select(e => e.GetProperty("code").GetString()));
        var stored = await StoredAsync(validRefer);
        Assert.NotNull(stored);
        Assert.Equal("NV002", stored.ReferEmployeeCode);
        Assert.Equal("DEPOSIT", stored.ProductCode);
    }

    // B10
    [ImportIntegrationFact]
    public async Task B10_ParallelImportsOfOverlappingCodes_StoreEachCodeOnce()
    {
        var codes = Enumerable.Range(0, 30).Select(i => NewCode($"{i:D2}")).ToList();
        var rows = codes.Select(c => Tx(c, "05/10/2026", "NV001", "DEPOSIT", 1m)).ToArray();
        var first = Transactions(rows[..20]);
        var second = Transactions(rows[10..]);

        var results = await Task.WhenAll(
            api.PostFileAsync(Url, first, Admin),
            api.PostFileAsync(Url, second, Admin),
            api.PostFileAsync(Url, first, Admin));

        foreach (var r in results)
        {
            api.AssertStatus(r, HttpStatusCode.Created);
            Assert.Equal(0, r.Data.GetProperty("errorRows").GetInt32());
        }

        Assert.Equal(30, results.Sum(r => r.Data.GetProperty("importedRows").GetInt32()));
        Assert.Equal(30, await api.QueryAsync(db => db.ImportedTransactions.CountAsync(t => codes.Contains(t.TransactionCode))));
    }

    // B11
    [ImportIntegrationFact]
    public async Task B11_LimitsAuthAndHistoryPaging()
    {
        var file = Transactions(Tx(NewCode(), "05/10/2026", "NV001", "DEPOSIT", 1m));
        api.AssertStatus(await api.PostFileAsync(Url, file, null), HttpStatusCode.Unauthorized);
        api.AssertStatus(await api.PostFileAsync(Url, file, Staff), HttpStatusCode.Forbidden);

        var tooMany = Transactions([.. Enumerable.Range(0, 5001).Select(i => Tx($"MAX{i}", "05/10/2026", "NV001", "DEPOSIT", 1m))]);
        var limit = await api.PostFileAsync(Url, tooMany, Admin);
        api.AssertStatus(limit, HttpStatusCode.BadRequest);
        Assert.False(await api.QueryAsync(db => db.ImportedTransactions.AnyAsync(t => t.TransactionCode == "MAX0")));

        var missingColumn = Build(["Mã giao dịch*", "Mã NV*"], ["X", "NV001"]);
        var missing = await api.PostFileAsync(Url, missingColumn, Admin);
        api.AssertStatus(missing, HttpStatusCode.BadRequest);
        Assert.Equal("IMPORT_INVALID_FILE", missing.ErrorCode);

        var history = await api.SendAsync(HttpMethod.Get, $"{Url}?page=0&pageSize=500", Admin);
        api.AssertStatus(history, HttpStatusCode.OK);
        Assert.Equal(1, history.Data.GetProperty("page").GetInt32());
        Assert.Equal(200, history.Data.GetProperty("pageSize").GetInt32());

        using var template = await api.GetRawAsync($"{Url}/template", Admin);
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        api.AssertStatus(await api.SendAsync(HttpMethod.Get, $"{Url}/{Guid.NewGuid()}", Admin), HttpStatusCode.NotFound);
    }
}
