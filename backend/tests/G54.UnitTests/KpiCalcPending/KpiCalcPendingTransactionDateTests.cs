#if KPI_CALC_PENDING
// KPI-CALC spec §6, §9 and §11.2 / C-05 (Phase 3): reject future business dates at import.
using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcPendingTransactionDateTests
{
    [Fact]
    public async Task ImportRejectsFutureDateAndKeepsValidPastTransaction()
    {
        // 00:30 on 18 January in Asia/Ho_Chi_Minh, while UTC is still 17 January.
        var time = new FixedClock(new DateTimeOffset(2027, 1, 17, 17, 30, 0, TimeSpan.Zero));
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var rm = new Employee
        {
            Id = Guid.NewGuid(), EmployeeCode = "RM", FullName = "RM", Email = "rm@example.test",
            DepartmentId = Guid.NewGuid(), JobPositionId = Guid.NewGuid(), Status = EmployeeStatus.Active,
        };
        db.Employees.Add(rm);
        db.WorkTypes.Add(new WorkType { Id = Guid.NewGuid(), Code = "LOAN", Name = "Loan", ProductCode = "LOAN", Status = RecordStatus.Active });
        await db.SaveChangesAsync();
        var service = new TransactionImportService(new UnitOfWork(db), time, new ClosedXmlSheetReader(),
            Options.Create(new SystemParametersOptions()));

        using var pastFile = Workbook("PAST", new DateTime(2027, 1, 17));
        var past = await service.ImportAsync("past.xlsx", pastFile, rm.Id);
        Assert.Equal(1, past.ImportedRows);
        Assert.Equal(0, past.ErrorRows);
        Assert.Equal("PAST", (await db.ImportedTransactions.SingleAsync()).TransactionCode);
        var ledgerCount = await db.ActualProgresses.CountAsync();

        using var futureFile = Workbook("FUTURE", new DateTime(2027, 2, 15));
        var future = await service.ImportAsync("future.xlsx", futureFile, rm.Id);
        Assert.Equal(0, future.ImportedRows);
        Assert.Equal(1, future.ErrorRows);
        Assert.Equal("transaction_date", Assert.Single(future.Errors!).Field);
        Assert.Equal("PAST", (await db.ImportedTransactions.SingleAsync()).TransactionCode);
        Assert.Equal(ledgerCount, await db.ActualProgresses.CountAsync());
    }

    private static MemoryStream Workbook(string code, DateTime date)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet();
        string[] headers = ["transaction_code", "employee_code", "product_code", "transaction_date", "amount"];
        for (var column = 0; column < headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        sheet.Cell(2, 1).Value = code;
        sheet.Cell(2, 2).Value = "RM";
        sheet.Cell(2, 3).Value = "LOAN";
        sheet.Cell(2, 4).Value = date;
        sheet.Cell(2, 5).Value = 100m;
        var stream = new MemoryStream();
        book.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
#endif
