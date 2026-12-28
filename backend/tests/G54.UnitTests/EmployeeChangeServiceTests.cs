using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace G54.UnitTests;

/// <summary>
/// Who decides a change of a sent year on 20/11/2026: the months ahead are the department manager's, the running month,
/// secondary targets and a ratio easier than the department's wait for the branch manager.
/// </summary>
public sealed class EmployeeChangeServiceTests : SentYearTests
{
    private readonly Guid dm = Guid.NewGuid(), bm = Guid.NewGuid();
    private readonly EmployeePeriodService scoped;
    private readonly KpiDefinition documents;

    public EmployeeChangeServiceTests()
    {
        scoped = NewService(admin: false);
        documents = Kpi("KPI_DOC", customers.KpiGroup);
        documents.Unit = "%";
        documents.AggregationType = KpiAggregationType.Ratio;
        db.Attach(customers.KpiGroup);
        var branchYear = Row(documents, null, department.ParentDepartmentId, year, 98m, null);
        var deptYear = Row(documents, null, department.Id, year, 98m, branchYear, TargetSplitDimension.Org);
        foreach (var employee in new[] { giver, colleague })
        {
            var own = Row(documents, employee.Id, null, year, 98m, deptYear, TargetSplitDimension.Org);
            quarters.ForEach(q => Row(documents, employee.Id, null, q, 98m, own, TargetSplitDimension.Period));
        }

        db.AddRange(
            documents,
            new Account { Id = dm, EmployeeId = colleague.Id, Username = "dm", PasswordHash = "x" },
            new Account { Id = bm, EmployeeId = branchManager.Id, Username = "bm", PasswordHash = "x" });
        db.SaveChanges();
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task AMonthAhead_IsDecidedByTheDepartment_AndTheBranchIsTold()
    {
        var result = await ChangeAsync("MONTH", "M12", Cell(customers, giver, 8m, 6m), Cell(customers, colleague, 8m, 9m), Cell(customers, joiner, 0m, 1m));

        Assert.Equal((["KPI_NEW_CUST"], []), (result.Applied, result.Requested), SameCodes);
        Assert.Equal((6m, 22m, 94m), (Value(giver, months[11]), Value(giver, quarters[3]), Value(giver, year)));
        Assert.Equal((9m, 1m), (Value(colleague, months[11]), Value(joiner, months[11])));
        Assert.Equal(8m, Value(giver, months[10]));
        Assert.Empty(db.TargetChangeRequests);
        var told = notifier.Drafts.Single(d => d.RecipientEmployeeId == branchManager.Id);
        Assert.Equal((NotificationType.TargetRevised, NotificationSeverity.Normal), (told.Type, told.Severity));
        Assert.Contains("tháng 12/2026", told.Body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, notifier.Drafts.Count(d => d.RecipientEmployeeId != branchManager.Id));
        Assert.Equal(3, await db.TargetChangeLogs.CountAsync(l => l.Basis == "REALLOCATE" && l.Period == "M12"));
        // the employee's own page shows what became of the year; the newcomer had none
        var years = await db.TargetChangeLogs.Where(l => l.Period == "YEAR").ToListAsync();
        Assert.Equal([(giver.Id, 96m, 94m), (colleague.Id, 96m, 97m)], years.OrderBy(l => l.NewValue).Select(l => (l.EmployeeId!.Value, l.OldValue!.Value, l.NewValue!.Value)));
    }

    [Fact]
    public async Task TheRunningMonth_WaitsForTheBranch_AndTakesEffectOnceApproved()
    {
        var result = await ChangeAsync("MONTH", "M11", Cell(customers, giver, 8m, 6m), Cell(customers, colleague, 8m, 10m));

        Assert.Equal(([], ["KPI_NEW_CUST"]), (result.Applied, result.Requested), SameCodes);
        Assert.Equal(8m, Value(giver, months[10]));
        var waiting = Assert.Single(await scoped.ListBranchRequestsAsync(department.ParentDepartmentId!.Value, bm, Ct));
        Assert.Equal(("MONTH", "M11", "PENDING", "NV032"), (waiting.Kind, waiting.Period, waiting.Status, waiting.RequestedBy));
        Assert.Equal([(giver.Id, 8m, 6m), (colleague.Id, 8m, 10m)], waiting.Lines.Select(l => (l.EmployeeId, l.From, l.To)).OrderByDescending(l => l.EmployeeId == giver.Id));
        Assert.Equal(NotificationType.TargetChangeRequested, Assert.Single(notifier.Drafts).Type);
        var adjustment = await scoped.GetAdjustmentAsync(department.Id, 2026, dm, Ct);
        Assert.Equal(["M11"], adjustment.Kpis.Single(k => k.KpiId == customers.Id).Waiting);

        var detail = await scoped.GetRequestAsync(waiting.Id, bm, Ct);
        Assert.Equal(customers.Id, Assert.Single(detail.Adjustment.Kpis).KpiId);
        notifier.Drafts.Clear();
        db.ChangeTracker.Clear();
        var approved = await scoped.DecideRequestAsync(waiting.Id, true, null, bm, Ct);
        db.ChangeTracker.Clear();

        Assert.Equal(("APPROVED", "NV001"), (approved.Status, approved.DecidedBy));
        Assert.Equal((6m, 10m, 94m, 98m), (Value(giver, months[10]), Value(colleague, months[10]), Value(giver, year), Value(colleague, year)));
        Assert.Equal(bm, (await db.TargetChangeLogs.FirstAsync(l => l.EmployeeId == giver.Id)).ActorId);
        Assert.Contains(notifier.Drafts, d => d.RecipientEmployeeId == giver.Id && d.Type == NotificationType.TargetRevised);
        Assert.Contains(notifier.Drafts, d => d.RecipientEmployeeId == colleague.Id && d.Type == NotificationType.TargetChangeDecided);
        await Assert.ThrowsAsync<ConflictException>(() => scoped.DecideRequestAsync(waiting.Id, false, "Muộn", bm, Ct));
    }

    [Fact]
    public async Task ARejection_NeedsANote_AndChangesNothing()
    {
        var id = await RequestAsync();

        await Assert.ThrowsAsync<ValidationException>(() => scoped.DecideRequestAsync(id, false, "  ", bm, Ct));
        var rejected = await scoped.DecideRequestAsync(id, false, "Chưa rõ lý do", bm, Ct);

        Assert.Equal(("REJECTED", "Chưa rõ lý do"), (rejected.Status, rejected.DecisionNote));
        Assert.Equal(8m, Value(giver, months[10]));
        // answered: the department may ask again
        db.ChangeTracker.Clear();
        await RequestAsync();
    }

    [Fact]
    public async Task OnlyTheBranchAnswers_AndOnlyTheDepartmentTakesBack()
    {
        var id = await RequestAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() => scoped.DecideRequestAsync(id, true, null, dm, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => scoped.GetRequestAsync(id, dm, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => scoped.ListBranchRequestsAsync(department.ParentDepartmentId!.Value, dm, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => scoped.DecideRequestAsync(Guid.NewGuid(), true, null, bm, Ct));

        await scoped.WithdrawRequestAsync(id, dm, Ct);
        Assert.Equal("WITHDRAWN", Assert.Single(await scoped.ListDepartmentRequestsAsync(department.Id, dm, Ct)).Status);
        await Assert.ThrowsAsync<ConflictException>(() => scoped.DecideRequestAsync(id, true, null, bm, Ct));
        await Assert.ThrowsAsync<ConflictException>(() => scoped.WithdrawRequestAsync(id, dm, Ct));
    }

    [Fact]
    public async Task WhoAsked_CannotApproveIt()
    {
        await scoped.ChangeAsync(Request("MONTH", "M11", Cell(customers, giver, 8m, 6m), Cell(customers, colleague, 8m, 10m)), bm, Ct);
        var id = (await db.TargetChangeRequests.SingleAsync()).Id;

        await Assert.ThrowsAsync<ForbiddenException>(() => scoped.DecideRequestAsync(id, true, null, bm, Ct));
    }

    [Fact]
    public async Task OneRequestPerKpiAndMonth()
    {
        await RequestAsync();

        var refused = await Assert.ThrowsAsync<ConflictException>(() => RequestAsync());
        Assert.Contains("chờ duyệt", refused.Message, StringComparison.Ordinal);
        // another KPI, or the secondary target of the quarter, is another request
        await ChangeAsync("MONTH", "M11", Cell(cards, giver, 8m, 6m), Cell(cards, colleague, 8m, 10m));
        await ChangeAsync("SECONDARY", "Q4", Cell(customers, giver, 0m, 2m));
        Assert.Equal(3, await db.TargetChangeRequests.CountAsync());
    }

    [Fact]
    public async Task ARequest_IsVoidOnceItsMonthIsLocked()
    {
        var id = await RequestAsync();
        (await db.EvaluationPeriods.SingleAsync(p => p.Id == months[10].Id)).Status = PeriodStatus.Locked;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal("EXPIRED", Assert.Single(await scoped.ListDepartmentRequestsAsync(department.Id, dm, Ct)).Status);
        var refused = await Assert.ThrowsAsync<ConflictException>(() => scoped.DecideRequestAsync(id, true, null, bm, Ct));
        Assert.Equal(ErrorCodes.PeriodLocked, refused.ErrorCode);
    }

    [Fact]
    public async Task ARequest_IsNotApprovedOverNumbersThatChangedSince()
    {
        var id = await RequestAsync();
        await SetStatusAsync(giver, EmployeeStatus.PendingResignation);
        // leaving: November keeps the 5 achieved, the rest moves to the colleague
        await service.SaveTransferAsync(
            new SaveEmployeeTransferRequest(
                department.Id, 2026, giver.Id, 11, EmployeeTransferReasons.Leaving, "Nghỉ việc", null,
                new[] { customers, cards }.Select(k => new EmployeeTransferKpiInput(k.Id, [new EmployeeTransferValuesInput(colleague.Id, [3m, 8m])], null)).ToList()),
            User, Ct);
        db.ChangeTracker.Clear();

        await Assert.ThrowsAsync<ConflictException>(() => scoped.DecideRequestAsync(id, true, null, bm, Ct));
        db.ChangeTracker.Clear();
        Assert.Equal((5m, 11m), (Value(giver, months[10]), Value(colleague, months[10])));
        Assert.Equal("REJECTED", (await scoped.DecideRequestAsync(id, false, "Đã chuyển", bm, Ct)).Status);
    }

    [Fact]
    public async Task SecondaryTargetDuringTheYear_WaitsForTheBranch_AndAddsUp()
    {
        await AddSecondaryAsync(giver, 4m);
        var result = await ChangeAsync("SECONDARY", "Q4", Cell(customers, giver, 4m, 6m), Cell(customers, joiner, 0m, 3m));
        Assert.Equal(["KPI_NEW_CUST"], result.Requested);
        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("SECONDARY", "Q4", Cell(cards, giver, 0m, 0m)));
        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("SECONDARY", "Q4", Cell(documents, giver, 0m, 2m)));

        var id = (await db.TargetChangeRequests.SingleAsync()).Id;
        db.ChangeTracker.Clear();
        await scoped.DecideRequestAsync(id, true, "Đồng ý", bm, Ct);
        db.ChangeTracker.Clear();

        var secondary = await db.TargetAssignments.IgnoreQueryFilters().Where(t => t.TargetKind == TargetKinds.Secondary).ToListAsync();
        Assert.Equal((6m, 6m), Both(giver));
        Assert.Equal((3m, 3m), Both(joiner));
        // the primary numbers and the department stay
        Assert.Equal(96m, Value(giver, year));
        Assert.Equal("Q4*", (await db.TargetChangeLogs.FirstAsync(l => l.EmployeeId == joiner.Id)).Period);

        (decimal, decimal) Both(Employee e) => (
            secondary.Single(t => t.EmployeeId == e.Id && t.EvaluationPeriodId == year.Id).TargetValue,
            secondary.Single(t => t.EmployeeId == e.Id && t.EvaluationPeriodId == quarters[3].Id).TargetValue);
    }

    [Fact]
    public async Task SecondaryTarget_IsOnlyAdded()
    {
        await AddSecondaryAsync(giver, 4m);

        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("SECONDARY", "Q4", Cell(customers, giver, 4m, 2m)));
    }

    [Theory]
    [InlineData(KpiDirection.HigherBetter, 95, true)]
    [InlineData(KpiDirection.HigherBetter, 99, false)]
    [InlineData(KpiDirection.LowerBetter, 99, true)]
    [InlineData(KpiDirection.LowerBetter, 95, false)]
    public async Task ARatio_EasierThanTheDepartment_WaitsForTheBranch(KpiDirection direction, int value, bool waits)
    {
        (await db.KpiDefinitions.SingleAsync(k => k.Id == documents.Id)).Direction = direction;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await ChangeAsync("RATIO", "Q4", Cell(documents, giver, 98m, value));

        Assert.Equal(waits ? 1 : 0, result.Requested.Count);
        Assert.Equal(waits ? 98m : value, Ratio(giver, year));
        if (waits)
        {
            var id = (await db.TargetChangeRequests.SingleAsync()).Id;
            db.ChangeTracker.Clear();
            await scoped.DecideRequestAsync(id, true, null, bm, Ct);
            db.ChangeTracker.Clear();
        }

        // from the running quarter on; the quarters before keep their level
        Assert.Equal((value, value, 98m, 98m), (Ratio(giver, year), Ratio(giver, quarters[3]), Ratio(giver, quarters[2]), Ratio(colleague, year)));
    }

    [Fact]
    public async Task ARatio_ComingBackTowardsTheDepartment_NeedsNobody()
    {
        await db.TargetAssignments.Where(t => t.EmployeeId == giver.Id && t.KpiDefinitionId == documents.Id).ForEachAsync(t => t.TargetValue = 90m);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(["KPI_DOC"], (await ChangeAsync("RATIO", "Q4", Cell(documents, giver, 90m, 95m))).Applied);
        Assert.Equal(95m, Ratio(giver, year));
    }

    /// <summary>Someone who joined on 10/11 has no level yet: they get one from November on, an easier one only once the branch agrees.</summary>
    [Theory]
    [InlineData(99, false)]
    [InlineData(95, true)]
    public async Task ARatio_IsGivenToSomeoneNew_FromTheMonthTheyCame(int value, bool waits)
    {
        (await db.JobPositions.Include(j => j.KpiDefinitions).SingleAsync(j => j.Code == "SALES")).KpiDefinitions.Add(await db.KpiDefinitions.SingleAsync(k => k.Id == documents.Id));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var result = await ChangeAsync("RATIO", "Q4", Cell(documents, joiner, 0m, value));

        Assert.Equal((waits ? 0 : 1, waits ? 1 : 0), (result.Applied.Count, result.Requested.Count));
        if (waits)
        {
            Assert.False(await db.TargetAssignments.AnyAsync(t => t.EmployeeId == joiner.Id));
            var id = (await db.TargetChangeRequests.SingleAsync()).Id;
            db.ChangeTracker.Clear();
            await scoped.DecideRequestAsync(id, true, null, bm, Ct);
            db.ChangeTracker.Clear();
        }

        var rows = await db.TargetAssignments.AsNoTracking().Include(t => t.EvaluationPeriod).Where(t => t.EmployeeId == joiner.Id).ToListAsync();
        Assert.Equal(["2026", "2026-11", "2026-12", "2026-Q4"], rows.Select(r => r.EvaluationPeriod.Code).Order(StringComparer.Ordinal));
        Assert.All(rows, r => Assert.Equal((value, TargetAssignmentStatus.Active), (r.TargetValue, r.Status)));
        // a first level replaces nothing on their own page
        Assert.Equal("Q4", (await db.TargetChangeLogs.SingleAsync(l => l.EmployeeId == joiner.Id)).Period);
        Assert.Equal(EmployeeTargetAckStatus.Pending, (await db.EmployeeTargetAcks.SingleAsync(a => a.EmployeeId == joiner.Id)).Status);
    }

    /// <summary>The 2027 sample keeps the quarters and months of a ratio under the rows of the department.</summary>
    [Fact]
    public async Task ARatio_WhoseQuartersHangFromTheDepartment_ChangesThemToo()
    {
        var deptYear = await db.TargetAssignments.SingleAsync(t => t.DepartmentId == department.Id && t.KpiDefinitionId == documents.Id);
        await db.TargetAssignments.Where(t => t.EmployeeId == giver.Id && t.KpiDefinitionId == documents.Id && t.EvaluationPeriodId != year.Id)
            .ForEachAsync(t => t.ParentAssignmentId = deptYear.Id);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await ChangeAsync("RATIO", "Q4", Cell(documents, giver, 98m, 99m));

        Assert.Equal((99m, 99m, 98m), (Ratio(giver, year), Ratio(giver, quarters[3]), Ratio(giver, quarters[2])));
        var people = (await scoped.GetAdjustmentAsync(department.Id, 2026, dm, Ct)).Kpis.Single(k => k.KpiId == documents.Id).People;
        Assert.Equal(99m, people.Single(p => p.EmployeeId == giver.Id).Quarters[3]);
    }

    [Fact]
    public async Task ABalance_IsReadAtTheEndOfEachPeriod_AndIsNoRatio()
    {
        (await db.KpiDefinitions.SingleAsync(k => k.Id == documents.Id)).AggregationType = KpiAggregationType.Balance;
        db.KpiBalanceSnapshots.AddRange(Balance(new DateOnly(2026, 9, 30), 90m), Balance(new DateOnly(2026, 10, 31), 94m), Balance(new DateOnly(2026, 11, 19), 95m));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var own = (await scoped.GetAdjustmentAsync(department.Id, 2026, dm, Ct)).Kpis.Single(k => k.KpiId == documents.Id).People.Single(p => p.EmployeeId == giver.Id);
        Assert.Equal([90m, 94m, 95m, null], own.Actuals.Skip(8));
        Assert.Equal((90m, 95m, 95m), (own.QuarterActuals[2], own.QuarterActuals[3], own.YearActual));
        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("RATIO", "Q4", Cell(documents, giver, 98m, 99m)));
        Assert.Equal(98m, Ratio(giver, quarters[3]));

        KpiBalanceSnapshot Balance(DateOnly date, decimal value) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeId = giver.Id,
            KpiDefinitionId = documents.Id,
            BusinessDate = date,
            BalanceValue = value,
            Revision = 1,
            SourceReference = "test",
        };
    }

    [Fact]
    public async Task WhatDoesNotFit_IsRefused()
    {
        // the month is over, the department total would change, the page is out of date, the KPI adds up
        Assert.Equal(ErrorCodes.PeriodLocked, (await Assert.ThrowsAsync<ConflictException>(() => ChangeAsync("MONTH", "M10", Cell(customers, giver, 8m, 6m)))).ErrorCode);
        Assert.Equal(
            ErrorCodes.TargetEmployeeAllocationSumMismatch,
            (await Assert.ThrowsAsync<BusinessRuleException>(() => ChangeAsync("MONTH", "M12", Cell(customers, giver, 8m, 6m)))).ErrorCode);
        await Assert.ThrowsAsync<ConflictException>(() => ChangeAsync("MONTH", "M12", Cell(customers, giver, 7m, 6m), Cell(customers, colleague, 8m, 9m)));
        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("RATIO", "Q4", Cell(customers, giver, 24m, 20m)));
        await Assert.ThrowsAsync<ConflictException>(() => ChangeAsync("RATIO", "Q3", Cell(documents, giver, 98m, 99m)));
        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("RATIO", "Q4", Cell(documents, giver, 98m, 101m)));
        await Assert.ThrowsAsync<ValidationException>(() => ChangeAsync("MONTH", "M12", Cell(customers, giver, 8m, 8m)));
        Assert.Equal(
            ErrorCodes.TargetEmployeeNotEligible,
            (await Assert.ThrowsAsync<BusinessRuleException>(() => ChangeAsync("MONTH", "M12", Cell(customers, branchManager, 0m, 1m)))).ErrorCode);
        Assert.Equal(96m, Value(giver, year));
    }

    [Fact]
    public async Task SomeoneOnTheWayOut_TakesNothingMore()
    {
        await SetStatusAsync(giver, EmployeeStatus.PendingResignation);

        await Assert.ThrowsAsync<ConflictException>(() => ChangeAsync("MONTH", "M12", Cell(customers, giver, 8m, 9m), Cell(customers, colleague, 8m, 7m)));
        Assert.Equal(["KPI_NEW_CUST"], (await ChangeAsync("MONTH", "M12", Cell(customers, giver, 8m, 7m), Cell(customers, colleague, 8m, 9m))).Applied);
    }

    [Fact]
    public async Task Adjustment_HasTheNumbersToStartFrom()
    {
        await AddSecondaryAsync(giver, 4m);

        var data = await scoped.GetAdjustmentAsync(department.Id, 2026, dm, Ct);

        Assert.Equal([("M10", "ENDED", false), ("M11", "CURRENT", true), ("M12", "UPCOMING", true)], data.Months.Skip(9).Select(m => (m.Code, m.State, m.Open)));
        Assert.Equal(11, data.Employees.Single(e => e.Id == joiner.Id).JoinedMonth);
        var kpi = data.Kpis.Single(k => k.KpiId == customers.Id);
        var own = kpi.People.Single(p => p.EmployeeId == giver.Id);
        Assert.Equal((96m, 24m, 8m, 5m, null, 5m, 4m), (own.Year, own.Quarters[3], own.Months[10], own.Actuals[10], own.Actuals[11], own.QuarterActuals[3], own.Secondary[3]));
        Assert.Null(kpi.People.Single(p => p.EmployeeId == joiner.Id).Year);
        await Assert.ThrowsAsync<ForbiddenException>(() => scoped.GetAdjustmentAsync(department.Id, 2026, Guid.NewGuid(), Ct));
    }

    // ---------------------------------------------------------------- helpers

    private async Task<EmployeeChangesResultDto> ChangeAsync(string kind, string period, params EmployeeChangeCellInput[] cells)
    {
        try
        {
            return await scoped.ChangeAsync(Request(kind, period, cells), dm, Ct);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private SaveEmployeeChangesRequest Request(string kind, string period, params EmployeeChangeCellInput[] cells) =>
        new(department.Id, 2026, kind, period, "OTHER", "Nhận thêm việc", cells);

    /// <summary>2 customers of November from the giver to the colleague.</summary>
    private async Task<Guid> RequestAsync()
    {
        await ChangeAsync("MONTH", "M11", Cell(customers, giver, 8m, 6m), Cell(customers, colleague, 8m, 10m));
        return (await db.TargetChangeRequests.AsNoTracking().SingleAsync(r => r.Status == TargetChangeStatuses.Pending)).Id;
    }

    private static EmployeeChangeCellInput Cell(KpiDefinition kpi, Employee employee, decimal from, decimal to) => new(kpi.Id, employee.Id, from, to);

    private decimal Ratio(Employee employee, EvaluationPeriod period) => db.TargetAssignments.AsNoTracking()
        .Single(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == documents.Id && t.EvaluationPeriodId == period.Id).TargetValue;

    private static bool SameCodes((IReadOnlyList<string>, IReadOnlyList<string>) a, (IReadOnlyList<string>, IReadOnlyList<string>) b) =>
        a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2);
}
