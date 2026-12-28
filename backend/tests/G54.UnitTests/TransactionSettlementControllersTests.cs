using System.Reflection;
using System.Security.Claims;
using G54.Api.Authorization;
using G54.Api.Controllers;
using G54.BLL.Common.Models;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.TransactionConflict;
using G54.BLL.Dtos.TransactionReview;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static G54.UnitTests.KpiCalcPhase3LedgerTests;
using static G54.UnitTests.WorkBaselineLedgerTests;

namespace G54.UnitTests;

/// <summary><c>/transaction-reviews</c> and <c>/transaction-conflicts</c>: who may call them and the envelope they return.</summary>
public sealed class TransactionSettlementControllersTests
{
    [Theory]
    [InlineData(typeof(TransactionReviewsController), "transaction-reviews")]
    [InlineData(typeof(TransactionConflictsController), "transaction-conflicts")]
    public void Controllers_RequireVerificationDecideOfADepartment(Type controller, string route)
    {
        var permission = Assert.Single(controller.GetCustomAttributes<HasPermissionAttribute>());
        Assert.Equal("Permission:verification:decide:Dept", permission.Policy);
        Assert.Equal(route, controller.GetCustomAttribute<RouteAttribute>()!.Template);
    }

    [Fact]
    public async Task Reviews_ListAndResolve_ReturnTheEnvelope()
    {
        await using var db = CreateDb();
        var (work, _) = await SeedAsync(db);
        await AddCodesAsync(db, work, "GN001");
        (await db.Works.SingleAsync(w => w.Id == work.Id)).Status = WorkStatus.Cancelled;
        await db.SaveChangesAsync();
        await ImportAsync(db, work, "GN001", 50 * Million, Day);
        await ReconcileFileAsync(db);
        var controller = await AsCheckerAsync(new TransactionReviewsController(TransactionReviewTests.Service(db)), db);

        var item = Assert.Single(Data(await controller.List(new TransactionReviewFilterDto(), CancellationToken.None)).Items);
        var resolved = Data(await controller.Resolve(
            item.ImportedTransactionId, TransactionReviewTests.Credit(work.AssigneeEmployeeId), CancellationToken.None));

        Assert.Equal("CREDITED", resolved.ReviewStatus);
    }

    [Fact]
    public async Task Conflicts_ListAndResolve_ReturnTheEnvelope()
    {
        await using var db = CreateDb();
        var (manual, work) = await SeedAsync(db);
        await ApproveBeforeWorkPhase2Async(db, manual, "GN001");
        await ReconcileAsync(db, work, "GN001", 850 * Million, Day);
        db.ChangeTracker.Clear();
        var service = new TransactionConflictService(
            db, Clock, new FakePermissionService(null, new UserPermissionDto("verification", "decide", "Dept")));
        var controller = await AsCheckerAsync(new TransactionConflictsController(service), db);

        var item = Assert.Single(Data(await controller.List(new TransactionConflictFilterDto(), CancellationToken.None)).Items);
        var resolved = Data(await controller.Resolve(item.Id, new ResolveTransactionConflictDto("Giữ số đã ghi."), CancellationToken.None));

        Assert.Equal("RESOLVED", resolved.Status);
    }

    private static async Task<T> AsCheckerAsync<T>(T controller, AppDbContext db)
        where T : ControllerBase
    {
        var account = await db.Accounts.Where(a => a.Username == "checker").Select(a => a.Id).SingleAsync();
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                TraceIdentifier = "trace-1",
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", account.ToString())], "test")),
            },
        };
        return controller;
    }

    // The 200 body: ApiResponse<T> with the trace id of the request.
    private static T Data<T>(ActionResult<ApiResponse<T>> result)
    {
        var body = Assert.IsType<ApiResponse<T>>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.True(body.Success);
        Assert.Equal("trace-1", body.TraceId);
        return body.Data!;
    }
}
