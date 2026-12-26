using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace G54.UnitTests;

/// <summary>Period detail and reallocation rules that need no database (the Postgres test covers the writes).</summary>
public sealed class EmployeePeriodServiceTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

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

    [Theory]
    [InlineData(null, 1)]
    [InlineData("  ", 1)]
    [InlineData("Chuyển khách", -1)]
    public async Task Save_WithoutReasonOrWithANegativeNumber_IsRejected(string? reason, int value)
    {
        var request = new SaveEmployeePeriodRequest(Guid.NewGuid(), 2026, "M12", reason, [new EmployeePeriodCellInput(Guid.NewGuid(), Guid.NewGuid(), value)]);

        await Assert.ThrowsAsync<ValidationException>(() => Service().SaveAsync(request, Guid.NewGuid(), Ct));
    }

    public static TheoryData<SaveEmployeeTransferRequest> InvalidTransfers()
    {
        var department = Guid.NewGuid();
        var kpi = new EmployeeTransferKpiInput(Guid.NewGuid(), [new EmployeeTransferValuesInput(Guid.NewGuid(), [1m])], null);
        return new TheoryData<SaveEmployeeTransferRequest>
        {
            new(department, 2026, Guid.NewGuid(), 12, null, null, [kpi]),
            new(department, 2026, Guid.NewGuid(), 12, new string('x', 501), null, [kpi]),
            new(department, 2026, Guid.NewGuid(), 12, "Nghỉ việc", null, []),
            new(department, 2026, Guid.NewGuid(), 12, "Nghỉ việc", null, [new EmployeeTransferKpiInput(Guid.NewGuid(), null!, null)]),
            new(department, 2026, Guid.NewGuid(), 12, "Nghỉ việc", "KEEP", [kpi]),
            new(department, 2026, Guid.NewGuid(), 12, "Nghỉ việc", null, [kpi, kpi]),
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
        await Assert.ThrowsAsync<NotFoundException>(() => Service().GetTransferAsync(Guid.NewGuid(), 2026, null, null, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task Save_ATooLongReason_IsRejected()
    {
        var request = new SaveEmployeePeriodRequest(Guid.NewGuid(), 2026, "M12", new string('x', 501), []);

        await Assert.ThrowsAsync<ValidationException>(() => Service().SaveAsync(request, Guid.NewGuid(), Ct));
    }
}
