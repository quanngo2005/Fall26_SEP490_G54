using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using G54.Api.Authorization;
using G54.Api.Controllers;
using G54.Api.Middleware;
using G54.BLL;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Import.Reading;
using G54.BLL.Dtos.DataImport;
using G54.BLL.Dtos.Employee;
using G54.BLL.Dtos.Permission;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace G54.UnitTests;

public sealed class EmployeeDepartmentHistoryPostgresTests(OrganizationAccessDatabaseFixture fixture)
    : IClassFixture<OrganizationAccessDatabaseFixture>, IAsyncLifetime
{
    private static readonly DateOnly June15 = new(2026, 6, 15);
    private static readonly DateOnly July1 = new(2026, 7, 1);
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);
    private static readonly ServiceProvider EfServices = new ServiceCollection().AddEntityFrameworkNpgsql().BuildServiceProvider();
    private readonly BusinessTime _time = new() { Today = June15 };

    public async Task InitializeAsync()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task H04_PostgresRejectsDirectOverlappingInsert()
    {
        await using var db = NewContext();
        var data = await SeedAsync(db);
        var violation = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO employee_department_history (employee_id, department_id, effective_from)
            VALUES ({data.Employee.Id}, {data.Destination.Id}, {July1})
            """));
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, violation.SqlState);
        Assert.Equal("ex_employee_department_history_no_overlap", violation.ConstraintName);
    }

    [Fact]
    public async Task H07_ConcurrentRequests_ExactlyOneWinsThroughDatabaseConstraint()
    {
        var race = new HistoryReadBarrier();
        await using var check = NewContext();
        var data = await SeedAsync(check);
        await using var first = NewContext(race);
        await using var second = NewContext(race);

        var outcomes = await Task.WhenAll(
            Record.ExceptionAsync(() => Service(first).UpdateEmployeeAsync(data.Employee.Id, Update(data, data.Destination.Id))),
            Record.ExceptionAsync(() => Service(second).UpdateEmployeeAsync(data.Employee.Id, Update(data, data.Other.Id))));

        Assert.Single(outcomes, ex => ex is null);
        Assert.Equal(409, Assert.IsType<ConflictException>(Assert.Single(outcomes, ex => ex is not null)).StatusCode);
        Assert.Contains(race.SqlState, new[] { PostgresErrorCodes.UniqueViolation, PostgresErrorCodes.ExclusionViolation });
        var history = await HistoryAsync(check, data);
        Assert.Equal(2, history.Count);
        Assert.Equal(July1, history[0].EffectiveTo);
        Assert.Equal(July1, history[1].EffectiveFrom);
        Assert.Null(history[1].EffectiveTo);
        Assert.Equal(data.Source.Id, await CurrentDepartmentAsync(data));
    }

    [Theory]
    [InlineData(6, 15, 2026, 7)] // H09
    [InlineData(6, 30, 2026, 7)]
    [InlineData(12, 31, 2027, 1)] // H11
    [InlineData(7, 1, 2026, 8)] // H12
    public async Task H09_H11_H12_ScheduleAtNextMonth(int month, int day, int expectedYear, int expectedMonth)
    {
        _time.Today = new DateOnly(2026, month, day);
        await using var db = NewContext();
        var data = await SeedAsync(db);
        var result = await Service(db).UpdateEmployeeAsync(data.Employee.Id, Update(data, data.Destination.Id));
        var starts = new DateOnly(expectedYear, expectedMonth, 1);

        Assert.Equal(data.Source.Id, result.DepartmentId);
        AssertPending(result, data.Destination, starts);
        var history = await HistoryAsync(db, data);
        Assert.Equal(2, history.Count);
        Assert.Equal(starts, history[0].EffectiveTo);
        Assert.Equal(data.Destination.Id, history[1].DepartmentId);
        Assert.Equal(starts, history[1].EffectiveFrom);
        Assert.Null(history[1].EffectiveTo);

        _time.Today = starts.AddDays(-1);
        await RunStartupSweepAsync(db, data, data.Source.Id, data.Source.Id);
        var service = Service(db);
        AssertPending((await service.GetEmployeeByIdAsync(Guid.NewGuid(), data.Employee.Id))!, data.Destination, starts);
        AssertPending((await service.GetEmployeeByCodeAsync(Guid.NewGuid(), data.Employee.EmployeeCode))!, data.Destination, starts);
        var page = await service.GetEmployeesAsync(Guid.NewGuid(), new EmployeeFilterDto { Keyword = data.Employee.EmployeeCode });
        AssertPending(Assert.Single(page.Items), data.Destination, starts);
    }

    [Theory]
    [InlineData(7, 1)] // H10 — exact boundary
    [InlineData(8, 6)] // H15 — application down across the boundary
    public async Task H10_H15_StartupReconcilesCurrentDepartment(int month, int day)
    {
        await using var db = NewContext();
        var data = await SeedAsync(db, starts: July1);
        _time.Today = new DateOnly(2026, month, day);
        await RunStartupSweepAsync(db, data, data.Source.Id, data.Destination.Id);
        await RunStartupSweepAsync(db, data, data.Destination.Id, data.Destination.Id);
        var detail = await Service(db).GetEmployeeByIdAsync(Guid.NewGuid(), data.Employee.Id);
        AssertPending(detail!, null, null);
        Assert.Equal(2, (await HistoryAsync(db, data)).Count);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("same")]
    [InlineData("missing")]
    [InlineData("inactive")]
    [InlineData("terminated")]
    public async Task H16_TransferConflictWritesNothing(string kind)
    {
        await using var db = NewContext();
        var data = await SeedAsync(db, kind != "missing", kind == "pending" ? July1 : null,
            kind == "inactive" ? EmployeeStatus.Inactive : kind == "terminated" ? EmployeeStatus.Terminated : EmployeeStatus.Active);
        var before = HistoryShape(await HistoryAsync(db, data));
        var request = Update(data, kind == "same" ? data.Source.Id : data.Other.Id);
        request.FullName = "Must not be saved";

        var error = await Assert.ThrowsAsync<ConflictException>(() => Service(db).UpdateEmployeeAsync(data.Employee.Id, request));
        Assert.Equal(409, error.StatusCode);
        Assert.Contains(kind switch
        {
            "pending" => "lịch chuyển phòng",
            "same" => "phòng ban hiện tại",
            "missing" => "khởi tạo lịch sử",
            _ => "ngừng hoạt động",
        }, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, HistoryShape(await HistoryAsync(db, data)));
        Assert.Equal(data.Employee.FullName, await db.Employees.Where(e => e.Id == data.Employee.Id).Select(e => e.FullName).SingleAsync());
        Assert.Equal(data.Source.Id, await CurrentDepartmentAsync(data));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AD03_AD04_CreateAndImportWriteInitialHistory(bool import, bool withHireDate)
    {
        await using var db = NewContext();
        var data = await SeedAsync(db, history: false);
        var code = $"N-{Guid.NewGuid():N}".ToUpperInvariant();
        if (import)
        {
            await using var file = Workbook(data, data.Source, code);
            await Import(db).CommitAsync(file, CancellationToken.None);
        }
        else
        {
            var body = JsonSerializer.Serialize(new
            {
                employeeCode = code,
                fullName = code,
                email = $"{code}@test.example",
                departmentId = data.Source.Id,
                jobPositionId = data.Employee.JobPositionId,
                hireDate = withHireDate ? "2026-05-19" : null,
            });
            var request = JsonSerializer.Deserialize<CreateEmployeeDto>(body, WireOptions)!;
            await Service(db).CreateEmployeeAsync(request);
        }

        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.EmployeeCode == code);
        var first = Assert.Single(await HistoryAsync(db, data with { Employee = employee }));
        Assert.Equal(withHireDate ? new DateOnly(2026, 5, 19) : June15, first.EffectiveFrom);
        Assert.Equal(data.Source.Id, first.DepartmentId);
        Assert.Null(first.EffectiveTo);
    }

    [Fact]
    public async Task AD03_ImportSchedulesAndRollsBackConflictingBatch()
    {
        await using var db = NewContext();
        var data = await SeedAsync(db);
        await using var file = Workbook(data, data.Destination, data.Employee.EmployeeCode);
        // the preview names both departments, the day and what is left to hand over
        var preview = await Import(db).PreviewAsync("f.xlsx", file, CancellationToken.None);
        Assert.Equal(new ImportTransferDto(data.Source.Name, $"{data.Destination.Name} imported", July1, 0, null), Assert.Single(preview.Rows).Transfer);
        file.Position = 0;
        var commit = await Import(db).CommitAsync(file, CancellationToken.None);
        Assert.Equal(1, commit.Updated);
        Assert.Equal(data.Source.Id, await CurrentDepartmentAsync(data));
        var history = await HistoryAsync(db, data);
        Assert.Equal(July1, history[0].EffectiveTo);
        Assert.Equal(data.Destination.Id, history[1].DepartmentId);
        Assert.Equal(July1, history[1].EffectiveFrom);

        await using var fresh = NewContext();
        await using var conflict = Workbook(data, data.Other, data.Employee.EmployeeCode);
        var error = await Assert.ThrowsAsync<ConflictException>(() => Import(fresh).CommitAsync(conflict, CancellationToken.None));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(data.Other.Name, await db.Departments.Where(d => d.Id == data.Other.Id).Select(d => d.Name).SingleAsync());
        Assert.Equal(HistoryShape(history), HistoryShape(await HistoryAsync(db, data)));
    }

    [Fact]
    public async Task H09_H16_EmployeePutUsesRealHttpContractAndAllScope()
    {
        await using var db = NewContext();
        var data = await SeedAsync(db);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders().AddConsole();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Configuration["Jwt:Issuer"] = "g54-h1-test";
        builder.Configuration["Jwt:Audience"] = "g54-h1-test";
        builder.Configuration["Jwt:Key"] = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var tokens = new JwtTokenProvider(builder.Configuration);
        builder.Services.AddDbContext<AppDbContext>(options => options
            .UseNpgsql(fixture.Provider!.GetRequiredService<NpgsqlDataSource>()).UseInternalServiceProvider(EfServices));
        builder.Services.AddSingleton<TimeProvider>(_time);
        builder.Services.AddSingleton<IPasswordEncoder, PlainPasswordEncoder>();
        builder.Services.AddScoped<IEmployeeService, EmployeeService>();
        builder.Services.AddScoped<IPermissionService, PermissionService>();
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = tokens.CreateValidationParameters();
        });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionAuthorizationPolicyProvider>();
        builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddControllers().AddApplicationPart(typeof(EmployeeController).Assembly);
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddProblemDetails();
        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        var url = $"/employees/{data.Employee.Id}";
        var change = Update(data, data.Destination.Id);
        using var anonymous = await client.PutAsJsonAsync(url, change);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var cache = app.Services.GetRequiredService<IDistributedCache>();
        async Task SetCallerAsync(string scope)
        {
            var accountId = Guid.NewGuid();
            var grants = new[] { new UserPermissionDto("employee", "manage", scope, "EMPLOYEE_MANAGE") };
            await cache.SetStringAsync(PermissionService.GetCacheKey(accountId), JsonSerializer.Serialize(grants));
            var token = tokens.CreateAccessToken(accountId, "hr@test.example", "HR", [], [], TimeSpan.FromMinutes(2));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        }

        await SetCallerAsync(PermissionScopes.Branch);
        using var forbidden = await client.PutAsJsonAsync(url, change);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await SetCallerAsync(PermissionScopes.All);
        using var invalid = await client.PutAsJsonAsync(url, Update(data, Guid.Empty));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var missing = await client.PutAsJsonAsync($"/employees/{Guid.NewGuid()}", change);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var scheduled = await client.PutAsJsonAsync(url, change);
        Assert.Equal(HttpStatusCode.OK, scheduled.StatusCode);
        var response = await scheduled.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(data.Source.Id, response.GetProperty("data").GetProperty("departmentId").GetGuid());
        AssertPending(response.GetProperty("data").Deserialize<EmployeeDetailDto>(WireOptions)!, data.Destination, July1);
        using var conflict = await client.PutAsJsonAsync(url, Update(data, data.Other.Id));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        var error = await conflict.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ErrorCodes.Conflict, error.GetProperty("errorCode").GetString());
        Assert.Equal(data.Source.Id, await CurrentDepartmentAsync(data));
    }

    private AppDbContext NewContext(IInterceptor? interceptor = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(fixture.Provider!.GetRequiredService<NpgsqlDataSource>()).UseInternalServiceProvider(EfServices);
        if (interceptor is not null)
        {
            options.AddInterceptors(interceptor);
        }

        return new AppDbContext(options.Options);
    }

    private EmployeeService Service(AppDbContext db)
    {
        using var provider = new ServiceCollection().AddSingleton<TimeProvider>(_time).BuildServiceProvider();
        return ActivatorUtilities.CreateInstance<EmployeeService>(provider, db, NullLogger<EmployeeService>.Instance,
            new FakePermissionService(null, FakePermissionService.EmployeeReadAll), new PlainPasswordEncoder());
    }

    private EmployeeImportService Import(AppDbContext db)
    {
        using var provider = new ServiceCollection().AddSingleton<TimeProvider>(_time).BuildServiceProvider();
        return ActivatorUtilities.CreateInstance<EmployeeImportService>(provider, new UnitOfWork(db), db,
            new ClosedXmlSheetReader(), new PlainPasswordEncoder(), Options.Create(new SystemParametersOptions()));
    }

    private async Task RunStartupSweepAsync(AppDbContext db, Seed data, Guid before, Guid after)
    {
        Assert.Equal(before, await CurrentDepartmentAsync(data));
        var services = new ServiceCollection().AddBusinessLogic();
        var registration = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType?.Name == "EmployeeDepartmentSyncBackgroundService");
        var observer = new SyncObserver();
        var workerServices = new ServiceCollection().AddLogging().AddSingleton<TimeProvider>(_time)
            .AddSingleton<IOptions<SystemParametersOptions>>(Options.Create(new SystemParametersOptions()))
            .AddDbContext<AppDbContext>(options => options.UseNpgsql(fixture.Provider!.GetRequiredService<NpgsqlDataSource>())
                .UseInternalServiceProvider(EfServices).AddInterceptors(observer));
        workerServices.Add(registration);
        await using var provider = workerServices.BuildServiceProvider();
        var worker = provider.GetRequiredService<IHostedService>();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(deadline.Token);
        try
        {
            await observer.Completed.Task.WaitAsync(deadline.Token);
            Assert.Equal(after, await db.Employees.Where(e => e.Id == data.Employee.Id).Select(e => e.DepartmentId).SingleAsync());
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private static void AssertPending(EmployeeDetailDto dto, Department? destination, DateOnly? starts)
    {
        var wire = JsonSerializer.SerializeToElement(dto, WireOptions);
        Assert.True(wire.TryGetProperty("pendingDepartmentId", out var id), "Employee response is missing pendingDepartmentId");
        Assert.Equal(destination?.Id, id.Deserialize<Guid?>());
        Assert.Equal(destination?.Name, wire.GetProperty("pendingDepartmentName").GetString());
        Assert.Equal(starts, wire.GetProperty("pendingEffectiveFrom").Deserialize<DateOnly?>());
    }

    private static async Task<Seed> SeedAsync(AppDbContext db, bool history = true, DateOnly? starts = null,
        EmployeeStatus status = EmployeeStatus.Active)
    {
        var suffix = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        Department Dept(string prefix, Guid? parent = null) => new()
        {
            Id = Guid.NewGuid(),
            Code = $"{prefix}-{suffix}",
            Name = $"{prefix} {suffix}",
            Status = RecordStatus.Active,
            LevelType = parent is null ? DepartmentLevelType.Branch : DepartmentLevelType.Department,
            ParentDepartmentId = parent,
        };
        var branch = Dept("CN");
        var source = Dept("SOURCE", branch.Id);
        var destination = Dept("DEST", branch.Id);
        var other = Dept("OTHER", branch.Id);
        db.Departments.AddRange(branch, source, destination, other);
        var position = await db.JobPositions.SingleOrDefaultAsync(p => p.Code == "SALES");
        if (position is null)
        {
            position = new JobPosition { Id = Guid.NewGuid(), Code = "SALES", Title = "Sales", Status = RecordStatus.Active };
            db.JobPositions.Add(position);
        }

        var code = $"NV-{suffix}";
        var employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code.ToLowerInvariant()}@test.example",
            DepartmentId = source.Id,
            JobPositionId = position.Id,
            Status = status,
        };
        db.Employees.Add(employee);
        if (history)
        {
            db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
            {
                EmployeeId = employee.Id,
                DepartmentId = source.Id,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                EffectiveTo = starts,
            });
        }

        if (starts is { } effectiveFrom)
        {
            db.EmployeeDepartmentHistories.Add(new EmployeeDepartmentHistory
            {
                EmployeeId = employee.Id,
                DepartmentId = destination.Id,
                EffectiveFrom = effectiveFrom,
            });
        }

        await db.SaveChangesAsync();
        return new Seed(employee, branch, source, destination, other);
    }

    private static UpdateEmployeeDto Update(Seed data, Guid departmentId) => new()
    {
        EmployeeCode = data.Employee.EmployeeCode,
        FullName = data.Employee.FullName,
        Email = data.Employee.Email,
        DepartmentId = departmentId,
        JobPositionId = data.Employee.JobPositionId,
        Status = "ACTIVE",
    };

    private static Task<List<EmployeeDepartmentHistory>> HistoryAsync(AppDbContext db, Seed data) => db.EmployeeDepartmentHistories
        .AsNoTracking().Where(h => h.EmployeeId == data.Employee.Id).OrderBy(h => h.EffectiveFrom).ToListAsync();

    private static (Guid, Guid, DateOnly, DateOnly?)[] HistoryShape(IEnumerable<EmployeeDepartmentHistory> history) => history
        .Select(h => (h.Id, h.DepartmentId, h.EffectiveFrom, h.EffectiveTo)).ToArray();

    private async Task<Guid> CurrentDepartmentAsync(Seed data)
    {
        await using var db = NewContext();
        return await db.Employees.Where(e => e.Id == data.Employee.Id).Select(e => e.DepartmentId).SingleAsync();
    }

    private static MemoryStream Workbook(Seed data, Department destination, string code)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Data");
        string[] headers = ["Mã chi nhánh*", "Tên chi nhánh*", "Mã phòng ban*", "Tên phòng ban*", "Mã NV*", "Họ tên*", "Email*", "Vị trí*", "Trạng thái*"];
        string[] values = [data.Branch.Code, data.Branch.Name, destination.Code, $"{destination.Name} imported", code,
            $"{code} imported", $"{code.ToLowerInvariant()}@test.example", "SALES_OFFICER", "ACTIVE"];
        for (var i = 0; i < headers.Length; i++)
        {
            sheet.Cell(1, i + 1).Value = headers[i];
            sheet.Cell(2, i + 1).Value = values[i];
        }

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    private sealed record Seed(Employee Employee, Department Branch, Department Source, Department Destination, Department Other);

    private sealed class BusinessTime : TimeProvider
    {
        public DateOnly Today { get; set; }
        public override DateTimeOffset GetUtcNow() => new(Today.AddDays(-1).ToDateTime(new TimeOnly(17, 0), DateTimeKind.Utc));
    }

    private sealed class HistoryReadBarrier : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _count;
        public string? SqlState { get; private set; }

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("SELECT", StringComparison.Ordinal) &&
                command.CommandText.Contains("FROM employee_department_history", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _count) == 2)
                {
                    _read.TrySetResult();
                }

                await _read.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            return result;
        }

        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            SqlState = (eventData.Exception as PostgresException)?.SqlState ?? SqlState;
            return Task.CompletedTask;
        }
    }

    private sealed class SyncObserver : DbCommandInterceptor
    {
        public TaskCompletionSource<int> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            Completed.TrySetResult(result);
            return ValueTask.FromResult(result);
        }
    }
}
