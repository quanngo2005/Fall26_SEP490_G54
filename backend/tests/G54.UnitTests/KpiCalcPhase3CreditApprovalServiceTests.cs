using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.CreditApproval;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

// KPI-CALC AUDIT-D02: manager records and closes the limit independently of work completion.
public sealed class KpiCalcPhase3CreditApprovalServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 3, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 4);
    private static readonly PutCreditApprovalRequestDto Request = new("HS-01", 3_000_000_000m, Today.AddDays(-3), "Core Banking");
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Guid _workId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _managerId = Guid.NewGuid();
    private readonly CreditApprovalService _service;

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public KpiCalcPhase3CreditApprovalServiceTests()
    {
        var department = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D",
            Name = "D",
            LevelType = DepartmentLevelType.Department,
            Status = RecordStatus.Active,
            LastSyncAt = Now,
            UpdatedAt = Now,
        };
        var manager = Guid.NewGuid();
        _db.Departments.Add(department);
        _db.Employees.AddRange(Person(_ownerId, "Owner", department.Id), Person(manager, "Manager", department.Id));
        _db.Accounts.Add(new Account
        {
            Id = _managerId,
            EmployeeId = manager,
            Username = "manager",
            PasswordHash = "hash",
            LastSyncAt = Now,
            UpdatedAt = Now,
        });
        var type = new WorkType { Id = Guid.NewGuid(), Code = "T", Name = "T", Status = RecordStatus.Active, UpdatedAt = Now };
        var kpi = new KpiDefinition
        {
            Id = Guid.NewGuid(),
            Code = Guid.NewGuid().ToString("N"),
            Name = nameof(KpiDefinition),
            Unit = "VND",
            RequiresCreditApproval = true,
            Status = KpiStatus.Active,
            UpdatedAt = Now,
        };
        _db.WorkTypeKpis.Add(new WorkTypeKpi
        {
            Id = Guid.NewGuid(),
            WorkType = type,
            KpiDefinition = kpi,
            EffectiveFrom = Request.ApprovedOn,
            UpdatedAt = Now,
        });
        _db.Works.Add(new Work
        {
            Id = _workId,
            WorkTypeId = type.Id,
            AssigneeEmployeeId = _ownerId,
            CreatedBy = manager,
            Code = "W",
            Title = "W",
            Status = WorkStatus.Done,
            Priority = WorkPriority.Medium,
            UpdatedAt = Now,
        });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        var permissions = new FakePermissionService(null, new UserPermissionDto("verification", "decide", "Dept", "VERIFICATION_DECIDE"));
        _service = new CreditApprovalService(_db, new Clock(), permissions);
    }

    private static Employee Person(Guid id, string code, Guid departmentId) => new()
    {
        Id = id,
        EmployeeCode = code,
        FullName = code,
        Email = $"{code}@x.test",
        DepartmentId = departmentId,
        Status = EmployeeStatus.Active,
        LastSyncAt = Now,
        UpdatedAt = Now,
    };

    private void AddTranche(string code, decimal amount, string status = WorkTransactionStatus.Matched)
    {
        _db.WorkTransactions.Add(new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = _workId,
            TransactionCode = code,
            Status = status,
            CreatedAt = Now,
            UpdatedAt = Now,
            ImportedTransaction = new ImportedTransaction
            {
                Id = Guid.NewGuid(),
                TransactionCode = code,
                EmployeeId = _ownerId,
                ProductCode = "P",
                TransactionDate = Today.AddDays(-1),
                Amount = amount,
                ImportBatchId = Guid.NewGuid(),
            },
        });
    }

    [Fact]
    public async Task AD02_API_T01_GetShowsLimitDisbursedRemainingAndTranches()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _service.GetAsync(_workId, _ownerId));
        await _service.PutAsync(_workId, _managerId, Request);
        AddTranche("B", 800_000_000m);
        AddTranche("A", 1_000_000_000m);
        AddTranche("C", 500_000_000m, WorkTransactionStatus.NotMatched);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var result = await _service.GetAsync(_workId, _ownerId);

        Assert.Equal(3_000_000_000m, result.ApprovedLimit);
        Assert.Equal(1_800_000_000m, result.Disbursed);
        Assert.Equal(1_200_000_000m, result.Remaining);
        Assert.Collection(result.Tranches,
            t => Assert.Equal(new CreditTrancheDto("A", Today.AddDays(-1), 1_000_000_000m), t),
            t => Assert.Equal(new CreditTrancheDto("B", Today.AddDays(-1), 800_000_000m), t));
        await Assert.ThrowsAsync<ForbiddenException>(() => _service.GetAsync(_workId, _managerId));
    }

    [Fact]
    public async Task AD02_API_T02_PutRejectsNonCreditWork()
    {
        (await _db.KpiDefinitions.SingleAsync()).RequiresCreditApproval = false;
        await _db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() => _service.PutAsync(_workId, _managerId, Request));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.Conflict, error.ErrorCode);
        Assert.False(await _db.CreditApprovals.AnyAsync());
    }

    [Fact]
    public async Task AD02_API_T03_PutRejectsLimitBelowDisbursed()
    {
        await _service.PutAsync(_workId, _managerId, Request);
        AddTranche("A", 1_000_000_000m);
        await _db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            _service.PutAsync(_workId, _managerId, Request with { ApprovedLimit = 999_999_999m }));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(ErrorCodes.CreditLimitExceeded, error.ErrorCode);
        Assert.Equal(Request.ApprovedLimit, (await _db.CreditApprovals.AsNoTracking().SingleAsync()).ApprovedLimit);
        var edited = await _service.PutAsync(_workId, _managerId, Request with { ApprovedLimit = 1_000_000_000m });
        Assert.Equal(0m, edited.Remaining);
    }

    [Fact]
    public async Task AD02_API_T04_PutRejectsFutureApprovalDate()
    {
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            _service.PutAsync(_workId, _managerId, Request with { ApprovedOn = Today.AddDays(1) }));
        Assert.Equal(400, error.StatusCode);
        Assert.False(await _db.CreditApprovals.AnyAsync());
    }

    [Fact]
    public async Task AD02_API_T05_CloseThenPutAndCloseAgainAre409()
    {
        await _service.PutAsync(_workId, _managerId, Request);
        await Assert.ThrowsAsync<ValidationException>(() => _service.CloseAsync(_workId, _managerId, new(Request.ApprovedOn.AddDays(-1))));
        await Assert.ThrowsAsync<ValidationException>(() => _service.CloseAsync(_workId, _managerId, new(Today.AddDays(1))));
        var closed = await _service.CloseAsync(_workId, _managerId, new(Today));
        Assert.Equal(CreditApprovalStatus.Closed, closed.Status);
        Assert.Equal(Today, closed.ClosedOn);
        Assert.Equal(Request.ApprovedLimit, closed.Remaining);
        _db.ChangeTracker.Clear();
        Assert.Equal(_managerId, (await _db.CreditApprovals.SingleAsync()).ClosedBy);

        var edit = await Assert.ThrowsAsync<BusinessRuleException>(() => _service.PutAsync(_workId, _managerId, Request));
        var repeat = await Assert.ThrowsAsync<BusinessRuleException>(() => _service.CloseAsync(_workId, _managerId, new(Today)));
        Assert.Equal(409, edit.StatusCode);
        Assert.Equal(ErrorCodes.CreditDossierClosed, edit.ErrorCode);
        Assert.Equal(409, repeat.StatusCode);
        Assert.Equal(ErrorCodes.CreditDossierClosed, repeat.ErrorCode);
    }

    [Fact]
    public async Task AD02_API_T06_PutAndCloseKeepWorkStatusDone()
    {
        var active = await _service.PutAsync(_workId, _managerId, Request with { ApprovedOn = Today });
        Assert.Equal(CreditApprovalStatus.Active, active.Status);
        Assert.Equal(WorkStatus.Done, (await _db.Works.AsNoTracking().SingleAsync()).Status);

        await _service.CloseAsync(_workId, _managerId, new(Today));
        Assert.Equal(WorkStatus.Done, (await _db.Works.AsNoTracking().SingleAsync()).Status);
    }

    public void Dispose() => _db.Dispose();
}
