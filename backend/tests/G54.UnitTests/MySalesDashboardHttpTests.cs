using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using G54.Api.Controllers;
using G54.Api.Middleware;
using G54.BLL.Services;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace G54.UnitTests;

public sealed class MySalesDashboardHttpTests : IAsyncLifetime, IDisposable
{
    private readonly SalesDashboardTestData _data = new();
    private IHost _host = null!;
    private HttpClient _client = null!;
    private JwtTokenProvider _tokens = null!;
    private Guid _kpiId;
    private Guid _foreignKpiId;
    private Guid _nonSalesAccountId;
    private Guid _quarterId;

    public async Task InitializeAsync()
    {
        var kpi = _data.Kpi("MINE");
        _kpiId = kpi.Id;
        _data.Target(kpi, _data.Month, 23m);
        var foreign = _data.Kpi("FOREIGN");
        _foreignKpiId = foreign.Id;
        _data.Target(foreign, _data.Month, 100m, _data.OtherEmployee);
        _nonSalesAccountId = _data.AddAccount(_data.OtherEmployee).Id;
        _quarterId = _data.Period(new(2026, 10, 1), new(2026, 12, 31), PeriodType.Quarter).Id;
        await _data.SaveAsync();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Issuer"] = "sales-dashboard-tests",
            ["Jwt:Audience"] = "sales-dashboard-tests",
            ["Jwt:Key"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
        }).Build();
        _tokens = new JwtTokenProvider(configuration);
        _host = await new HostBuilder().ConfigureWebHost(web => web.UseTestServer().ConfigureServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(MyDashboardController).Assembly)
                .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = ApiErrorResponses.InvalidModelState);
            services.AddSingleton<IMyDashboardService>(_data.Service);
            services.AddExceptionHandler<GlobalExceptionHandler>();
            services.AddProblemDetails();
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = _tokens.CreateValidationParameters();
            });
            services.AddAuthorization();
        }).Configure(app =>
        {
            app.UseExceptionHandler();
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        })).StartAsync();
        _client = _host.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _host.StopAsync();
        Dispose();
    }

    public void Dispose()
    {
        _host?.Dispose();
        _data.Dispose();
    }

    [Fact]
    public async Task BothRoutesReturnCamelCaseEnvelopeAndCallerData()
    {
        using var dashboard = await GetJsonAsync($"/my-dashboard/sales?periodId={_data.Month.Id}&employeeId={_data.OtherEmployee.Id}",
            _data.Account.Id, HttpStatusCode.OK);
        var data = VerifyEnvelope(dashboard, HttpStatusCode.OK);
        Assert.Equal(_data.Month.Id, data.GetProperty("period").GetProperty("id").GetGuid());
        Assert.Equal("2026-12-16", data.GetProperty("systemDate").GetString());
        Assert.Equal("2026-12-15", data.GetProperty("dataDate").GetString());
        Assert.False(data.TryGetProperty("notifications", out _));
        Assert.False(data.TryGetProperty("activeCampaigns", out _));
        var metric = Assert.Single(data.GetProperty("scopes")[0].GetProperty("kpis").EnumerateArray());
        Assert.Equal(_kpiId, metric.GetProperty("kpiId").GetGuid());
        Assert.Equal("HIGHER_BETTER", metric.GetProperty("direction").GetString());
        // The source is confirmed complete through yesterday, so an empty result is a real zero.
        Assert.Equal("AT_RISK", metric.GetProperty("status").GetString());
        Assert.Equal(0, metric.GetProperty("actual").GetDecimal());

        using var drawer = await GetJsonAsync($"/my-dashboard/sales/kpis/{_kpiId}?periodId={_data.Month.Id}",
            _data.Account.Id, HttpStatusCode.OK);
        var detail = VerifyEnvelope(drawer, HttpStatusCode.OK);
        Assert.Equal(_kpiId, detail.GetProperty("kpiId").GetGuid());
        Assert.Equal(0, detail.GetProperty("openWorkCount").GetInt32());
        Assert.Empty(detail.GetProperty("results").EnumerateArray());
        Assert.Empty(detail.GetProperty("feedback").EnumerateArray());
    }

    [Fact]
    public async Task ExportReturnsTheCallersWorkbookOnly()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"/my-dashboard/sales/export?periodId={_data.Month.Id}&employeeId={_data.OtherEmployee.Id}");
        var token = _tokens.CreateAccessToken(_data.Account.Id, "employee@example.test", "Employee", ["EMPLOYEE"], [], TimeSpan.FromMinutes(5));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
        Assert.EndsWith(".xlsx", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);

        using var workbook = new ClosedXML.Excel.XLWorkbook(await response.Content.ReadAsStreamAsync());
        Assert.Equal(["Thang", "Tuan", "Ngay", "Xu huong"], workbook.Worksheets.Select(s => s.Name));
        var month = workbook.Worksheet("Thang");
        Assert.Contains(_data.Employee.FullName, month.Cell(2, 1).GetString());
        Assert.DoesNotContain(_data.OtherEmployee.FullName, month.Cell(2, 1).GetString());
        Assert.False(month.Cell(4, 1).IsEmpty());
        Assert.True(month.Cell(5, 1).IsEmpty());

        using var noToken = await _client.GetAsync("/my-dashboard/sales/export");
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        using var forbidden = await GetJsonAsync("/my-dashboard/sales/export", _nonSalesAccountId, HttpStatusCode.Forbidden);
        VerifyEnvelope(forbidden, HttpStatusCode.Forbidden, "FORBIDDEN");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothRoutesChallengeAndMapDomainFailures(bool drawer)
    {
        var path = drawer ? $"/my-dashboard/sales/kpis/{_kpiId}" : "/my-dashboard/sales";
        using var noToken = await _client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        using var invalidRequest = new HttpRequestMessage(HttpMethod.Get, path);
        invalidRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-token");
        using var invalidToken = await _client.SendAsync(invalidRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidToken.StatusCode);

        using var forbidden = await GetJsonAsync(path, _nonSalesAccountId, HttpStatusCode.Forbidden);
        VerifyEnvelope(forbidden, HttpStatusCode.Forbidden, "FORBIDDEN");
        using var badPeriod = await GetJsonAsync($"{path}?periodId={_quarterId}", _data.Account.Id, HttpStatusCode.BadRequest);
        VerifyEnvelope(badPeriod, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        using var invalidQuery = await GetJsonAsync($"{path}?periodId=bad", _data.Account.Id, HttpStatusCode.BadRequest);
        VerifyEnvelope(invalidQuery, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        using var unknownPeriod = await GetJsonAsync($"{path}?periodId={Guid.NewGuid()}", _data.Account.Id, HttpStatusCode.NotFound);
        VerifyEnvelope(unknownPeriod, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    [Fact]
    public async Task DrawerReturnsNotFoundForAnotherEmployeesKpi()
    {
        using var forbiddenKpi = await GetJsonAsync($"/my-dashboard/sales/kpis/{_foreignKpiId}",
            _data.Account.Id, HttpStatusCode.NotFound);
        VerifyEnvelope(forbiddenKpi, HttpStatusCode.NotFound, "NOT_FOUND");
    }

    private async Task<JsonDocument> GetJsonAsync(string path, Guid caller, HttpStatusCode status)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        var token = _tokens.CreateAccessToken(caller, "employee@example.test", "Employee", ["EMPLOYEE"], [], TimeSpan.FromMinutes(5));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        using var response = await _client.SendAsync(request);
        Assert.Equal(status, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private static JsonElement VerifyEnvelope(JsonDocument document, HttpStatusCode status, string? error = null)
    {
        var root = document.RootElement;
        Assert.Equal(error is null, root.GetProperty("success").GetBoolean());
        Assert.Equal((int)status, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        if (error is null)
        {
            return root.GetProperty("data");
        }

        Assert.Equal(error, root.GetProperty("errorCode").GetString());
        return default;
    }
}

