using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>
/// A department on 20/11/2026 whose year was sent: two SUM KPIs, two employees with 8 a month and 5 done in November.
/// Someone who joined in November has no target yet.
/// </summary>
public abstract class SentYearTests : IDisposable
{
    private protected static readonly CancellationToken Ct = CancellationToken.None;
    private protected static readonly Guid User = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 3, 0, 0, TimeSpan.Zero);

    private protected readonly AppDbContext db;
    private protected readonly RecordingNotifier notifier = new();
    private protected readonly EmployeePeriodService service;
    private protected readonly Department department;
    private protected readonly Employee branchManager, giver, colleague, joiner;
    private protected readonly KpiDefinition customers, cards;
    private protected readonly List<EvaluationPeriod> quarters = [], months = [];
    private protected readonly EvaluationPeriod year;

    private protected SentYearTests()
    {
        db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        service = NewService(admin: true);

        var branch = new Department { Id = Guid.NewGuid(), Code = "CN", Name = "Chi nhánh", LevelType = DepartmentLevelType.Branch, Status = RecordStatus.Active };
        department = new Department { Id = Guid.NewGuid(), Code = "PGD", Name = "PGD Hàng Đậu", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch.Id, Status = RecordStatus.Active };
        var group = new KpiGroup { Id = Guid.NewGuid(), Code = "KD", Name = "Kinh doanh" };
        customers = Kpi("KPI_NEW_CUST", group);
        cards = Kpi("KPI_CARD_DEBIT", group);
        var sales = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "Sales", KpiDefinitions = [customers, cards] };
        var manager = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionCodes.BranchManager, Title = "BM" };
        branchManager = Person("NV001", branch.Id, manager);
        giver = Person("NV034", department.Id, sales);
        colleague = Person("NV032", department.Id, sales);
        joiner = Person("NV036", department.Id, sales);
        joiner.HireDate = new DateOnly(2026, 11, 10);
        year = Period("2026", PeriodType.Year, new DateOnly(2026, 1, 1), 12);
        for (var q = 0; q < 4; q++)
        {
            quarters.Add(Period($"2026-Q{q + 1}", PeriodType.Quarter, new DateOnly(2026, (q * 3) + 1, 1), 3));
        }

        for (var m = 1; m <= 12; m++)
        {
            months.Add(Period($"2026-{m:00}", PeriodType.Month, new DateOnly(2026, m, 1), 1));
        }

        db.AddRange(branch, department, group, customers, cards, sales, manager, branchManager, giver, colleague, joiner, year);
        db.AddRange(quarters);
        db.AddRange(months);
        foreach (var kpi in new[] { customers, cards })
        {
            var branchYear = Row(kpi, null, branch.Id, year, 192m, null);
            var deptYear = Row(kpi, null, department.Id, year, 192m, branchYear, TargetSplitDimension.Org);
            foreach (var employee in new[] { giver, colleague })
            {
                var own = Row(kpi, employee.Id, null, year, 96m, deptYear, TargetSplitDimension.Org);
                for (var q = 0; q < 4; q++)
                {
                    var quarter = Row(kpi, employee.Id, null, quarters[q], 24m, own, TargetSplitDimension.Period);
                    for (var j = 0; j < 3; j++)
                    {
                        var month = Row(kpi, employee.Id, null, months[(q * 3) + j], 8m, quarter, TargetSplitDimension.Period);
                        if ((q * 3) + j == 10)
                        {
                            db.Add(new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = month.Id, ProgressDate = new DateOnly(2026, 11, 12), Value = 5m, Status = ActualProgressStatus.Valid });
                        }
                    }
                }
            }
        }

        db.SaveChanges();
        db.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        db.Dispose();
        GC.SuppressFinalize(this);
    }

    private protected EmployeePeriodService NewService(bool admin, DateTimeOffset? now = null) =>
        new(new UnitOfWork(db), new AllocationPermissions(admin), new TargetChangeLogService(db, new FixedTime(now)), notifier,
            new WeekdayWorkingDayCalendar(), Options.Create(new SystemParametersOptions()), new FixedTime(now));

    private protected decimal Value(Employee employee, EvaluationPeriod period) => db.TargetAssignments.AsNoTracking()
        .Single(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == customers.Id && t.EvaluationPeriodId == period.Id).TargetValue;

    private protected async Task SetStatusAsync(Employee employee, EmployeeStatus status)
    {
        (await db.Employees.SingleAsync(e => e.Id == employee.Id)).Status = status;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    /// <summary>A secondary target of the running quarter.</summary>
    private protected async Task AddSecondaryAsync(Employee employee, decimal value)
    {
        var deptYear = await db.TargetAssignments.SingleAsync(t => t.DepartmentId == department.Id && t.KpiDefinitionId == customers.Id);
        var own = Row(customers, employee.Id, null, year, value, deptYear, TargetSplitDimension.Org);
        own.TargetKind = TargetKinds.Secondary;
        foreach (var quarter in quarters)
        {
            Row(customers, employee.Id, null, quarter, quarter == quarters[3] ? value : 0m, own, TargetSplitDimension.Period).TargetKind = TargetKinds.Secondary;
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    private protected TargetAssignment Row(
        KpiDefinition kpi, Guid? employeeId, Guid? departmentId, EvaluationPeriod period, decimal value, TargetAssignment? parent, TargetSplitDimension? split = null)
    {
        var row = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            KpiDefinitionId = kpi.Id,
            EmployeeId = employeeId,
            DepartmentId = departmentId,
            EvaluationPeriodId = period.Id,
            ParentAssignmentId = parent?.Id,
            SplitDimension = split,
            TargetValue = value,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = period.StartDate,
        };
        db.Add(row);
        return row;
    }

    private protected static KpiDefinition Kpi(string code, KpiGroup group) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        Unit = "KH",
        AggregationType = KpiAggregationType.Sum,
        Direction = KpiDirection.HigherBetter,
        KpiGroup = group,
    };

    private protected static Employee Person(string code, Guid departmentId, JobPosition position) => new()
    {
        Id = Guid.NewGuid(),
        EmployeeCode = code,
        FullName = code,
        Email = $"{code}@bpms.test",
        DepartmentId = departmentId,
        JobPosition = position,
        Status = EmployeeStatus.Active,
    };

    private static EvaluationPeriod Period(string code, PeriodType type, DateOnly start, int length) => new()
    {
        Id = Guid.NewGuid(),
        Code = code,
        Name = code,
        PeriodType = type,
        Status = PeriodStatus.Open,
        StartDate = start,
        EndDate = start.AddMonths(length).AddDays(-1),
    };

    private protected sealed class FixedTime(DateTimeOffset? now = null) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now ?? Now;
    }
}
