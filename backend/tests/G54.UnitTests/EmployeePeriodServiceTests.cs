using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace G54.UnitTests;

/// <summary>Period detail, change and transfer rules that need no database (the Postgres tests cover the writes).</summary>
public sealed class EmployeePeriodServiceTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private const string Leaving = EmployeeTransferReasons.Leaving;

    private static EmployeePeriodService Service()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var db = new AppDbContext(options);
        return new EmployeePeriodService(new UnitOfWork(db), new AllocationPermissions(admin: true), new NoOpTargetChangeLogService(), new RecordingNotifier(), new WeekdayWorkingDayCalendar(), Microsoft.Extensions.Options.Options.Create(new G54.BLL.Common.SystemParametersOptions()));
    }

    [Theory]
    [InlineData(10, new[] { 1.0, 1.0, 1.0 }, new[] { 4.0, 3.0, 3.0 })]
    [InlineData(-5, new[] { 2.0, 3.0 }, new[] { -2.0, -3.0 })]
    [InlineData(7, new[] { 0.0, 0.0 }, new[] { 4.0, 3.0 })]
    [InlineData(1.5, new[] { 1.0, 1.0 }, new[] { 0.75, 0.75 })]
    public void Split_AddsUpToTheTotal(double total, double[] weights, double[] expected)
    {
        var parts = EmployeePeriodService.Split((decimal)total, weights.Select(w => (decimal)w).ToList());

        Assert.Equal(expected.Select(e => (decimal)e), parts);
        Assert.Equal((decimal)total, parts.Sum());
    }

    [Theory]
    [InlineData("Q5")]
    [InlineData("M13")]
    [InlineData("WEEK")]
    [InlineData("")]
    public async Task Get_UnknownPeriodCode_IsRejected(string code)
    {
        await Assert.ThrowsAsync<ValidationException>(() => Service().GetAsync(Guid.NewGuid(), 2026, code, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task Get_UnknownDepartment_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Service().GetAsync(Guid.NewGuid(), 2026, "q4", Guid.NewGuid(), Ct));
    }

    public static TheoryData<SaveEmployeeChangesRequest> InvalidChanges()
    {
        var cell = new EmployeeChangeCellInput(Guid.NewGuid(), Guid.NewGuid(), 8m, 6m);
        SaveEmployeeChangesRequest Request(string kind, string period, string? type, string? reason, params EmployeeChangeCellInput[] cells) =>
            new(Guid.NewGuid(), 2026, kind, period, type, reason, cells);
        return new TheoryData<SaveEmployeeChangesRequest>
        {
            Request("YEAR", "M12", "REASSIGN", "Chuyển khách", cell),
            Request("MONTH", "Q4", "REASSIGN", "Chuyển khách", cell),
            Request("SECONDARY", "M12", "AHEAD", "Vượt sớm", cell),
            Request("RATIO", "YEAR", "HANDOVER", "Nhận bàn giao", cell),
            Request("MONTH", "M12", null, "Chuyển khách", cell),
            Request("MONTH", "M12", "NEW_STAFF", "Chuyển khách", cell),
            Request("MONTH", "M12", "REASSIGN", "  ", cell),
            Request("MONTH", "M12", "REASSIGN", new string('x', 501), cell),
            Request("MONTH", "M12", "REASSIGN", "Chuyển khách"),
            Request("MONTH", "M12", "REASSIGN", "Chuyển khách", cell, cell),
            Request("MONTH", "M12", "REASSIGN", "Chuyển khách", cell with { To = -1m }),
        };
    }

    [Theory]
    [MemberData(nameof(InvalidChanges))]
    public async Task Change_InvalidRequests_AreRejectedBeforeLoading(SaveEmployeeChangesRequest request)
    {
        await Assert.ThrowsAsync<ValidationException>(() => Service().ChangeAsync(request, Guid.NewGuid(), Ct));
    }

    public static TheoryData<SaveEmployeeTransferRequest> InvalidTransfers()
    {
        var department = Guid.NewGuid();
        var kpi = new EmployeeTransferKpiInput(Guid.NewGuid(), [new EmployeeTransferValuesInput(Guid.NewGuid(), [1m])], null);
        return new TheoryData<SaveEmployeeTransferRequest>
        {
            new(department, 2026, Guid.NewGuid(), 12, Leaving, null, null, [kpi]),
            new(department, 2026, Guid.NewGuid(), 12, Leaving, new string('x', 501), null, [kpi]),
            new(department, 2026, Guid.NewGuid(), 12, Leaving, "Nghỉ việc", null, []),
            new(department, 2026, Guid.NewGuid(), 12, Leaving, "Nghỉ việc", null, [new EmployeeTransferKpiInput(Guid.NewGuid(), null!, null)]),
            new(department, 2026, Guid.NewGuid(), 12, Leaving, "Nghỉ việc", "KEEP", [kpi]),
            new(department, 2026, Guid.NewGuid(), 12, Leaving, "Nghỉ việc", null, [kpi, kpi]),
            new(department, 2026, Guid.NewGuid(), 12, null, "Nghỉ việc", null, [kpi]),
            new(department, 2026, Guid.NewGuid(), 12, "HOLIDAY", "Nghỉ phép", null, [kpi]),
        };
    }

    [Theory]
    [MemberData(nameof(InvalidTransfers))]
    public async Task SaveTransfer_InvalidRequests_AreRejectedBeforeLoading(SaveEmployeeTransferRequest request)
    {
        await Assert.ThrowsAsync<ValidationException>(() => Service().SaveTransferAsync(request, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task GetTransfer_UnknownDepartment_IsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Service().GetTransferAsync(Guid.NewGuid(), 2026, null, null, null, Guid.NewGuid(), Ct));
    }
}
