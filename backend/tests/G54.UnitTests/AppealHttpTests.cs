using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace G54.UnitTests;

/// <summary>Exercises the real API pipeline, JWT, permission service, PostgreSQL triggers and Redis cache for 2-level appeals.</summary>
public sealed class AppealHttpTests : IAsyncLifetime, IAsyncDisposable
{
    private string _database = null!;
    private ServiceProvider _provider = null!;
    private HttpClient _client = null!;
    private Process _api = null!;
    private readonly StringBuilder _apiLog = new();
    private readonly string _jwtKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    private Account _maker = null!;
    private Account _dm = null!;
    private Account _bm = null!;
    private Account _qa = null!;
    private Account _outsider = null!;

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    public async Task InitializeAsync()
    {
        if (TestPostgres.AdminConnectionString is not { } admin || TestRedis.ConnectionString is not { } redis)
        {
            throw new InvalidOperationException("HTTP verification requires PostgreSQL and Redis.");
        }

        _database = $"g54_appeal_http_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var services = new ServiceCollection();
        services.AddDataAccess(new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString);
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddScoped(provider => new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>())
            .EnableServiceProviderCaching(false).Options);
        _provider = services.BuildServiceProvider();
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        await SeedPeopleAsync(db);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var address = new Uri($"http://127.0.0.1:{port}");
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "G54.Api.dll"));
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        start.Environment["ASPNETCORE_URLS"] = address.ToString();
        // The period auto-lock would lock fixture periods mid-test; tests lock explicitly.
        start.Environment["PeriodAutoLock__Enabled"] = "false";
        start.Environment["ConnectionStrings__Postgres"] = new NpgsqlConnectionStringBuilder(admin) { Database = _database, Pooling = false }.ConnectionString;
        start.Environment["ConnectionStrings__Redis"] = redis;
        start.Environment["Jwt__Key"] = _jwtKey;
        start.Environment["Jwt__Issuer"] = "AppealHttpTests";
        start.Environment["Jwt__Audience"] = "AppealHttpTests";
        _api = Process.Start(start) ?? throw new InvalidOperationException("Could not start the test API.");
        _api.OutputDataReceived += (_, e) => AppendLog(e.Data);
        _api.ErrorDataReceived += (_, e) => AppendLog(e.Data);
        _api.BeginOutputReadLine();
        _api.BeginErrorReadLine();
        _client = new HttpClient { BaseAddress = address };
        for (var attempt = 0; attempt < 600; attempt++)
        {
            if (_api.HasExited)
            {
                throw new InvalidOperationException($"Test API exited with {_api.ExitCode}.");
            }

            try
            {
                using var ready = await _client.GetAsync("/health/ready");
                if (ready.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Test API did not become ready:\n{GetApiLog()}");
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_api is not null)
        {
            try
            {
                if (!_api.HasExited)
                {
                    _api.Kill(entireProcessTree: true);
                    await _api.WaitForExitAsync();
                }
            }
            finally
            {
                _api.Dispose();
            }
        }

        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        if (_database is null || TestPostgres.AdminConnectionString is not { } admin)
        {
            return;
        }

        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task TwoLevelWorkAndRiskEventAppeals_ThroughHttp_EnforcePermissionsAndPersistExpectedStates()
    {
        using var health = await _client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var (periodId, evaluationId, workId, riskEventId) = await SeedEvaluationWorkAndRiskAsync();

        // Unauthenticated
        using var noToken = await _client.PostAsJsonAsync($"/appeals/{Guid.NewGuid()}/dm-review", new { action = "FORWARD" });
        await CheckAsync(noToken, HttpStatusCode.Unauthorized, "UNAUTHORIZED");

        // Maker files WORK appeal
        Authenticate(_maker);
        using var eligibleWorks = await _client.GetAsync($"/evaluations/{evaluationId}/appeals/eligible-works");
        await CheckAsync(eligibleWorks, HttpStatusCode.OK);

        var workAppealId = await FileEvaluationAppealAsync(evaluationId, "WORK", workId, null, "Sai lệch CIF trên Core Banking");

        // Maker cannot DM-review
        using var makerReview = await _client.PostAsJsonAsync($"/appeals/{workAppealId}/dm-review", new { action = "FORWARD" });
        await CheckAsync(makerReview, HttpStatusCode.Forbidden, "FORBIDDEN");

        // Outsider DM cannot review
        Authenticate(_outsider);
        using var outsiderReview = await _client.PostAsJsonAsync($"/appeals/{workAppealId}/dm-review", new { action = "FORWARD" });
        await CheckAsync(outsiderReview, HttpStatusCode.Forbidden, "FORBIDDEN");

        // DM forwards WORK appeal to BM
        Authenticate(_dm);
        using var forwardWork = await _client.PostAsJsonAsync($"/appeals/{workAppealId}/dm-review", new { action = "FORWARD", note = "Chuyển BM gửi Hội sở" });
        var fwdBody = await CheckAsync(forwardWork, HttpStatusCode.OK);
        Assert.Equal("FORWARDED_TO_BM", fwdBody.GetProperty("data").GetProperty("status").GetString());

        // BM submits to Head Office
        Authenticate(_bm);
        using var submitHo = await _client.PostAsJsonAsync("/appeals/work/submit-to-head-office", new { periodId, note = "Gửi Hội sở đồng bộ" });
        var hoBody = await CheckAsync(submitHo, HttpStatusCode.OK);
        Assert.Equal(1, hoBody.GetProperty("data").GetProperty("processedCount").GetInt32());

        // Maker files RISK_EVENT appeal -> DM forwards to QA -> QA accepts & auto-reverses RiskEvent
        Authenticate(_maker);
        var riskAppealId = await FileEvaluationAppealAsync(evaluationId, "RISK_EVENT", null, riskEventId, "Đề nghị QA rà soát lại sự kiện rủi ro");

        Authenticate(_dm);
        using var forwardRisk = await _client.PostAsJsonAsync($"/appeals/{riskAppealId}/dm-review", new { action = "FORWARD", note = "Chuyển QA kiểm tra" });
        var fwdRiskBody = await CheckAsync(forwardRisk, HttpStatusCode.OK);
        Assert.Equal("FORWARDED_TO_QA", fwdRiskBody.GetProperty("data").GetProperty("status").GetString());

        Authenticate(_qa);
        using var qaForm = new MultipartFormDataContent
        {
            { new StringContent("ACCEPT"), "decision" },
            { new StringContent("Xác nhận đúng, rút sự kiện rủi ro"), "note" },
        };
        using var qaAccept = await _client.PostAsync($"/appeals/{riskAppealId}/qa-decision", qaForm);
        var qaBody = await CheckAsync(qaAccept, HttpStatusCode.OK);
        Assert.Equal("ACCEPTED", qaBody.GetProperty("data").GetProperty("status").GetString());

        await using var verifyScope = _provider.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reversedRisk = await db.RiskEvents.AsNoTracking().SingleAsync(r => r.Id == riskEventId);
        Assert.Equal(RiskEventStatus.Dismissed, reversedRisk.Status);
        Assert.NotNull(reversedRisk.ReversedAt);
    }

    private void Authenticate(Account account, string[]? roles = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = _jwtKey,
            ["Jwt:Issuer"] = "AppealHttpTests",
            ["Jwt:Audience"] = "AppealHttpTests",
        }).Build();
        var token = new JwtTokenProvider(configuration).CreateAccessToken(
            account.Id, account.Employee.Email, account.Employee.FullName, roles ?? [], [], TimeSpan.FromMinutes(10));
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
    }

    private void AppendLog(string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (_apiLog)
        {
            _apiLog.AppendLine(line);
        }
    }

    private string GetApiLog()
    {
        lock (_apiLog)
        {
            return _apiLog.ToString();
        }
    }

    private async Task<Guid> FileEvaluationAppealAsync(Guid evaluationId, string appealType, Guid? workId, Guid? riskEventId, string reason)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(appealType), "appealType" },
            { new StringContent(reason), "reason" },
        };
        if (workId is { } wid)
        {
            form.Add(new StringContent(wid.ToString()), "workId");
        }

        if (riskEventId is { } rid)
        {
            form.Add(new StringContent(rid.ToString()), "riskEventId");
        }

        using var response = await _client.PostAsync($"/evaluations/{evaluationId}/appeals", form);
        var body = await CheckAsync(response, HttpStatusCode.Created);
        Assert.NotNull(response.Headers.Location);
        return body.GetProperty("data").GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> CheckAsync(HttpResponseMessage response, HttpStatusCode expected, string? errorCode = null)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected}, got {(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        Assert.Equal(errorCode is null, root.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("traceId").GetString()));
        if (errorCode is not null)
        {
            Assert.Equal(errorCode, root.GetProperty("errorCode").GetString());
            Assert.Equal((int)expected, root.GetProperty("status").GetInt32());
        }

        return root.Clone();
    }

    private async Task<(Guid PeriodId, Guid EvaluationId, Guid WorkId, Guid RiskEventId)> SeedEvaluationWorkAndRiskAsync()
    {
        await using var scope = _provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime);
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "HTTP-P",
            Name = "HTTP Period",
            PeriodType = PeriodType.Year,
            StartDate = new DateOnly(today.Year, 1, 1),
            EndDate = new DateOnly(today.Year, 12, 31),
            Status = PeriodStatus.Open,
            UpdatedAt = now,
        };
        var profile = new EvaluationProfile
        {
            Id = Guid.NewGuid(),
            JobPositionId = _maker.Employee.JobPositionId,
            Code = "HTTP-PROF",
            Name = "Profile",
            Version = 1,
            EffectiveFrom = period.StartDate,
            Status = EvaluationProfileStatus.Inactive,
            ApprovedAt = now,
            UpdatedAt = now,
        };
        db.EvaluationProfiles.Add(profile);
        db.EvaluationProfileItems.Add(new EvaluationProfileItem
        {
            Id = Guid.NewGuid(),
            EvaluationProfileId = profile.Id,
            Name = "Root Group",
            WeightPercent = 100m,
            DisplayOrder = 1,
            UpdatedAt = now,
        });
        var evaluation = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = _maker.EmployeeId,
            EvaluationPeriodId = period.Id,
            EvaluationProfileId = profile.Id,
            DepartmentId = _maker.Employee.DepartmentId,
            TotalScore = 85m,
            Status = PerformanceEvaluationStatus.Calculated,
            NumbersPublishedAt = now,
            CalculatedAt = now,
            UpdatedAt = now,
        };
        var wt = new WorkType { Id = Guid.NewGuid(), Code = "WT-HTTP", Name = "CASA", ProductCode = "CASA", Status = RecordStatus.Active, UpdatedAt = now };
        var work = new Work
        {
            Id = Guid.NewGuid(),
            WorkTypeId = wt.Id,
            AssigneeEmployeeId = _maker.EmployeeId,
            CreatedBy = _dm.EmployeeId,
            Code = "TSK-HTTP-1",
            Title = "Work HTTP",
            CustomerCif = "CIF-HTTP-1",
            TargetValue = 10m,
            Status = WorkStatus.Submitted,
            Priority = WorkPriority.Medium,
            AssignedAt = now,
            UpdatedAt = now,
        };
        var risk = new RiskEvent
        {
            Id = Guid.NewGuid(),
            CodeNo = 8001,
            Code = "RSK-HTTP-8001",
            EmployeeId = _maker.EmployeeId,
            RecordedBy = _qa.EmployeeId,
            EventType = "COMPLIANCE",
            Description = "HTTP Risk",
            Severity = RiskEventSeverity.High,
            PenaltyPoints = 10m,
            Status = RiskEventStatus.Confirmed,
            OccurredAt = now,
            RecordedAt = now,
            UpdatedAt = now,
        };
        db.EvaluationPeriods.Add(period);
        db.PerformanceEvaluations.Add(evaluation);
        db.WorkTypes.Add(wt);
        db.Works.Add(work);
        db.RiskEvents.Add(risk);
        await db.SaveChangesAsync();
        return (period.Id, evaluation.Id, work.Id, risk.Id);
    }

    private async Task SeedPeopleAsync(AppDbContext db)
    {
        var now = DateTimeOffset.UtcNow;
        var branch = new Department { Id = Guid.NewGuid(), Code = "BR", Name = "Branch", LevelType = DepartmentLevelType.Branch };
        var department = new Department { Id = Guid.NewGuid(), Code = "D", Name = "Department", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branch.Id };
        var other = new Department { Id = Guid.NewGuid(), Code = "OTHER", Name = "Other", LevelType = DepartmentLevelType.Department };
        var job = new JobPosition { Id = Guid.NewGuid(), Code = "J", Title = "Job" };
        db.Departments.AddRange(branch, department, other);
        db.JobPositions.Add(job);

        _maker = Person("MAKER", department.Id, job.Id, now);
        _dm = Person("DM", department.Id, job.Id, now);
        _bm = Person("BM", branch.Id, job.Id, now);
        _qa = Person("QA", branch.Id, job.Id, now);
        _outsider = Person("OUTSIDE", other.Id, job.Id, now);
        db.Accounts.AddRange(_maker, _dm, _bm, _qa, _outsider);

        async Task<PermissionRecord> EnsurePermAsync(string code, string name, string resource, string action)
        {
            var existing = await db.Permissions.FirstOrDefaultAsync(p => p.Code == code);
            if (existing is not null)
            {
                return existing;
            }

            var created = new PermissionRecord { Id = Guid.NewGuid(), Code = code, Name = name, Resource = resource, Action = action };
            db.Permissions.Add(created);
            return created;
        }

        var evalRead = await EnsurePermAsync("EVALUATION_READ", "Eval Read", "evaluation", "read");
        var decide = await EnsurePermAsync("VERIFICATION_DECIDE", "Decide", "verification", "decide");
        var riskReverse = await EnsurePermAsync("RISK_EVENT_REVERSE", "Risk Reverse", "risk_event", "reverse");

        var staffRole = new Role { Id = Guid.NewGuid(), Code = "STAFF", Name = "Staff", Status = RecordStatus.Active };
        var dmRole = new Role { Id = Guid.NewGuid(), Code = "DM", Name = "DM", Status = RecordStatus.Active };
        var bmRole = new Role { Id = Guid.NewGuid(), Code = "BM", Name = "BM", Status = RecordStatus.Active };
        var qaRole = new Role { Id = Guid.NewGuid(), Code = "QA", Name = "QA", Status = RecordStatus.Active };
        db.Roles.AddRange(staffRole, dmRole, bmRole, qaRole);

        db.RolePermissions.AddRange(
            new RolePermissionAssignment { Id = Guid.NewGuid(), RoleId = staffRole.Id, PermissionId = evalRead.Id, Scope = "Own" },
            new RolePermissionAssignment { Id = Guid.NewGuid(), RoleId = dmRole.Id, PermissionId = decide.Id, Scope = "Dept" },
            new RolePermissionAssignment { Id = Guid.NewGuid(), RoleId = bmRole.Id, PermissionId = decide.Id, Scope = "Branch" },
            new RolePermissionAssignment { Id = Guid.NewGuid(), RoleId = qaRole.Id, PermissionId = riskReverse.Id, Scope = "All" });

        db.UserRoles.AddRange(
            new UserRole { Id = Guid.NewGuid(), AccountId = _maker.Id, RoleId = staffRole.Id },
            new UserRole { Id = Guid.NewGuid(), AccountId = _dm.Id, RoleId = dmRole.Id },
            new UserRole { Id = Guid.NewGuid(), AccountId = _bm.Id, RoleId = bmRole.Id },
            new UserRole { Id = Guid.NewGuid(), AccountId = _qa.Id, RoleId = qaRole.Id },
            new UserRole { Id = Guid.NewGuid(), AccountId = _outsider.Id, RoleId = dmRole.Id });
        await db.SaveChangesAsync();
    }

    private static Account Person(string code, Guid departmentId, Guid jobId, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Username = code,
        PasswordHash = "unused-http-test-hash",
        LastSyncAt = now,
        UpdatedAt = now,
        Employee = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code}@example.test",
            DepartmentId = departmentId,
            JobPositionId = jobId,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        },
    };
}
