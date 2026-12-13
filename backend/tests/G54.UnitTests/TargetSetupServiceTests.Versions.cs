using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>Versions of a published year plan: create, edit by period, impact, apply (contract "Year plan: new version …").</summary>
public sealed partial class TargetSetupServiceTests
{
    [Fact]
    public async Task CreateVersion_CopiesTheTargetsInEffect_AfterVersionOne()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: false);
        var versions = Versions(f);

        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Giảm Q4"), f.UserId, CancellationToken.None);

        Assert.Equal((2, "DRAFT"), (draft.Number, draft.Status));
        var first = await f.Db.TargetPlanVersions.SingleAsync(v => v.Number == 1);
        Assert.Equal(("Phát hành ban đầu", "APPLIED"), (first.Name, first.Status));
        var kpi = Assert.Single(draft.Kpis);
        var dept = kpi.Departments.Single(d => d.DepartmentId == deptA);
        Assert.Equal(600m, dept.Year.Value);
        Assert.Equal(600m, dept.Year.Applied);
        Assert.Equal([60m, 70m, 70m], dept.Months.Skip(9).Select(m => m.Value));
        Assert.Equal(1000m, kpi.Branch.Year.Value);
        Assert.All(draft.Departments, d => Assert.Equal("UNCHANGED", d.Status));
    }

    [Fact]
    public async Task CreateVersion_InvalidRequests_AreRejected()
    {
        var f = await CreateAsync();
        var (draftYear, _, _) = await PlanWithQuartersAsync(f, 2028);
        var versions = Versions(f);

        await Assert.ThrowsAsync<ValidationException>(() => versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, draftYear, " "), f.UserId, CancellationToken.None));
        var notPublished = await Assert.ThrowsAsync<ConflictException>(() => versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, draftYear, "V"), f.UserId, CancellationToken.None));
        Assert.Equal(ErrorCodes.TargetInvalidState, notPublished.ErrorCode);

        var (year, _, _) = await PublishedPlanAsync(f, storeVersionOne: true, year: 2029);
        await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "V2"), f.UserId, CancellationToken.None);
        await Assert.ThrowsAsync<ConflictException>(() => versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "V3"), f.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task SaveCells_YearSpreadsOverTheOpenMonths_KeepingTheLockedOnes()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        await LockMonthsAsync(f, year, 1, 2, 3, 4, 5, 6);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Tăng nửa cuối"), f.UserId, CancellationToken.None);

        var edited = await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "YEAR", 1, 700m)]), f.UserId, CancellationToken.None);

        var kpi = Assert.Single(edited.Kpis);
        var dept = kpi.Departments.Single(d => d.DepartmentId == deptA);
        Assert.Equal(700m, dept.Year.Value);
        Assert.Equal([30m, 30m, 40m, 50m, 50m, 50m], dept.Months.Take(6).Select(m => m.Value));
        Assert.All(dept.Months.Take(6), m => Assert.False(m.Editable));
        Assert.Equal(450m, dept.Months.Skip(6).Sum(m => m.Value));
        Assert.Equal(dept.Months.Skip(9).Sum(m => m.Value), dept.Quarters[3].Value);
        Assert.Equal(1100m, kpi.Branch.Year.Value);
        Assert.Equal(kpi.Departments.Sum(d => d.Months[11].Value), kpi.Branch.Months[11].Value);
        Assert.Equal("CONFIRMED", edited.Departments.Single(d => d.DepartmentId == deptA).Status);
        Assert.Equal("UNCHANGED", edited.Departments.Single(d => d.DepartmentId == deptB).Status);
    }

    [Fact]
    public async Task SaveCells_InvalidEdits_AreRejected()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        await LockMonthsAsync(f, year, 1, 2, 3, 4, 5, 6);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "V"), f.UserId, CancellationToken.None);
        Task Edit(Guid? dept, string type, int index, decimal value) => versions.SaveCellsAsync(draft.Id,
            new SaveTargetPlanVersionCellsRequest([new TargetPlanVersionCellInput(f.NonRatioKpiId, dept, type, index, value)]), f.UserId, CancellationToken.None);

        var locked = await Assert.ThrowsAsync<ConflictException>(() => Edit(deptA, "MONTH", 2, 10m));
        Assert.Equal(ErrorCodes.PeriodLocked, locked.ErrorCode);
        await Assert.ThrowsAsync<ValidationException>(() => Edit(deptA, "YEAR", 1, 200m));
        await Assert.ThrowsAsync<ValidationException>(() => Edit(null, "YEAR", 1, 2000m));
        await Assert.ThrowsAsync<ValidationException>(() => Edit(deptA, "MONTH", 12, -1m));
        await Assert.ThrowsAsync<ValidationException>(() => Edit(deptA, "WEEK", 1, 1m));
    }

    [Fact]
    public async Task Apply_WithoutEmployeeTargets_WritesTheNewNumbersAndSupersedesTheOldVersion()
    {
        var f = await CreateAsync();
        var (year, _, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Giảm T12"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "MONTH", 12, 30m)]), f.UserId, CancellationToken.None);

        var impact = await versions.GetImpactAsync(draft.Id, f.UserId, CancellationToken.None);
        Assert.Contains(impact.Departments, c => c.DepartmentId == deptB && c.PeriodCode == $"{year}-12" && c.OldValue == 40m && c.NewValue == 30m);
        Assert.Contains(impact.Departments, c => c.DepartmentId == null && c.PeriodCode == $"{year}" && c.NewValue == 990m);
        Assert.Empty(impact.Employees);
        await Assert.ThrowsAsync<ValidationException>(() => versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest(" "), f.UserId, CancellationToken.None));

        var applied = await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("Thị trường giảm"), f.UserId, CancellationToken.None);

        Assert.Equal("APPLIED", applied.Status);
        Assert.Equal("SUPERSEDED", (await f.Db.TargetPlanVersions.SingleAsync(v => v.Number == 1)).Status);
        var plan = Assert.Single((await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis);
        Assert.Equal(990m, plan.Year.Value);
        Assert.Equal(390m, plan.Departments.Single(d => d.DepartmentId == deptB).Year.Value);
        Assert.Equal(30m, plan.Departments.Single(d => d.DepartmentId == deptB).Months[11].Value);
        await Assert.ThrowsAsync<ConflictException>(() => versions.DeleteAsync(draft.Id, f.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task Apply_DepartmentWithEmployeeTargets_WaitsForTheManagerAndWritesNothing()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        var deptYear = await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == deptA && t.SplitDimension == TargetSplitDimension.Org);
        var employees = await f.Db.Employees.Where(e => e.DepartmentId == deptA).Select(e => e.Id).ToListAsync();
        f.Db.TargetAssignments.Add(new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = deptYear.Id,
            EmployeeId = employees[0],
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = deptYear.EvaluationPeriodId,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = 600m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = deptYear.EffectiveFrom,
        });
        await f.Db.SaveChangesAsync();
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Tăng"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 260m)]), f.UserId, CancellationToken.None);

        var impact = await versions.GetImpactAsync(draft.Id, f.UserId, CancellationToken.None);
        var employee = Assert.Single(impact.Employees);
        Assert.Equal((600m, 660m, false), (employee.OldValue, employee.NewValue, employee.BelowActual));

        var pending = await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("Đẩy Q4"), f.UserId, CancellationToken.None);

        Assert.Equal("PENDING_DM", pending.Status);
        Assert.Equal("WAITING_DM", pending.Departments.Single(d => d.DepartmentId == deptA).Status);
        Assert.Equal(600m, (await f.Db.TargetAssignments.AsNoTracking().SingleAsync(t => t.Id == deptYear.Id)).TargetValue);
    }

    /// <summary>
    /// The year plan of <paramref name="year"/> published with months (department A 600, department B 400). With
    /// <paramref name="storeVersionOne"/> the real draft service stores version #1 at publish.
    /// </summary>
    private static async Task<(int Year, Guid DeptA, Guid DeptB)> PublishedPlanAsync(Fixture f, bool storeVersionOne, int year = 2029)
    {
        var (planYear, deptA, deptB) = await PlanWithQuartersAsync(f, year);
        decimal[][] monthsA = [[30m, 30m, 40m], [50m, 50m, 50m], [50m, 50m, 50m], [60m, 70m, 70m]];
        await f.Service.SaveYearPlanMonthsAsync(new SaveYearPlanMonthsRequest(f.BranchId, planYear,
        [
            .. Enumerable.Range(1, 4).Select(q => new YearPlanMonthInput(f.NonRatioKpiId, deptA, q, [.. monthsA[q - 1].Select(v => (decimal?)v)])),
            .. Enumerable.Range(1, 4).Select(q => new YearPlanMonthInput(f.NonRatioKpiId, deptB, q, [30m, 30m, 40m])),
        ]), f.UserId, CancellationToken.None);
        var service = storeVersionOne ? WithDrafts(f) : f.Service;
        var branchYearId = Assert.Single((await service.GetYearPlanAsync(f.BranchId, planYear, f.UserId, CancellationToken.None)).Kpis).BranchYearId;
        await service.PublishAsync(branchYearId, f.UserId, CancellationToken.None);
        return (planYear, deptA, deptB);
    }

    private static async Task LockMonthsAsync(Fixture f, int year, params int[] months)
    {
        foreach (var period in await f.Db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == year).ToListAsync())
        {
            if (months.Contains(period.StartDate.Month))
            {
                period.Status = PeriodStatus.Locked;
            }
        }

        await f.Db.SaveChangesAsync();
    }

    private static TargetPlanVersionService Versions(Fixture f) => new(
        new UnitOfWork(f.Db), f.Db, new AllocationPermissions(admin: true), new NoOpTargetChangeLogService(),
        new RecordingNotifier(), new NoOpDepartmentService());
}
