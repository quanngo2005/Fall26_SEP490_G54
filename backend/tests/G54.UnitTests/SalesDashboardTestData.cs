using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

internal sealed class SalesDashboardTestData : IDisposable
{
    public SalesDashboardTestData(DateTimeOffset? now = null, bool confirmSources = true)
    {
        Now = now ?? new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);
        Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var branch = new Department { Id = Guid.NewGuid(), Code = "BR", Name = "Branch", LevelType = DepartmentLevelType.Branch };
        var department = new Department { Id = Guid.NewGuid(), Code = "SALES", Name = "Sales office", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch.Id };
        Db.AddRange(branch, department);
        Employee = AddEmployee(JobPositionCodes.Sales, department);
        OtherEmployee = AddEmployee("QA", department);
        Account = AddAccount(Employee);
        if (confirmSources)
        {
            Batch(ImportFileType.Transaction, Today.AddDays(-1), branch.Id);
            Batch(ImportFileType.ServiceRating, Today.AddDays(-1), branch.Id);
        }

        Month = Period(new(2026, 12, 1), new(2026, 12, 31));
        Service = new MyDashboardService(Db, new WeekdayWorkingDayCalendar(),
            new PerformanceScoreFormula(), new FixedTimeProvider(Now), new LiveSystemParametersOptions(Parameters));
    }

    public DateTimeOffset Now { get; }
    public DateOnly Today => DateOnly.FromDateTime(Now.UtcDateTime);
    public AppDbContext Db { get; }
    public MyDashboardService Service { get; }
    public SystemParameterStore Parameters { get; } = new();
    public Employee Employee { get; }
    public Employee OtherEmployee { get; }
    public Account Account { get; }
    public EvaluationPeriod Month { get; }

    public void Batch(ImportFileType type, DateOnly? through, Guid? departmentId, int errorRows = 0) =>
        Db.Add(new ImportBatch
        {
            Id = Guid.NewGuid(),
            FileType = type,
            FileName = "test.xlsx",
            ImportedAt = Now,
            ErrorRows = errorRows,
            DataCompleteThrough = through,
            CoveredDepartmentId = departmentId,
        });

    public Account AddAccount(Employee employee)
    {
        var account = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = employee.Id,
            Username = employee.EmployeeCode,
            PasswordHash = "fixture",
        };
        Db.Add(account);
        return account;
    }

    private Employee AddEmployee(string position, Department department)
    {
        var job = new JobPosition { Id = Guid.NewGuid(), Code = position, Title = position };
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = position,
            FullName = position,
            Email = $"{position}@example.test",
            JobPositionId = job.Id,
            DepartmentId = department.Id,
            Status = EmployeeStatus.Active,
        };
        Db.AddRange(job, employee);
        return employee;
    }

    public EvaluationPeriod Period(DateOnly start, DateOnly end, PeriodType type = PeriodType.Month)
    {
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Name = $"{start:yyyy-MM}",
            Code = $"{start:yyyy-MM}",
            StartDate = start,
            EndDate = end,
            PeriodType = type,
        };
        Db.Add(period);
        return period;
    }

    public KpiDefinition Kpi(string code, KpiAggregationType aggregation = KpiAggregationType.Sum,
        KpiDataSource source = KpiDataSource.Transaction)
    {
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = code,
            Unit = "Unit",
            AggregationType = aggregation,
            DataSource = source,
        };
        Db.Add(kpi);
        return kpi;
    }

    public TargetAssignment Target(KpiDefinition kpi, EvaluationPeriod period, decimal value,
        Employee? employee = null, TargetAssignmentStatus status = TargetAssignmentStatus.Active)
    {
        var target = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            EmployeeId = (employee ?? Employee).Id,
            KpiDefinitionId = kpi.Id,
            EvaluationPeriodId = period.Id,
            TargetValue = value,
            Status = status,
        };
        Db.Add(target);
        return target;
    }

    public void Actual(TargetAssignment target, DateOnly date, decimal value, decimal? denominator = null,
        ActualProgressStatus status = ActualProgressStatus.Valid) =>
        Db.Add(new ActualProgress
        {
            Id = Guid.NewGuid(),
            TargetAssignmentId = target.Id,
            ProgressDate = date,
            Value = value,
            Denominator = denominator,
            Status = status,
        });

    public WorkType WorkType(KpiDefinition kpi)
    {
        var type = new WorkType { Id = Guid.NewGuid(), Code = kpi.Code, Name = kpi.Name };
        Db.AddRange(type, new WorkTypeKpi { Id = Guid.NewGuid(), WorkTypeId = type.Id, KpiDefinitionId = kpi.Id });
        return type;
    }

    public Work Work(string code, DateOnly? due, WorkStatus status = WorkStatus.New, WorkType? workType = null,
        Employee? employee = null)
    {
        var work = new Work
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = code,
            PlannedEndDate = due,
            Status = status,
            WorkTypeId = workType?.Id,
            AssigneeEmployeeId = (employee ?? Employee).Id,
        };
        Db.Add(work);
        return work;
    }

    public ResultSubmission Submit(Work work, DateTimeOffset date, int version = 1, SubmissionStatus status = SubmissionStatus.Submitted)
    {
        var submission = new ResultSubmission
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            SubmitterEmployeeId = work.AssigneeEmployeeId,
            SubmittedAt = date,
            SubmissionNo = version,
            Status = status,
        };
        Db.Add(submission);
        return submission;
    }

    public void Verify(ResultSubmission submission, VerificationDecision decision, string? comment) =>
        Db.Add(new Verification
        {
            Id = Guid.NewGuid(),
            ResultSubmissionId = submission.Id,
            VerifierEmployeeId = OtherEmployee.Id,
            Decision = decision,
            VerifiedAt = submission.SubmittedAt.AddMinutes(1),
            Comment = comment,
            RoundNo = 1,
        });

    public void Transaction(Work work, string status, string? reason) =>
        Db.Add(new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = work.Id,
            CreatedAt = Now,
            TransactionCode = Guid.NewGuid().ToString(),
            Status = status,
            Reason = reason,
        });

    public void Rating(string code, DateOnly date, DateTimeOffset createdAt, string comment, Employee? employee = null) =>
        Db.Add(new ServiceRating
        {
            Id = Guid.NewGuid(),
            EmployeeId = (employee ?? Employee).Id,
            TransactionCode = code,
            RatingDate = date,
            CreatedAt = createdAt,
            Score = 3,
            CustomerComment = comment,
        });

    public Task SaveAsync() => Db.SaveChangesAsync();
    public void Dispose() => Db.Dispose();

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

