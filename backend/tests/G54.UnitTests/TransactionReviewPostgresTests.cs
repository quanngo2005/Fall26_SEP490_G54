using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TransactionConflict;
using G54.BLL.Dtos.TransactionReview;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;
using static G54.UnitTests.WorkBaselineLedgerTests;

namespace G54.UnitTests;

public sealed class TransactionReviewPostgresTests : IAsyncLifetime
{
    private readonly string _database = $"g54_review_{Guid.NewGuid():N}";
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        await TestPostgres.CreateMigratedDatabaseAsync(_database);
        _provider = new ServiceCollection()
            .AddFixtureDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString, audit: false)
            .BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        await _provider.DisposeAsync();
        await using var connection = new NpgsqlConnection(TestPostgres.AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    // §4 · two managers press Credit together: one is told it is resolved, and the KPI counts once.
    [PostgresFact]
    public async Task TwoManagersResolvingOneRow_CreditItOnce()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        var second = await AddSecondSalesAsync(db, work);
        await ImportAsync(db, second, "GN001", 50 * Million, Day);
        await AddCodesAsync(db, work, "GN001");
        db.ChangeTracker.Clear();
        var account = await db.Accounts.Select(a => a.Id).SingleAsync();
        var review = Assert.Single((await TransactionReviewTests.Service(db).ListAsync(account, new TransactionReviewFilterDto())).Items);
        Assert.Equal(("EMPLOYEE_MISMATCH", "Month-2026"), (review.ReviewReason, review.OriginalPeriod!.Name));

        async Task<string?> CreditAsync(Guid employeeId)
        {
            await using var other = _provider!.CreateAsyncScope();
            var writer = other.ServiceProvider.GetRequiredService<AppDbContext>();
            try
            {
                await TransactionReviewTests.Service(writer).ResolveAsync(
                    review.ImportedTransactionId, account, TransactionReviewTests.Credit(employeeId));
                return null;
            }
            catch (AppException ex)
            {
                return ex.ErrorCode;
            }
        }

        var outcomes = await Task.WhenAll(CreditAsync(work.AssigneeEmployeeId), CreditAsync(second.AssigneeEmployeeId));

        Assert.Equal([null, ErrorCodes.TransactionReviewResolved], outcomes.Order(StringComparer.Ordinal));
        Assert.Equal(50 * Million, (await db.ActualProgresses.AsNoTracking().SingleAsync()).Value);
        Assert.Equal("CREDITED", (await db.ImportedTransactions.AsNoTracking().SingleAsync()).ReviewStatus);
    }

    // P2-5 · the code was recorded with 800, Core says 850: one open conflict, settled once, the KPI stays 800.
    [PostgresFact]
    public async Task Conflict_IsListedAndResolvedOnce_WithoutTouchingTheKpi()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (manual, work) = await SeedAsync(db);
        await ApproveBeforeWorkPhase2Async(db, manual, "GN001");
        Assert.Equal("TRANSACTION_CONFLICT", (await ReconcileAsync(db, work, "GN001", 850 * Million, Day)).Reason);
        var code = await db.WorkTransactions.SingleAsync(t => t.WorkId == work.Id);
        await new WorkTransactionService(db, Clock).RemoveAsync(work.Id, code.Id, work.AssigneeEmployeeId);
        await AddCodesAsync(db, work, "GN001");
        db.ChangeTracker.Clear();
        var account = await db.Accounts.Select(a => a.Id).SingleAsync();

        var open = Assert.Single((await Conflicts(db).ListAsync(account, new TransactionConflictFilterDto())).Items);
        Assert.Equal((850 * Million, 800 * Million, false), (open.Incoming.Amount, open.Recorded.Amount, open.Adjusted));
        Assert.Equal(("maker", 800 * Million), (open.Recorded.Employee.Code, Assert.Single(open.RecordedKpis).Value));

        async Task<string?> ResolveAsync()
        {
            await using var other = _provider!.CreateAsyncScope();
            try
            {
                await Conflicts(other.ServiceProvider.GetRequiredService<AppDbContext>())
                    .ResolveAsync(open.Id, account, new ResolveTransactionConflictDto(" Giữ số đã ghi. "));
                return null;
            }
            catch (AppException ex)
            {
                return ex.ErrorCode;
            }
        }

        var outcomes = await Task.WhenAll(ResolveAsync(), ResolveAsync());

        Assert.Equal([null, ErrorCodes.TransactionConflictResolved], outcomes.Order(StringComparer.Ordinal));
        Assert.Empty((await Conflicts(db).ListAsync(account, new TransactionConflictFilterDto())).Items);
        var resolved = Assert.Single((await Conflicts(db).ListAsync(account, new TransactionConflictFilterDto { Status = "resolved" })).Items);
        Assert.Equal(("RESOLVED", "checker", "Giữ số đã ghi."), (resolved.Status, resolved.ResolvedByName, resolved.ResolutionNote));
        Assert.Equal(800 * Million, (await db.ActualProgresses.AsNoTracking().SingleAsync()).Value);
    }

    [PostgresFact]
    public async Task Conflict_RefusesTheWrongPeople()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (manual, work) = await SeedAsync(db);
        await ApproveBeforeWorkPhase2Async(db, manual, "GN001");
        await ReconcileAsync(db, work, "GN001", 850 * Million, Day);
        db.ChangeTracker.Clear();
        var id = await db.TransactionConflicts.Select(c => c.Id).SingleAsync();
        var account = await db.Accounts.SingleAsync();

        Task<TransactionConflictDto> Resolve(string? note = "ok", string permission = PermissionScopes.Dept) =>
            Conflicts(db, permission).ResolveAsync(id, account.Id, new ResolveTransactionConflictDto(note));

        await Assert.ThrowsAsync<ValidationException>(() => Resolve(note: "  "));
        await Assert.ThrowsAsync<ForbiddenException>(() => Resolve(permission: PermissionScopes.Own));

        var employee = await db.Employees.SingleAsync(e => e.Id == account.EmployeeId);
        var home = employee.DepartmentId;
        employee.DepartmentId = await AddDepartmentAsync(db);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => Resolve());
        Assert.Empty((await Conflicts(db).ListAsync(account.Id, new TransactionConflictFilterDto())).Items);

        employee.DepartmentId = home;
        account.EmployeeId = work.AssigneeEmployeeId;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ForbiddenException>(() => Resolve());
        Assert.Equal("OPEN", (await db.TransactionConflicts.AsNoTracking().SingleAsync()).Status);
    }

    private static TransactionConflictService Conflicts(AppDbContext db, string scope = PermissionScopes.Dept) =>
        new(db, Clock, new FakePermissionService(null, new UserPermissionDto("verification", "decide", scope)));

    private static async Task<Guid> AddDepartmentAsync(AppDbContext db)
    {
        var parent = await db.Departments.AsNoTracking().SingleAsync(d => d.Code == "D");
        var department = new Department
        {
            Id = Guid.NewGuid(),
            Code = "D2",
            Name = "D2",
            LevelType = DepartmentLevelType.Department,
            ParentDepartmentId = parent.ParentDepartmentId,
            Status = RecordStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.Id;
    }

    [PostgresFact]
    public async Task ReviewColumns_RefuseAHalfFilledReview()
    {
        await using var scope = _provider!.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (work, _) = await SeedAsync(db);
        await ImportAsync(db, work, "GN001", 50 * Million, Day);

        foreach (var set in new[]
        {
            "review_status = 'WAITING'",
            "review_reason = 'OTHER', review_status = 'WAITING'",
            "review_reason = 'WORK_CLOSED', review_status = 'CREDITED'",
            "review_reason = 'WORK_CLOSED', review_status = 'WAITING', resolved_at = now()",
        })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE imported_transaction SET " + set));
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        }
    }
}
