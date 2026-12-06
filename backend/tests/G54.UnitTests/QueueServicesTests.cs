using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Queue;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace G54.UnitTests;

public sealed class QueueServicesTests
{
    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static IConfiguration CreateConfig(
        string? origin = "http://queue.test",
        string? branchCode = "CN-HN",
        string? serviceKey = "test-queue-key")
    {
        var values = new Dictionary<string, string?>
        {
            ["Queue:Origin"] = origin,
            ["Queue:BranchCode"] = branchCode,
            ["Queue:ServiceKey"] = serviceKey,
            ["Queue:WaitLimitMinutes"] = "12",
            ["Queue:ServiceLimitMinutes"] = "18",
        };
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private sealed class StubHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new StubHandler(responder));

        private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(responder(request));
        }
    }

    private sealed class StubPermissionService(IReadOnlyList<UserPermissionDto> grants) : IPermissionService
    {
        public Task<UserPermissionsResponseDto?> GetUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult<UserPermissionsResponseDto?>(null);

        public Task<IReadOnlyList<UserPermissionDto>> GetEffectivePermissionsAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult(grants);

        public Task<bool> HasPermissionAsync(Guid accountId, string resource, string action, string requiredScope, CancellationToken cancellationToken)
            => Task.FromResult(false);

        public Task InvalidateUserPermissionsAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task InvalidateRolePermissionsAsync(Guid roleId, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private static async Task<(Guid BranchId, Guid DeptId, Guid StaffEmployeeId, Guid StaffAccountId, Guid ManagerAccountId)> SeedQueueStaffAsync(AppDbContext db)
    {
        var branch = new Department
        {
            Id = Guid.NewGuid(),
            Code = "CN-HN",
            Name = "Chi nhánh Hà Nội",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
        };
        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Code = "PGD-01",
            Name = "Phòng Giao dịch 1",
            ParentDepartmentId = branch.Id,
            LevelType = DepartmentLevelType.Department,
            Status = RecordStatus.Active,
        };

        var tellerPos = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "TELLER",
            Title = "Giao dịch viên",
            Status = RecordStatus.Active,
        };
        var managerPos = new JobPosition
        {
            Id = Guid.NewGuid(),
            Code = "SALES_MANAGER",
            Title = "Trưởng phòng",
            Status = RecordStatus.Active,
        };

        var employeeRole = new Role { Id = Guid.NewGuid(), Code = "EMPLOYEE", Name = "Employee", Status = RecordStatus.Active };
        var managerRole = new Role { Id = Guid.NewGuid(), Code = "DEPT_MANAGER", Name = "Manager", Status = RecordStatus.Active };

        var workType = new WorkType
        {
            Id = Guid.NewGuid(),
            Code = "MO_TAI_KHOAN",
            Name = "Mở tài khoản",
            Status = RecordStatus.Active,
        };

        var staffEmployee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV101",
            FullName = "Giao Dịch Viên 1",
            Email = "teller1@bpms.test",
            DepartmentId = dept.Id,
            JobPositionId = tellerPos.Id,
            Status = EmployeeStatus.Active,
        };
        var staffAccount = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = staffEmployee.Id,
            Username = staffEmployee.Email,
            PasswordHash = "hash",
        };

        var managerEmployee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "NV102",
            FullName = "Trưởng Phòng 1",
            Email = "dm1@bpms.test",
            DepartmentId = dept.Id,
            JobPositionId = managerPos.Id,
            Status = EmployeeStatus.Active,
        };
        var managerAccount = new Account
        {
            Id = Guid.NewGuid(),
            EmployeeId = managerEmployee.Id,
            Username = managerEmployee.Email,
            PasswordHash = "hash",
        };

        db.Departments.AddRange(branch, dept);
        db.JobPositions.AddRange(tellerPos, managerPos);
        db.Roles.AddRange(employeeRole, managerRole);
        db.WorkTypes.Add(workType);
        db.Set<JobPositionWorkType>().Add(new JobPositionWorkType
        {
            Id = Guid.NewGuid(),
            JobPositionId = tellerPos.Id,
            WorkTypeId = workType.Id,
        });
        db.Employees.AddRange(staffEmployee, managerEmployee);
        db.Accounts.AddRange(staffAccount, managerAccount);
        db.UserRoles.AddRange(
            new UserRole { Id = Guid.NewGuid(), AccountId = staffAccount.Id, RoleId = employeeRole.Id },
            new UserRole { Id = Guid.NewGuid(), AccountId = managerAccount.Id, RoleId = managerRole.Id });

        await db.SaveChangesAsync();
        return (branch.Id, dept.Id, staffEmployee.Id, staffAccount.Id, managerAccount.Id);
    }

    [Fact]
    public async Task QueueConnection_ThrowsUnavailable_WhenConfigMissing_AndMapsRemote409()
    {
        var missingConn = new QueueConnection(
            new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            CreateConfig(origin: "", branchCode: "", serviceKey: ""));

        await Assert.ThrowsAsync<BusinessRuleException>(
            () => missingConn.RequestAsync<CounterState>(HttpMethod.Get, "/internal/counters/1", null, CancellationToken.None));
        Assert.Throws<BusinessRuleException>(() => _ = missingConn.BranchCode);

        var conflictConn = new QueueConnection(
            new StubHttpClientFactory(_ => new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = JsonContent.Create(new { ErrorCode = "QUEUE_EMPTY" }),
            }),
            CreateConfig());

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(
            () => conflictConn.RequestAsync<CounterState>(HttpMethod.Post, "/internal/commands", new { }, CancellationToken.None));
        Assert.Equal("QUEUE_EMPTY", ex.ErrorCode);
        Assert.Equal(409, ex.StatusCode);
    }

    [Fact]
    public async Task QueueCounterService_GetAndExport_EnforceEligibilityWorkTypesAndBuildWorkbook()
    {
        using var db = CreateDbContext();
        var (_, _, staffEmployeeId, staffAccountId, managerAccountId) = await SeedQueueStaffAsync(db);
        var now = DateTimeOffset.UtcNow;
        var workId = Guid.NewGuid();
        var importedTx = new ImportedTransaction
        {
            Id = Guid.NewGuid(),
            ImportBatchId = Guid.NewGuid(),
            TransactionCode = "TX-9001",
            EmployeeId = staffEmployeeId,
            ProductCode = "CASA",
            TransactionDate = DateOnly.FromDateTime(now.UtcDateTime),
            Amount = 1_000_000m,
        };
        db.Set<ImportedTransaction>().Add(importedTx);
        db.WorkTransactions.Add(new WorkTransaction
        {
            Id = Guid.NewGuid(),
            WorkId = workId,
            TransactionCode = "TX-9001",
            Status = WorkTransactionStatus.Matched,
            ImportedTransactionId = importedTx.Id,
        });
        await db.SaveChangesAsync();

        var queue = new QueueConnection(
            new StubHttpClientFactory(req =>
            {
                if (req.RequestUri!.AbsolutePath.StartsWith("/internal/ratings", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new[]
                        {
                            new QueueRating(workId, staffEmployeeId, now, 5, "Rất hài lòng"),
                        }),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new CounterState(1, null, now)),
                };
            }),
            CreateConfig());

        var service = new QueueCounterService(new UnitOfWork(db), queue);

        await Assert.ThrowsAsync<ForbiddenException>(
            () => service.GetAsync(managerAccountId, null, CancellationToken.None));

        var initial = await service.GetAsync(staffAccountId, null, CancellationToken.None);
        Assert.Equal(1, initial.Counter);
        Assert.Contains("MO_TAI_KHOAN", initial.Options!);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            service.GetAsync(
                staffAccountId,
                new CounterCommand(Guid.NewGuid(), "start", Guid.NewGuid(), "account", "UNKNOWN_WT"),
                CancellationToken.None));

        var afterCommand = await service.GetAsync(
            staffAccountId,
            new CounterCommand(Guid.NewGuid(), "start", Guid.NewGuid(), "account", "MO_TAI_KHOAN"),
            CancellationToken.None);
        Assert.Equal(1, afterCommand.Counter);

        var bytes = await service.ExportAsync(CancellationToken.None);
        using var stream = new MemoryStream(bytes);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("NV101", sheet.Cell(2, 2).GetString());
        Assert.Equal("TX-9001", sheet.Cell(2, 3).GetString());
        Assert.Equal(5, sheet.Cell(2, 4).GetValue<int>());
    }

    [Fact]
    public async Task QueueLobbyService_EnforcesSuperviseScope_AndUpdatesScopedDesk()
    {
        using var db = CreateDbContext();
        var (_, _, staffEmployeeId, staffAccountId, managerAccountId) = await SeedQueueStaffAsync(db);
        var now = DateTimeOffset.UtcNow;

        var queue = new QueueConnection(
            new StubHttpClientFactory(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/internal/desks")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(true),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new LobbyState(now, [], [], [], 4)),
                };
            }),
            CreateConfig());

        var deniedLobby = new QueueLobbyService(
            new UnitOfWork(db),
            new StubPermissionService([]),
            queue,
            CreateConfig());
        await Assert.ThrowsAsync<ForbiddenException>(
            () => deniedLobby.ReadAsync(staffAccountId, null, null, CancellationToken.None));

        var allowedLobby = new QueueLobbyService(
            new UnitOfWork(db),
            new StubPermissionService([new UserPermissionDto("queue_counter", "supervise", "Dept")]),
            queue,
            CreateConfig());

        var result = await allowedLobby.ReadAsync(
            managerAccountId,
            1,
            new LobbyUpdate(staffEmployeeId, ["deposit", "account"], false, 2),
            CancellationToken.None);

        Assert.Equal(12, result.WaitLimitMinutes);
        Assert.Equal(18, result.ServiceLimitMinutes);
        Assert.Single(result.Staff!);
        Assert.Equal(staffEmployeeId, result.Staff![0].Id);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            allowedLobby.ReadAsync(
                managerAccountId,
                1,
                new LobbyUpdate(Guid.NewGuid(), ["deposit"], false, 2),
                CancellationToken.None));
    }

    [Fact]
    public async Task QueueWorkProjection_AndSync_ProjectVisitIdempotentlyAndRespectCancellation()
    {
        using var db = CreateDbContext();
        var (_, _, staffEmployeeId, _, _) = await SeedQueueStaffAsync(db);
        var visitId = Guid.NewGuid();
        var event1 = Guid.NewGuid();
        var event2 = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow;

        var history = new QueueHistory(
            visitId,
            "A009",
            staffEmployeeId,
            "MO_TAI_KHOAN",
            2,
            [
                new QueueEventDto(event1, 1, at.AddMinutes(-3), null, null, "issued", "account"),
                new QueueEventDto(event2, 2, at, staffEmployeeId, 2, "start", "account"),
            ],
            CustomerName: "Khách Hàng Queue",
            CustomerCif: "CIF8899");

        var projection = new QueueWorkProjection(new UnitOfWork(db));
        await projection.ApplyAsync(history, CancellationToken.None);
        // Replay same history + one extra finish event: existing work/events must not duplicate.
        var event3 = Guid.NewGuid();
        await projection.ApplyAsync(
            history with
            {
                Version = 3,
                CustomerName = "Tên Khác Không Ghi Đè",
                Events =
                [
                    ..history.Events,
                    new QueueEventDto(event3, 3, at.AddMinutes(5), staffEmployeeId, 2, "finish", "account"),
                ],
            },
            CancellationToken.None);

        var work = await db.Works.SingleAsync(w => w.Id == visitId);
        Assert.Equal("Khách Hàng Queue", work.CustomerName);
        Assert.Equal("CIF8899", work.CustomerCif);
        var activities = await db.Set<WorkActivity>().Where(a => a.WorkId == visitId).ToListAsync();
        Assert.Equal(3, activities.Count);

        // Also exercise QueueWorkSync single iteration before cancellation.
        var services = new ServiceCollection();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<QueueWorkProjection>();
        using var cts = new CancellationTokenSource();
        var acked = false;
        services.AddScoped(_ => new QueueConnection(
            new StubHttpClientFactory(req =>
            {
                if (req.RequestUri!.AbsolutePath == "/internal/pending")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(Array.Empty<QueueHistory>()),
                    };
                }

                acked = true;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(1) };
            }),
            CreateConfig()));

        using var provider = services.BuildServiceProvider();
        var sync = new QueueWorkSync(provider.GetRequiredService<IServiceScopeFactory>(), CreateConfig(), NullLogger<QueueWorkSync>.Instance);
        cts.CancelAfter(TimeSpan.FromMilliseconds(120));
        await sync.StartAsync(cts.Token);
        await Task.Delay(180);
        await sync.StopAsync(CancellationToken.None);
        Assert.False(acked);
    }
}
