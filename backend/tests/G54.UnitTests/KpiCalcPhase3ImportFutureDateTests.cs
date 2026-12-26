using ClosedXML.Excel;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Extensions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>KPI-CALC P3D-03 (F3): an import rejects each row dated after the business date and keeps the valid rest.</summary>
public sealed class KpiCalcPhase3ImportFutureDateTests
{
    private static readonly DateOnly BusinessDate = new(2027, 1, 18);
    private static readonly string[] Header =
        ["transaction_code", "employee_code", "product_code", "transaction_date", "amount", "denominator", "refer_employee_code"];

    [Fact]
    public async Task P3D03_T01_HundredRowsWithTwoFutureRows_ImportsNinetyEightAndReportsTwoRowErrors()
    {
        var (db, service) = Create();
        var rows = Enumerable.Range(1, 100)
            .Select(i => new object?[]
            {
                $"F3-{i:000}", "E001", "CARD",
                i is 40 or 77 ? new DateTime(2027, 2, 15) : new DateTime(2027, 1, 17),
                10m, null, null,
            })
            .ToArray();
        using var file = Workbook(rows);

        var result = await service.ImportAsync("future.xlsx", file, Guid.NewGuid());

        Assert.Equal(98, result.ImportedRows);
        Assert.Equal(2, result.ErrorRows);
        Assert.All(result.Errors!, e => Assert.Equal(ErrorCodes.FutureTransactionDate, e.Code));
        Assert.Equal([41, 78], result.Errors!.Select(e => e.Row).Order().ToArray());
        Assert.Equal(98, await db.ImportedTransactions.CountAsync());
        Assert.False(await db.ImportedTransactions.AnyAsync(t => t.TransactionDate > BusinessDate));
        Assert.Empty(await db.ActualProgresses.ToListAsync());
    }

    [Fact]
    public async Task P3D03_T02_BusinessDateItselfIsAcceptedAndTheNextDayIsRejected()
    {
        var (db, service) = Create();
        using var file = Workbook(
            ["ON-CUTOFF", "E001", "CARD", BusinessDate.ToDateTime(TimeOnly.MinValue), 10m, null, null],
            ["NEXT-DAY", "E001", "CARD", BusinessDate.AddDays(1).ToDateTime(TimeOnly.MinValue), 10m, null, null]);

        var result = await service.ImportAsync("edge.xlsx", file, Guid.NewGuid());

        Assert.Equal(1, result.ImportedRows);
        Assert.Equal(ErrorCodes.FutureTransactionDate, Assert.Single(result.Errors!).Code);
        Assert.Equal("ON-CUTOFF", (await db.ImportedTransactions.SingleAsync()).TransactionCode);
    }

    [Fact]
    public async Task P3D03_T03_At0030VietnamTimeTheBusinessDateIsAlreadyTheNextUtcDay()
    {
        // 17:30 UTC on 17 Jan is 00:30 on 18 Jan in Asia/Ho_Chi_Minh (UTC+7): the business date has already
        // rolled to the 18th even though the UTC calendar day has not.
        var time = new FixedClock(new DateTimeOffset(2027, 1, 17, 17, 30, 0, TimeSpan.Zero));
        var (db, service) = Create(time);

        using var pastFile = Workbook(["PAST", "E001", "CARD", new DateTime(2027, 1, 17), 10m, null, null]);
        var past = await service.ImportAsync("past.xlsx", pastFile, Guid.NewGuid());
        Assert.Equal(1, past.ImportedRows);
        Assert.Equal(0, past.ErrorRows);

        using var futureFile = Workbook(["FUTURE", "E001", "CARD", new DateTime(2027, 2, 15), 10m, null, null]);
        var future = await service.ImportAsync("future.xlsx", futureFile, Guid.NewGuid());
        Assert.Equal(0, future.ImportedRows);
        Assert.Equal(ErrorCodes.FutureTransactionDate, Assert.Single(future.Errors!).Code);
        Assert.Equal("PAST", (await db.ImportedTransactions.SingleAsync()).TransactionCode);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static (AppDbContext Db, TransactionImportService Service) Create(TimeProvider? time = null)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = new DateTimeOffset(2027, 1, 18, 3, 0, 0, TimeSpan.Zero);
        db.Employees.Add(new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "E001",
            FullName = "A",
            Email = "a@x.vn",
            DepartmentId = Guid.NewGuid(),
            JobPositionId = Guid.NewGuid(),
            Status = EmployeeStatus.Active,
            UpdatedAt = now,
            LastSyncAt = now,
        });
        db.WorkTypes.Add(new WorkType { Id = Guid.NewGuid(), Code = "WT_CARD", Name = "Card", ProductCode = "CARD", Status = RecordStatus.Active });
        db.SaveChanges();
        var service = new TransactionImportService(
            new UnitOfWork(db),
            time ?? new BusinessClockTimeProvider(BusinessDate),
            new ClosedXmlSheetReader(),
            Options.Create(new SystemParametersOptions()));
        return (db, service);
    }

    private static MemoryStream Workbook(params object?[][] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet();
        for (var c = 0; c < Header.Length; c++)
        {
            ws.Cell(1, c + 1).Value = Header[c];
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                if (rows[r][c] is { } v)
                {
                    ws.Cell(r + 2, c + 1).Value = XLCellValue.FromObject(v, System.Globalization.CultureInfo.InvariantCulture);
                }
            }
        }

        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }
}
