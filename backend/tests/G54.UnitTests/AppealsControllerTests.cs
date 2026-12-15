using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using G54.Api.Authorization;
using G54.Api.Controllers;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Appeal;
using G54.BLL.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace G54.UnitTests;

public sealed class AppealsControllerTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Controller_RequiresAuthenticationAndExposesTwoLevelRoutesOnly()
    {
        var type = typeof(AppealsController);

        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>());
        Assert.Equal(string.Empty, type.GetCustomAttribute<RouteAttribute>()?.Template);

        Assert.Equal(
            "evaluations/{evaluationId:guid}/appeals/eligible-works",
            type.GetMethod(nameof(AppealsController.GetEligibleWorks))?.GetCustomAttribute<HttpGetAttribute>()?.Template);
        Assert.Equal(
            "evaluations/{evaluationId:guid}/appeals/eligible-risk-events",
            type.GetMethod(nameof(AppealsController.GetEligibleRiskEvents))?.GetCustomAttribute<HttpGetAttribute>()?.Template);
        Assert.Equal(
            "evaluations/{evaluationId:guid}/appeals",
            type.GetMethod(nameof(AppealsController.CreateEvaluationAppeal))?.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(
            "appeals/{id:guid}/withdraw",
            type.GetMethod(nameof(AppealsController.WithdrawAppeal))?.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(
            "appeals/{id:guid}/dm-review",
            type.GetMethod(nameof(AppealsController.DmReviewAppeal))?.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(
            "appeals/{id:guid}/qa-decision",
            type.GetMethod(nameof(AppealsController.QaDecideAppeal))?.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(
            "appeals/{id:guid}/bm-reject",
            type.GetMethod(nameof(AppealsController.BmRejectAppeal))?.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(
            "appeals/work/submit-to-head-office",
            type.GetMethod(nameof(AppealsController.SubmitWorkAppealsToHeadOffice))?.GetCustomAttribute<HttpPostAttribute>()?.Template);
        Assert.Equal(
            "appeals",
            type.GetMethod(nameof(AppealsController.GetAppeals))?.GetCustomAttribute<HttpGetAttribute>()?.Template);
        Assert.Equal(
            "appeals/{id:guid}",
            type.GetMethod(nameof(AppealsController.GetAppealById))?.GetCustomAttribute<HttpGetAttribute>()?.Template);

        var routes = type.GetMethods()
            .SelectMany(m => m.GetCustomAttributes<HttpMethodAttribute>())
            .Select(a => a.Template)
            .ToList();
        Assert.DoesNotContain(routes, r => r!.Contains("submissions/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(routes, r => r!.EndsWith("/decision", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ActionPermissions_MatchTwoLevelRbacMatrix()
    {
        var dmPerm = typeof(AppealsController).GetMethod(nameof(AppealsController.DmReviewAppeal))!
            .GetCustomAttribute<HasPermissionAttribute>();
        Assert.Equal("verification", dmPerm?.Resource);
        Assert.Equal("decide", dmPerm?.Action);
        Assert.Equal("Dept", dmPerm?.Scope);

        var qaPerm = typeof(AppealsController).GetMethod(nameof(AppealsController.QaDecideAppeal))!
            .GetCustomAttribute<HasPermissionAttribute>();
        Assert.Equal("risk_event", qaPerm?.Resource);
        Assert.Equal("reverse", qaPerm?.Action);
        Assert.Equal("All", qaPerm?.Scope);

        var bmRejectPerm = typeof(AppealsController).GetMethod(nameof(AppealsController.BmRejectAppeal))!
            .GetCustomAttribute<HasPermissionAttribute>();
        Assert.Equal("verification", bmRejectPerm?.Resource);
        Assert.Equal("decide", bmRejectPerm?.Action);
        Assert.Equal("Branch", bmRejectPerm?.Scope);

        var hoPerm = typeof(AppealsController).GetMethod(nameof(AppealsController.SubmitWorkAppealsToHeadOffice))!
            .GetCustomAttribute<HasPermissionAttribute>();
        Assert.Equal("verification", hoPerm?.Resource);
        Assert.Equal("decide", hoPerm?.Action);
        Assert.Equal("Branch", hoPerm?.Scope);
    }

    [Fact]
    public async Task CreateEvaluationAppeal_Returns201WithCanonicalEnvelope()
    {
        var userId = Guid.NewGuid();
        var evaluationId = Guid.NewGuid();
        var service = new RecordingService();
        var controller = ControllerFor(service, userId);
        var request = new CreateEvaluationAppealRequestDto
        {
            AppealType = AppealTypes.Work,
            WorkId = Guid.NewGuid(),
            Reason = "Sai lệch mã CIF trên Core Banking",
        };

        var result = await controller.CreateEvaluationAppeal(evaluationId, request, CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Equal(nameof(AppealsController.GetAppealById), created.ActionName);
        Assert.Equal(userId, service.UserId);
        Assert.Equal(evaluationId, service.EvaluationId);
        Assert.Same(request, service.CreateRequest);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(created.Value, JsonOptions));
        Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("OPEN", doc.RootElement.GetProperty("data").GetProperty("status").GetString());
    }

    [Fact]
    public async Task DmQaBmEndpoints_DelegateToServiceAndReturnOk()
    {
        var userId = Guid.NewGuid();
        var appealId = Guid.NewGuid();
        var service = new RecordingService();
        var controller = ControllerFor(service, userId);

        Assert.IsType<OkObjectResult>((await controller.GetEligibleWorks(Guid.NewGuid(), "CIF", CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.GetEligibleRiskEvents(Guid.NewGuid(), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.DmReviewAppeal(appealId, new DmReviewAppealRequestDto { Action = DmAppealActions.Forward }, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.QaDecideAppeal(appealId, new QaDecideAppealRequestDto { Decision = QaAppealDecisions.Accept }, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.BmRejectAppeal(appealId, new BmRejectAppealRequestDto { Note = "Không đủ chứng từ" }, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.SubmitWorkAppealsToHeadOffice(new SubmitWorkAppealsToHeadOfficeRequestDto(), CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.WithdrawAppeal(appealId, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.GetAppeals(new AppealFilterDto { AppealType = AppealTypes.Work }, CancellationToken.None)).Result);
        Assert.IsType<OkObjectResult>((await controller.GetAppealById(appealId, CancellationToken.None)).Result);
    }

    [Fact]
    public async Task AnyAction_WithoutIdentity_ThrowsUnauthorized()
    {
        var service = new RecordingService();
        var controller = new AppealsController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        await Assert.ThrowsAsync<UnauthorizedException>(() => controller.GetEligibleWorks(Guid.NewGuid(), null, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedException>(() => controller.CreateEvaluationAppeal(Guid.NewGuid(), new CreateEvaluationAppealRequestDto(), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedException>(() => controller.DmReviewAppeal(Guid.NewGuid(), new DmReviewAppealRequestDto(), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedException>(() => controller.QaDecideAppeal(Guid.NewGuid(), new QaDecideAppealRequestDto(), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedException>(() => controller.BmRejectAppeal(Guid.NewGuid(), new BmRejectAppealRequestDto(), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedException>(() => controller.SubmitWorkAppealsToHeadOffice(new SubmitWorkAppealsToHeadOfficeRequestDto(), CancellationToken.None));
    }

    private static AppealsController ControllerFor(RecordingService service, Guid userId)
    {
        var context = new DefaultHttpContext
        {
            TraceIdentifier = "trace-1",
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "Test")),
        };
        return new AppealsController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };
    }

    private sealed class RecordingService : IAppealService
    {
        public Guid UserId { get; private set; }
        public Guid EvaluationId { get; private set; }
        public CreateEvaluationAppealRequestDto? CreateRequest { get; private set; }

        public AppealDetailDto Detail { get; } = new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Tháng 11/2026",
            AppealTypes.Work,
            Guid.NewGuid(),
            "TSK-001",
            "Mở tài khoản",
            "VERIFIED",
            "Mở TK",
            "CASA",
            "Nguyễn Văn A",
            "CIF001",
            1m,
            null,
            null,
            Guid.NewGuid(),
            "NV003",
            "Nhân viên",
            "OPEN",
            DateTimeOffset.UtcNow,
            null,
            null,
            null,
            null,
            null,
            null,
            DateTimeOffset.UtcNow,
            "Sai lệch CIF",
            null,
            null,
            null,
            [],
            [],
            [],
            [WorkDiscrepancyCodes.CustomerCifMismatch]);

        public Task<IReadOnlyList<EligibleAppealWorkDto>> GetEligibleWorksAsync(Guid evaluationId, Guid userId, string? search = null, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            EvaluationId = evaluationId;
            return Task.FromResult<IReadOnlyList<EligibleAppealWorkDto>>([]);
        }

        public Task<IReadOnlyList<AppealRiskEventDto>> GetEligibleRiskEventsAsync(Guid evaluationId, Guid userId, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            EvaluationId = evaluationId;
            return Task.FromResult<IReadOnlyList<AppealRiskEventDto>>([]);
        }

        public Task<AppealDetailDto> CreateEvaluationAppealAsync(Guid evaluationId, Guid userId, CreateEvaluationAppealRequestDto request, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            EvaluationId = evaluationId;
            CreateRequest = request;
            return Task.FromResult(Detail);
        }

        public Task<AppealDetailDto> WithdrawAppealAsync(Guid appealId, Guid userId, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Task.FromResult(Detail);
        }

        public Task<AppealDetailDto> DmReviewAppealAsync(Guid appealId, Guid userId, DmReviewAppealRequestDto request, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Task.FromResult(Detail);
        }

        public Task<AppealDetailDto> QaDecideAppealAsync(Guid appealId, Guid userId, QaDecideAppealRequestDto request, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Task.FromResult(Detail);
        }

        public Task<AppealDetailDto> BmRejectAppealAsync(Guid appealId, Guid userId, BmRejectAppealRequestDto request, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Task.FromResult(Detail);
        }

        public Task<HeadOfficeSyncResultDto> SubmitWorkAppealsToHeadOfficeAsync(Guid userId, SubmitWorkAppealsToHeadOfficeRequestDto request, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Task.FromResult(new HeadOfficeSyncResultDto(1, ["TSK-001"], [Detail.PerformanceEvaluationId], [Detail]));
        }

        public Task<PagedResult<AppealListItemDto>> GetAppealsAsync(Guid userId, AppealFilterDto filter, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Task.FromResult(new PagedResult<AppealListItemDto>([], 0, filter.Page, filter.PageSize));
        }

        public Task<AppealDetailDto> GetAppealByIdAsync(Guid appealId, Guid userId, CancellationToken cancellationToken = default)
        {
            UserId = userId;
            return Task.FromResult(Detail);
        }
    }
}
