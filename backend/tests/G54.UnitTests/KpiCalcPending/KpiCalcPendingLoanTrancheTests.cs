#if KPI_CALC_PENDING
// KPI-CALC spec §6, §9, §11.1 and §11.2 / C-04, T04, X10, P0-07 (Phase 3).
using System.Globalization;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

public sealed class KpiCalcPendingLoanTrancheTests
{
    private static readonly int[] Years = [2026, 2027];

    [Fact]
    public async Task DoneLoanWorkAcceptsSecondTrancheInItsOwnYear()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var rm = new Employee
        {
            Id = Guid.NewGuid(), EmployeeCode = "RM", FullName = "RM", Email = "rm@example.test",
            DepartmentId = Guid.NewGuid(), JobPositionId = Guid.NewGuid(), Status = EmployeeStatus.Active,
        };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(), Code = "KPI_DIRECT_LOAN_DISB", Name = "Direct disbursement", Unit = "VND",
            AggregationType = KpiAggregationType.Sum, ConversionBasis = KpiValueSource.Amount,
            Direction = KpiDirection.HigherBetter, Status = KpiStatus.Active,
        };
        var loanType = new WorkType
        {
            Id = Guid.NewGuid(), Code = "LOAN", Name = "Loan", ProductCode = "LOAN", Status = RecordStatus.Active,
        };
        var work = new Work
        {
            Id = Guid.NewGuid(), WorkTypeId = loanType.Id, AssigneeEmployeeId = rm.Id, CreatedBy = rm.Id,
            Code = "LOAN-1", Title = "Loan with two tranches", Status = WorkStatus.InProgress,
            Priority = WorkPriority.Medium, TargetValue = 3_000_000_000m,
        };
        db.AddRange(rm, kpi, loanType, work, new WorkTypeKpi
        {
            Id = Guid.NewGuid(), WorkTypeId = loanType.Id, KpiDefinitionId = kpi.Id,
            IsRequired = true, Multiplier = 1m, EffectiveFrom = new DateOnly(2026, 1, 1),
        });
        var years = Years.Select(year => new EvaluationPeriod
        {
            Id = Guid.NewGuid(), Code = year.ToString(CultureInfo.InvariantCulture),
            Name = year.ToString(CultureInfo.InvariantCulture), PeriodType = PeriodType.Year,
            StartDate = new DateOnly(year, 1, 1), EndDate = new DateOnly(year, 12, 31), Status = PeriodStatus.Open,
        }).ToArray();
        var targets = years.Select(year => new TargetAssignment
        {
            Id = Guid.NewGuid(), EmployeeId = rm.Id, KpiDefinitionId = kpi.Id, EvaluationPeriodId = year.Id,
            Version = 1, TargetValue = 3_000_000_000m, Status = TargetAssignmentStatus.Active, EffectiveFrom = year.StartDate,
        }).ToArray();
        db.EvaluationPeriods.AddRange(years);
        db.TargetAssignments.AddRange(targets);
        await db.SaveChangesAsync();

        var december = new DateOnly(2026, 12, 29);
        await ImportTrancheAsync(db, rm.Id, "DEC-1", december, 1_000_000_000m);
        var first = await ServiceAt(db, december).AddAsync(work.Id, rm.Id, new AddWorkTransactionsRequestDto(["DEC-1"]));
        Assert.Equal("MATCHED", Assert.Single(first.Items).Status);
        Assert.Equal("DONE", first.WorkStatus);

        var january = new DateOnly(2027, 1, 10);
        await ImportTrancheAsync(db, rm.Id, "JAN-2", january, 800_000_000m);
        db.SavingChanges += (_, _) => Assert.Equal(WorkStatus.Done, work.Status);
        var second = await ServiceAt(db, january).AddAsync(work.Id, rm.Id, new AddWorkTransactionsRequestDto(["JAN-2"]));

        Assert.Equal("MATCHED", Assert.Single(second.Items, item => item.TransactionCode == "JAN-2").Status);
        var persistedWork = await db.Works.AsNoTracking().SingleAsync();
        Assert.Equal(work.Id, persistedWork.Id);
        Assert.Equal(WorkStatus.Done, persistedWork.Status);
        var ledger = await db.ActualProgresses.AsNoTracking().OrderBy(row => row.ProgressDate).ToListAsync();
        Assert.Collection(ledger,
            row => Assert.Equal((targets[0].Id, december, 1_000_000_000m), (row.TargetAssignmentId, row.ProgressDate, row.Value)),
            row => Assert.Equal((targets[1].Id, january, 800_000_000m), (row.TargetAssignmentId, row.ProgressDate, row.Value)));
    }

    private static WorkTransactionService ServiceAt(AppDbContext db, DateOnly date) =>
        new(db, new FixedClock(new DateTimeOffset(date.ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero)));

    private static async Task ImportTrancheAsync(AppDbContext db, Guid rmId, string code, DateOnly date, decimal value)
    {
        db.ImportedTransactions.Add(new ImportedTransaction
        {
            Id = Guid.NewGuid(), EmployeeId = rmId, ProductCode = "LOAN", TransactionCode = code,
            TransactionDate = date, Amount = value,
            ImportBatch = new ImportBatch { Id = Guid.NewGuid(), FileName = code + ".xlsx", ImportedBy = rmId },
        });
        await db.SaveChangesAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
#endif
