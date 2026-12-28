using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>
/// On 10/02/2026 a version gives the branch a KPI it did not have, or one of its KPIs to a second department that has not
/// given targets to its people yet. Nothing is written before both departments confirmed.
/// </summary>
public sealed class PlanVersionAddedKpiTests : SentYearTests
{
    private readonly TargetPlanVersionService versions;
    private readonly Department other;
    private readonly KpiDefinition contracts, rating;
    private readonly Guid branchId;

    public PlanVersionAddedKpiTests()
    {
        branchId = department.ParentDepartmentId!.Value;
        other = new Department { Id = Guid.NewGuid(), Code = "PGD-CL", Name = "PGD Cổ Linh", LevelType = DepartmentLevelType.Department, ParentDepartmentId = branchId, Status = RecordStatus.Active };
        var sales = db.JobPositions.Include(j => j.KpiDefinitions).Single(j => j.Code == "SALES");
        var group = db.KpiGroups.Single();
        contracts = Kpi("KPI_INSURANCE_CNT", group);
        rating = Kpi("KPI_CSAT", group);
        rating.AggregationType = KpiAggregationType.Avg;
        rating.Unit = "điểm/5";
        contracts.Status = rating.Status = KpiStatus.Active;
        db.AddRange(other, contracts, rating, Person("NV015", other.Id, sales));
        sales.KpiDefinitions.Add(contracts);
        sales.KpiDefinitions.Add(rating);
        foreach (var top in db.TargetAssignments.Where(t => t.EmployeeId == null && t.KpiDefinitionId == customers.Id).ToList())
        {
            for (var q = 0; q < 4; q++)
            {
                var quarter = Row(customers, null, top.DepartmentId, quarters[q], 48m, top, TargetSplitDimension.Period);
                foreach (var month in months.Skip(q * 3).Take(3))
                {
                    Row(customers, null, top.DepartmentId, month, 16m, quarter, TargetSplitDimension.Period);
                }
            }
        }

        db.SaveChanges();
        db.ChangeTracker.Clear();
        versions = new TargetPlanVersionService(
            new UnitOfWork(db), db, new AllocationPermissions(admin: true), new TargetChangeLogService(db, TimeProvider.System), notifier,
            new NoOpDepartmentService(), new MemoryStorageService(), new FixedTime(new DateTimeOffset(2026, 2, 10, 3, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task ANewKpi_StartsInALaterQuarter_AndIsWrittenOnceEveryDepartmentConfirmed()
    {
        var draft = await DraftAsync();
        var shaped = await KpisAsync(draft, [new(contracts.Id, department.Id), new(contracts.Id, other.Id)]);
        var empty = shaped.Kpis.Single(k => k.KpiId == contracts.Id);
        Assert.Equal(2, empty.Departments.Count);
        Assert.Null(empty.Branch.Year.Value);
        Assert.All(empty.Departments[0].Quarters, q => Assert.Equal((null, null, true), (q.Value, q.Applied, q.Editable)));

        await CellsAsync(draft, Quarter(contracts, department, 2, 4m), Quarter(contracts, department, 3, 2m));
        var typed = await CellsAsync(draft, Quarter(contracts, other, 2, 9m), Quarter(contracts, other, 3, 5m), Quarter(contracts, other, 4, 8m));
        var refused = await Assert.ThrowsAsync<ValidationException>(() => ApplyAsync(draft));
        Assert.Contains("PGD Hàng Đậu: thiếu quý 4", refused.Message, StringComparison.Ordinal);
        Assert.Equal(TargetPlanVersionKinds.Branch, typed.Kind);
        typed = await CellsAsync(draft, Quarter(contracts, department, 4, 4m));
        var branch = typed.Kpis.Single(k => k.KpiId == contracts.Id).Branch;
        Assert.Equal((32m, null, 13m, 7m, 12m), (branch.Year.Value, branch.Quarters[0].Value, branch.Quarters[1].Value, branch.Quarters[2].Value, branch.Quarters[3].Value));
        Assert.Equal(13m, branch.Months.Skip(3).Take(3).Sum(m => m.Value));
        Assert.All(branch.Months.Take(3), m => Assert.Null(m.Value));

        Assert.Equal("PENDING_DM", (await ApplyAsync(draft)).Status);
        Assert.False(await db.TargetAssignments.AnyAsync(t => t.KpiDefinitionId == contracts.Id));
        var revision = (await versions.GetRevisionAsync(department.Id, 2026, User, Ct))!;
        Assert.All(revision.Changes, c => Assert.True(c.IsNew));
        var kpi = Assert.Single(revision.Kpis);
        Assert.True(kpi.IsNew);
        Assert.Equal([2, 3, 4], kpi.Quarters.Select(q => q.Index));
        Assert.Equal([4m, 2m, 4m], Enumerable.Range(0, 3).Select(q => kpi.Employees.Sum(e => e.Suggested[q])));
        Assert.Equal(["NV032", "NV034", "NV036"], kpi.Employees.Select(e => e.Code));

        await ConfirmAsync(draft, department, Values(contracts, colleague, 2m, 1m, 2m), Values(contracts, giver, 2m, 1m, 2m), Values(contracts, joiner, 0m, 0m, 0m));
        // its year is not given to anybody yet, so there is nothing to split
        Assert.Empty((await versions.GetRevisionAsync(other.Id, 2026, User, Ct))!.Kpis);
        Assert.Equal("APPLIED", (await ConfirmAsync(draft, other)).Status);

        Assert.Equal((32m, 10m, 22m), (await ValueAsync(contracts, branchId, year), await ValueAsync(contracts, department.Id, year), await ValueAsync(contracts, other.Id, year)));
        Assert.Equal((null, 13m), (await ValueAsync(contracts, branchId, quarters[0]), await ValueAsync(contracts, branchId, quarters[1])));
        Assert.Equal((5m, 2m, null), (await ValueAsync(contracts, giver.Id, year), await ValueAsync(contracts, giver.Id, quarters[1]), await ValueAsync(contracts, giver.Id, quarters[0])));
        Assert.Null(await ValueAsync(contracts, joiner.Id, year));
        Assert.All(await db.TargetAssignments.Where(t => t.KpiDefinitionId == contracts.Id).ToListAsync(), t => Assert.Equal((TargetAssignmentStatus.Active, true), (t.Status, t.ApprovedAt.HasValue)));
        // the next version starts from it
        var next = await DraftAsync();
        Assert.Null(next.Kind);
        Assert.Equal(32m, next.Kpis.Single(k => k.KpiId == contracts.Id).Branch.Year.Applied);
    }

    [Fact]
    public async Task ADepartment_IsGivenAKpiOfTheBranch_AndTakenOutAgain()
    {
        var draft = await DraftAsync();
        await KpisAsync(draft, [new(customers.Id, other.Id)]);
        var typed = await CellsAsync(draft, Quarter(customers, other, 4, 10m));

        var kpi = typed.Kpis.Single(k => k.KpiId == customers.Id);
        Assert.Equal((202m, 192m, 58m, 48m), (kpi.Branch.Year.Value, kpi.Branch.Year.Applied, kpi.Branch.Quarters[3].Value, kpi.Branch.Quarters[0].Value));
        Assert.Equal((10m, null), (kpi.Departments[1].Year.Value, kpi.Departments[1].Year.Applied));
        Assert.Equal([department.Id, other.Id], typed.Departments.Select(d => d.DepartmentId));
        Assert.Equal([false, true], typed.Departments.Select(d => d.Changed));
        // emptied, it has nothing of the KPI again
        typed = await CellsAsync(draft, new TargetPlanVersionCellInput(customers.Id, other.Id, "YEAR", 1, null));
        Assert.Equal((192m, null), (typed.Kpis.Single(k => k.KpiId == customers.Id).Branch.Year.Value, typed.Kpis.Single(k => k.KpiId == customers.Id).Departments[1].Year.Value));

        await CellsAsync(draft, new TargetPlanVersionCellInput(customers.Id, other.Id, "YEAR", 1, 12m));
        typed = await KpisAsync(draft, [], [new(customers.Id, other.Id)]);
        Assert.Null(typed.Kind);
        Assert.Equal(192m, typed.Kpis.Single(k => k.KpiId == customers.Id).Branch.Year.Value);
        Assert.Equal(ErrorCodes.TargetInvalidState, (await Assert.ThrowsAsync<ConflictException>(() => KpisAsync(draft, [], [new(customers.Id, department.Id)]))).ErrorCode);
    }

    [Fact]
    public async Task ANewAverage_HasTheLevelOfItsYearInEveryQuarter_AndNobodyGetsItEasier()
    {
        var draft = await DraftAsync();
        await KpisAsync(draft, [new(rating.Id, department.Id)]);
        await CellsAsync(draft, new(rating.Id, null, "YEAR", 1, 4.5m), new(rating.Id, department.Id, "YEAR", 1, 4.6m));
        var typed = await CellsAsync(draft, new TargetPlanVersionCellInput(rating.Id, department.Id, "QUARTER", 1, null));
        var kpi = typed.Kpis.Single(k => k.KpiId == rating.Id);
        Assert.Equal((4.5m, 4.5m), (kpi.Branch.Year.Value, kpi.Branch.Quarters[0].Value));
        Assert.Equal((4.6m, null, 4.6m), (kpi.Departments[0].Year.Value, kpi.Departments[0].Quarters[0].Value, kpi.Departments[0].Quarters[1].Value));

        await ApplyAsync(draft);
        var employees = Assert.Single((await versions.GetRevisionAsync(department.Id, 2026, User, Ct))!.Kpis).Employees;
        Assert.All(employees, e => Assert.Equal([4.6m, 4.6m, 4.6m], e.Suggested));
        await Assert.ThrowsAsync<ValidationException>(() => ConfirmAsync(
            draft, department, Values(rating, colleague, 4.6m, 4.6m, 4.6m), Values(rating, giver, 4.4m, 4.6m, 4.6m), Values(rating, joiner, 4.6m, 4.6m, 4.6m)));
        await ConfirmAsync(draft, department, Values(rating, colleague, 4.6m, 4.6m, 4.6m), Values(rating, giver, 4.8m, 4.6m, 4.6m), Values(rating, joiner, 4.6m, 4.6m, 4.6m));

        Assert.Equal((4.6m, 4.8m, 4.6m), (await ValueAsync(rating, giver.Id, year), await ValueAsync(rating, giver.Id, quarters[1]), await ValueAsync(rating, joiner.Id, quarters[3])));
        Assert.Equal((4.5m, 4.6m), (await ValueAsync(rating, branchId, year), await ValueAsync(rating, department.Id, months[11])));
    }

    [Fact]
    public async Task WhatCannotBeGiven_IsRefused()
    {
        var draft = await DraftAsync();
        var cards2 = await db.KpiDefinitions.SingleAsync(k => k.Id == contracts.Id);
        cards2.Status = KpiStatus.Inactive;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        async Task<string?> CodeAsync(Guid kpi, Guid? unit) =>
            (await Assert.ThrowsAsync<BusinessRuleException>(() => KpisAsync(draft, [new(kpi, unit)]))).ErrorCode;

        Assert.Equal(ErrorCodes.TargetImportKpiInactive, await CodeAsync(contracts.Id, null));
        Assert.Equal(ErrorCodes.TargetDepartmentNotInBranch, await CodeAsync(rating.Id, Guid.NewGuid()));
        db.Employees.Single(e => e.EmployeeCode == "NV015").Status = EmployeeStatus.Terminated;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(ErrorCodes.TargetDepartmentNotEligible, await CodeAsync(rating.Id, other.Id));

        // a KPI somebody works on has to be given to them
        await KpisAsync(draft, [new(rating.Id, null)]);
        await CellsAsync(draft, new TargetPlanVersionCellInput(rating.Id, null, "YEAR", 1, 4.5m));
        Assert.Contains("chưa giao cho phòng nào", (await Assert.ThrowsAsync<ValidationException>(() => ApplyAsync(draft))).Message, StringComparison.Ordinal);
        // what is in effect keeps a number
        await Assert.ThrowsAsync<ValidationException>(() => CellsAsync(draft, new TargetPlanVersionCellInput(customers.Id, department.Id, "QUARTER", 4, null)));
    }

    // ---------------------------------------------------------------- calls

    private async Task<TargetPlanVersionDetailDto> DraftAsync() =>
        await Clean(versions.CreateAsync(new CreateTargetPlanVersionRequest(branchId, 2026, "Bán bảo hiểm"), User, Ct));

    private Task<TargetPlanVersionDetailDto> KpisAsync(
        TargetPlanVersionDetailDto draft, TargetPlanVersionKpiInput[] add, TargetPlanVersionKpiInput[]? remove = null) =>
        Clean(versions.SaveKpisAsync(draft.Id, new SaveTargetPlanVersionKpisRequest(add, remove), User, Ct));

    private static TargetPlanVersionCellInput Quarter(KpiDefinition kpi, Department unit, int quarter, decimal value) => new(kpi.Id, unit.Id, "QUARTER", quarter, value);

    private Task<TargetPlanVersionDetailDto> CellsAsync(TargetPlanVersionDetailDto draft, params TargetPlanVersionCellInput[] cells) =>
        Clean(versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(cells), User, Ct));

    private Task<TargetPlanVersionDetailDto> ApplyAsync(TargetPlanVersionDetailDto draft) =>
        Clean(versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("DOCUMENT", "Theo văn bản"), User, Ct));

    private static EmployeeRevisionRowInput Values(KpiDefinition kpi, Employee employee, params decimal[] values) => new(kpi.Id, employee.Id, values);

    private Task<EmployeeRevisionDto> ConfirmAsync(TargetPlanVersionDetailDto draft, Department unit, params EmployeeRevisionRowInput[] rows) =>
        Clean(versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(unit.Id, draft.Id, rows), User, Ct));

    /// <summary>Every request starts with nothing tracked.</summary>
    private async Task<T> Clean<T>(Task<T> call)
    {
        try
        {
            return await call;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task<decimal?> ValueAsync(KpiDefinition kpi, Guid owner, EvaluationPeriod period) => (await db.TargetAssignments.AsNoTracking()
        .SingleOrDefaultAsync(t => t.KpiDefinitionId == kpi.Id && (t.EmployeeId == owner || t.DepartmentId == owner) && t.EvaluationPeriodId == period.Id))?.TargetValue;
}
