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
        Assert.Equal("WAITING_DM", edited.Departments.Single(d => d.DepartmentId == deptA).Status);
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
    public async Task Apply_WithoutEmployeeTargets_TheManagerConfirmsTheNumbers_AndTheOldVersionIsSuperseded()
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
        await Assert.ThrowsAsync<ValidationException>(() => versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", " "), f.UserId, CancellationToken.None));

        var pending = await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Thị trường giảm"), f.UserId, CancellationToken.None);
        Assert.Equal("PENDING_DM", pending.Status);
        var applied = await versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptB, draft.Id, []), f.UserId, CancellationToken.None);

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

        var pending = await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Đẩy Q4"), f.UserId, CancellationToken.None);

        Assert.Equal("PENDING_DM", pending.Status);
        Assert.Equal("WAITING_DM", pending.Departments.Single(d => d.DepartmentId == deptA).Status);
        Assert.Equal(600m, (await f.Db.TargetAssignments.AsNoTracking().SingleAsync(t => t.Id == deptYear.Id)).TargetValue);
    }

    [Theory]
    [InlineData(PeriodType.Month, PeriodStatus.Locked, false, false)]
    [InlineData(PeriodType.Month, PeriodStatus.Closed, false, false)]
    [InlineData(PeriodType.Quarter, PeriodStatus.Locked, false, false)]
    [InlineData(PeriodType.Year, PeriodStatus.Open, true, false)]
    [InlineData(PeriodType.Month, PeriodStatus.Locked, false, true)]
    [InlineData(PeriodType.Month, PeriodStatus.Closed, false, true)]
    [InlineData(PeriodType.Quarter, PeriodStatus.Locked, false, true)]
    [InlineData(PeriodType.Year, PeriodStatus.Open, true, true)]
    public async Task ApplyOrConfirm_PeriodLockedAfterEdit_RejectsWholeVersion(
        PeriodType type, PeriodStatus status, bool hardLocked, bool confirm)
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        (await f.Db.Departments.SingleAsync(d => d.Id == f.BranchId)).Code = "CN-HN";
        var otherBranch = new Department { Code = "CN-HL", Name = "CN-HL", LevelType = DepartmentLevelType.Branch };
        f.Db.Departments.Add(otherBranch);
        var december = await f.Db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Month && p.StartDate == new DateOnly(year, 12, 1));
        f.Db.TargetAssignments.Add(new TargetAssignment
        {
            DepartmentId = otherBranch.Id,
            EvaluationPeriodId = december.Id,
            KpiDefinitionId = f.NonRatioKpiId,
            TargetValue = 99m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = december.StartDate,
        });
        await f.Db.SaveChangesAsync();
        var employee = confirm ? await EmployeeTargetAsync(f, deptA, [100m, 150m, 150m, 200m]) : Guid.Empty;
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "V2"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "MONTH", 12, 50m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "MONTH", 11, 45m),
        ]), f.UserId, CancellationToken.None);
        var request = new ApplyTargetPlanVersionRequest("CORRECTION", "Điều chỉnh");
        if (confirm)
        {
            await versions.ApplyAsync(draft.Id, request, f.UserId, CancellationToken.None);
        }

        var date = new DateOnly(year, 12, 1);
        var period = await f.Db.EvaluationPeriods.SingleAsync(p => p.PeriodType == type && p.StartDate <= date && p.EndDate >= date);
        period.Status = status;
        period.HardLockedThrough = hardLocked ? date : null;
        await f.Db.SaveChangesAsync();
        var before = await f.Db.TargetAssignments.OrderBy(t => t.Id).Select(t => new { t.Id, t.TargetValue }).ToListAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() => confirm
            ? (Task)versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptA, draft.Id,
                [new EmployeeRevisionRowInput(f.NonRatioKpiId, employee, [180m])]), f.UserId, CancellationToken.None)
            : versions.ApplyAsync(draft.Id, request, f.UserId, CancellationToken.None));

        Assert.Equal(hardLocked ? ErrorCodes.MonthHardLocked : ErrorCodes.PeriodLocked, error.ErrorCode);
        f.Db.ChangeTracker.Clear();
        Assert.Equal(before, await f.Db.TargetAssignments.OrderBy(t => t.Id).Select(t => new { t.Id, t.TargetValue }).ToListAsync());
        Assert.Equal(confirm ? "PENDING_DM" : "DRAFT", await f.Db.TargetPlanVersions.Where(v => v.Id == draft.Id).Select(v => v.Status).SingleAsync());
        Assert.Equal("APPLIED", await f.Db.TargetPlanVersions.Where(v => v.Number == 1).Select(v => v.Status).SingleAsync());
        Assert.Empty(await f.Db.TargetPlanVersionEmployeeLines.ToListAsync());
    }

    [Fact]
    public async Task Impact_LeavesOutTheEmployeesWhoKeepTheSameNumber()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        await EmployeeTargetAsync(f, deptA, [50m, 75m, 75m, 100m]);
        await EmployeeTargetAsync(f, deptA, [50m, 75m, 75m, 100m], await NewEmployeeAsync(f, deptA));
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Thêm 1"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 201m)]), f.UserId, CancellationToken.None);

        // one more account can only go to one of the two
        var impact = await versions.GetImpactAsync(draft.Id, f.UserId, CancellationToken.None);
        Assert.Equal((300m, 301m), impact.Employees.Where(e => !e.PeriodCode.Contains('Q', StringComparison.Ordinal)).Select(e => (e.OldValue, e.NewValue)).Single());
        Assert.Equal((100m, 101m), impact.Employees.Where(e => e.PeriodCode.Contains('Q', StringComparison.Ordinal)).Select(e => (e.OldValue, e.NewValue)).Single());
    }

    [Fact]
    public async Task Revision_EachManagerResplits_TheLastConfirmationWritesBranchDepartmentsAndEmployees()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var empA = await EmployeeTargetAsync(f, deptA, [100m, 150m, 150m, 200m]);
        var empB = await EmployeeTargetAsync(f, deptB, [100m, 100m, 100m, 100m]);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m),
        ]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Dời 20 sang B"), f.UserId, CancellationToken.None);

        var revision = (await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!;
        Assert.Equal(("WAITING", 2, 0), (revision.Status, revision.DepartmentCount, revision.ConfirmedCount));
        Assert.Contains(revision.Changes, c => c.PeriodCode.EndsWith("Q4", StringComparison.Ordinal) && c.OldValue == 200m && c.NewValue == 180m);
        var kpi = Assert.Single(revision.Kpis);
        var quarter = Assert.Single(kpi.Quarters);
        Assert.Equal((4, 200m, 180m), (quarter.Index, quarter.OldValue, quarter.NewValue));
        var employee = Assert.Single(kpi.Employees);
        Assert.Equal((empA, 200m, 180m), (employee.EmployeeId, employee.Current[0], employee.Suggested[0]));
        Assert.Null(employee.Confirmed);

        // the employees must add up to the new number
        await Assert.ThrowsAsync<ValidationException>(() => versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [170m])]), f.UserId, CancellationToken.None));
        var confirmed = await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [180m])]), f.UserId, CancellationToken.None);
        Assert.Equal(("CONFIRMED", 1), (confirmed.Status, confirmed.ConfirmedCount));
        Assert.Equal([180m], confirmed.Kpis.Single().Employees.Single().Confirmed);

        // nothing changes until department B confirms too
        var deptYearA = await f.Db.TargetAssignments.AsNoTracking().SingleAsync(t => t.DepartmentId == deptA && t.SplitDimension == TargetSplitDimension.Org && t.EmployeeId == null);
        Assert.Equal(600m, deptYearA.TargetValue);

        var applied = await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptB, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [120m])]), f.UserId, CancellationToken.None);

        Assert.Equal("APPLIED", applied.Status);
        f.Db.ChangeTracker.Clear();
        Assert.Equal(580m, (await f.Db.TargetAssignments.SingleAsync(t => t.Id == deptYearA.Id)).TargetValue);
        var yearA = await f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == empA && t.SplitDimension == TargetSplitDimension.Org);
        var yearB = await f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == empB && t.SplitDimension == TargetSplitDimension.Org);
        Assert.Equal((580m, 420m), (yearA.TargetValue, yearB.TargetValue));
        Assert.Equal(180m, (await f.Db.TargetAssignments.Where(t => t.ParentAssignmentId == yearA.Id).OrderBy(t => t.EvaluationPeriod.StartDate).ToListAsync()).Last().TargetValue);
        Assert.Equal("APPLIED", (await f.Db.TargetPlanVersions.SingleAsync(v => v.Id == draft.Id)).Status);
        Assert.Null(await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task Revision_EveryConfirmation_TellsTheManagerOfThatBranch()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var empA = await EmployeeTargetAsync(f, deptA, [100m, 150m, 150m, 200m]);
        var empB = await EmployeeTargetAsync(f, deptB, [100m, 100m, 100m, 100m]);
        var manager = await BranchManagerAsync(f, f.BranchId);
        await BranchManagerAsync(f, deptA); // the position alone is not enough: another unit
        var notifier = new RecordingNotifier();
        var versions = Versions(f, notifier);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m),
        ]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Dời 20 sang B"), f.UserId, CancellationToken.None);
        notifier.Drafts.Clear();

        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [180m])]), f.UserId, CancellationToken.None);

        var first = Assert.Single(notifier.Drafts);
        Assert.Equal((manager, f.BranchId, NotificationSeverity.Important), (first.RecipientEmployeeId, first.RelatedId, first.Severity));
        Assert.EndsWith("đã xác nhận chỉ tiêu", first.Title, StringComparison.Ordinal);
        Assert.EndsWith("1/2 phòng đã xác nhận.", first.Body, StringComparison.Ordinal);

        notifier.Drafts.Clear();
        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptB, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [120m])]), f.UserId, CancellationToken.None);

        Assert.EndsWith("số mới đã có hiệu lực.", Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == manager).Body, StringComparison.Ordinal);
        Assert.Contains(notifier.Drafts, d => d.RecipientEmployeeId == empA && d.RelatedId == null);
    }

    [Fact]
    public async Task Versions_TheLongestNameAndReasonAreTaken_OneMoreCharacterIsNot()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        var versions = Versions(f);
        Task<TargetPlanVersionDetailDto> Create(int length) => versions.CreateAsync(
            new CreateTargetPlanVersionRequest(f.BranchId, year, new string('a', length)), f.UserId, CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() => Create(121));
        var draft = await Create(120);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m)]), f.UserId, CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() => versions.ApplyAsync(
            draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", new string('a', 501)), f.UserId, CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() => versions.ApplyAsync(
            draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Lý do", new string('1', 51)), f.UserId, CancellationToken.None));
        var sent = await versions.ApplyAsync(
            draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", new string('a', 500), new string('1', 50)), f.UserId, CancellationToken.None);
        Assert.Equal((500, 50), (sent.Reason!.Length, sent.Document!.Number!.Length));
    }

    [Fact]
    public async Task SaveCells_YearDownToTheClosedMonths_LeavesZeroForTheRest_AndNotLower()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        await LockMonthsAsync(f, year, 1, 2, 3, 4, 5, 6); // 250 of the 600 is closed
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "V"), f.UserId, CancellationToken.None);
        Task<TargetPlanVersionDetailDto> Year(decimal value) => versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "YEAR", 1, value)]), f.UserId, CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() => Year(249m));
        var dept = Assert.Single((await Year(250m)).Kpis).Departments.Single(d => d.DepartmentId == deptA);

        Assert.Equal(250m, dept.Year.Value);
        Assert.All(dept.Months.Skip(6), m => Assert.Equal(0m, m.Value));
    }

    [Fact]
    public async Task Revision_ConfirmingAgainWhileWaiting_CountsOnce_AndTheNewestSplitTakesEffect()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var empA = await EmployeeTargetAsync(f, deptA, [50m, 75m, 75m, 100m]);
        var second = await EmployeeTargetAsync(f, deptA, [50m, 75m, 75m, 100m], await NewEmployeeAsync(f, deptA));
        var empB = await EmployeeTargetAsync(f, deptB, [100m, 100m, 100m, 100m]);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m),
        ]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Dời 20 sang B"), f.UserId, CancellationToken.None);
        Task<EmployeeRevisionDto> ConfirmA(decimal first, decimal other) => versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id,
                [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [first]), new EmployeeRevisionRowInput(f.NonRatioKpiId, second, [other])]),
            f.UserId, CancellationToken.None);

        Assert.Equal(1, (await ConfirmA(90m, 90m)).ConfirmedCount);
        Assert.Equal(1, (await ConfirmA(100m, 80m)).ConfirmedCount);
        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptB, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [120m])]), f.UserId, CancellationToken.None);

        f.Db.ChangeTracker.Clear();
        var years = await f.Db.TargetAssignments
            .Where(t => (t.EmployeeId == empA || t.EmployeeId == second) && t.SplitDimension == TargetSplitDimension.Org)
            .ToDictionaryAsync(t => t.EmployeeId!.Value, t => t.TargetValue);
        Assert.Equal((300m, 280m), (years[empA], years[second]));
    }

    [Fact]
    public async Task Revision_EmployeesChangedAfterConfirming_SendsTheDepartmentBackToWaiting()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var empA = await EmployeeTargetAsync(f, deptA, [100m, 150m, 150m, 200m]);
        var empB = await EmployeeTargetAsync(f, deptB, [100m, 100m, 100m, 100m]);
        var notifier = new RecordingNotifier();
        var versions = Versions(f, notifier);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m),
        ]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Dời 20 sang B"), f.UserId, CancellationToken.None);
        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [180m])]), f.UserId, CancellationToken.None);
        await Assert.ThrowsAsync<ValidationException>(() => versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptB, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [120m])]), f.UserId, CancellationToken.None));

        // department A gives the KPI to a second employee after confirming: its split is no longer complete
        await EmployeeTargetAsync(f, deptA, [0m, 0m, 0m, 0m], await NewEmployeeAsync(f, deptA));
        var manager = await BranchManagerAsync(f, f.BranchId);
        var result = await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptB, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [120m])]), f.UserId, CancellationToken.None);

        Assert.Contains("phải chia lại", Assert.Single(notifier.Drafts, d => d.RecipientEmployeeId == manager).Body, StringComparison.Ordinal);
        Assert.Equal(("CONFIRMED", 1), (result.Status, result.ConfirmedCount));
        var again = (await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!;
        Assert.Equal("WAITING", again.Status);
        Assert.Equal(2, again.Kpis.Single().Employees.Count);
        Assert.Equal("PENDING_DM", (await f.Db.TargetPlanVersions.AsNoTracking().SingleAsync(v => v.Id == draft.Id)).Status);
    }

    [Fact]
    public async Task Revision_EmployeesUnderATeam_TheTeamRowsAddUpAgain()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var deptYearA = await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == deptA && t.SplitDimension == TargetSplitDimension.Org && t.EmployeeId == null);
        var team = await TargetRowsAsync(f, deptYearA.Id, null, [100m, 150m, 150m, 200m]);
        var empA = await f.Db.Employees.Where(e => e.DepartmentId == deptA).Select(e => e.Id).FirstAsync();
        await TargetRowsAsync(f, team, empA, [100m, 150m, 150m, 200m]);
        var empB = await EmployeeTargetAsync(f, deptB, [100m, 100m, 100m, 100m]);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m),
        ]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Dời 20 sang B"), f.UserId, CancellationToken.None);

        var employee = Assert.Single((await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!.Kpis.Single().Employees);
        Assert.Equal((empA, 180m), (employee.EmployeeId, employee.Suggested[0]));
        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [180m])]), f.UserId, CancellationToken.None);
        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptB, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [120m])]), f.UserId, CancellationToken.None);

        f.Db.ChangeTracker.Clear();
        var teamRow = await f.Db.TargetAssignments.SingleAsync(t => t.Id == team);
        var teamQuarters = await f.Db.TargetAssignments.Where(t => t.ParentAssignmentId == team && t.SplitDimension == TargetSplitDimension.Period)
            .OrderBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync();
        Assert.Equal(580m, teamRow.TargetValue);
        Assert.Equal([100m, 150m, 150m, 180m], teamQuarters);
    }

    [Fact]
    public async Task Revision_AnEmployeeAndTeamWithoutTheQuarter_GetTheQuarterRowAdded()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var deptYearA = await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == deptA && t.SplitDimension == TargetSplitDimension.Org && t.EmployeeId == null);
        var team = await TargetRowsAsync(f, deptYearA.Id, null, [100m, 150m, 150m, 200m]);
        var empA = await f.Db.Employees.Where(e => e.DepartmentId == deptA).Select(e => e.Id).FirstAsync();
        var employeeYear = await TargetRowsAsync(f, team, empA, [100m, 150m, 150m, 200m]);
        var q4 = await f.Db.TargetAssignments.Where(t => (t.ParentAssignmentId == team || t.ParentAssignmentId == employeeYear) && t.EvaluationPeriod.StartDate.Month == 10).ToListAsync();
        f.Db.TargetAssignments.RemoveRange(q4);
        await f.Db.SaveChangesAsync();
        var empB = await EmployeeTargetAsync(f, deptB, [100m, 100m, 100m, 100m]);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m),
        ]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Dời 20 sang B"), f.UserId, CancellationToken.None);

        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [180m])]), f.UserId, CancellationToken.None);
        await versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptB, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [120m])]), f.UserId, CancellationToken.None);

        f.Db.ChangeTracker.Clear();
        async Task<List<decimal>> QuartersOf(Guid yearId) => await f.Db.TargetAssignments
            .Where(t => t.ParentAssignmentId == yearId && t.SplitDimension == TargetSplitDimension.Period && t.Status == TargetAssignmentStatus.Active)
            .OrderBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync();
        Assert.Equal([100m, 150m, 150m, 180m], await QuartersOf(employeeYear));
        Assert.Equal([100m, 150m, 150m, 180m], await QuartersOf(team));
        Assert.Equal(580m, (await f.Db.TargetAssignments.SingleAsync(t => t.Id == team)).TargetValue);
        var teamQ4 = await f.Db.TargetAssignments.SingleAsync(t => t.ParentAssignmentId == team && t.EvaluationPeriod.StartDate.Month == 10);
        Assert.Equal((deptA, (Guid?)null), (teamQ4.DepartmentId!.Value, teamQ4.EmployeeId));
    }

    [Fact]
    public async Task Revision_EveryChangedDepartmentConfirms_AlsoWithNothingToSplit()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        await EmployeeTargetAsync(f, deptA, [100m, 150m, 150m, 200m]);
        var versions = Versions(f);

        // months moved inside Q4: the employees' quarters do not change, the manager still confirms the department's months
        var months = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời tháng"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(months.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "MONTH", 10, 70m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "MONTH", 11, 60m),
        ]), f.UserId, CancellationToken.None);
        var sent = await versions.ApplyAsync(months.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Dời tháng 11 sang 10"), f.UserId, CancellationToken.None);
        Assert.Equal("PENDING_DM", sent.Status);
        Assert.Empty((await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!.Kpis);
        var applied = await versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptA, months.Id, []), f.UserId, CancellationToken.None);
        Assert.Equal("APPLIED", applied.Status);

        // department B holds the KPI only through an empty team: it waits, but has nobody to split to
        var deptYearB = await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == deptB && t.SplitDimension == TargetSplitDimension.Org && t.EmployeeId == null);
        await TargetRowsAsync(f, deptYearB.Id, null, [0m, 0m, 0m, 0m]);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Tăng Q4 B"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m)]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Tăng B"), f.UserId, CancellationToken.None);

        var revision = (await versions.GetRevisionAsync(deptB, year, f.UserId, CancellationToken.None))!;
        Assert.Empty(revision.Kpis);
        Assert.Contains(revision.Changes, c => c.NewValue == 120m && c.Unit == "VND");
        var result = await versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptB, draft.Id, []), f.UserId, CancellationToken.None);
        Assert.Equal("APPLIED", result.Status);
    }

    [Fact]
    public async Task Revision_ConfirmingAQuarterLockedWhileWaiting_IsRejected_AndTheBmCancelsTheVersion()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        var empA = await EmployeeTargetAsync(f, deptA, [100m, 150m, 150m, 200m]);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Giảm Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m)]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Giảm"), f.UserId, CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() => versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, null!), f.UserId, CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() => versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, null!)]), f.UserId, CancellationToken.None));

        var q4 = await f.Db.EvaluationPeriods.SingleAsync(p => p.PeriodType == PeriodType.Quarter && p.StartDate.Year == year && p.StartDate.Month == 10);
        q4.Status = PeriodStatus.Locked;
        await f.Db.SaveChangesAsync();
        var locked = await Assert.ThrowsAsync<ConflictException>(() => versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [180m])]), f.UserId, CancellationToken.None));
        Assert.Equal(ErrorCodes.PeriodLocked, locked.ErrorCode);
        f.Db.ChangeTracker.Clear();
        Assert.Equal("PENDING_DM", (await f.Db.TargetPlanVersions.SingleAsync(v => v.Id == draft.Id)).Status);

        // the BM cancels the blocked version: nothing was written, the year takes a new version again
        await versions.DeleteAsync(draft.Id, f.UserId, CancellationToken.None);
        Assert.False(await f.Db.TargetPlanVersions.AnyAsync(v => v.Id == draft.Id));
        Assert.False(await f.Db.TargetPlanVersionDepartments.AnyAsync(d => d.VersionId == draft.Id));
        Assert.Null(await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None));
        // a manager who still has the page open and confirms now
        await Assert.ThrowsAsync<NotFoundException>(() => versions.ConfirmRevisionAsync(
            new ConfirmEmployeeRevisionRequest(deptA, draft.Id, [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [180m])]), f.UserId, CancellationToken.None));
        var next = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Làm lại"), f.UserId, CancellationToken.None);
        Assert.Equal("DRAFT", next.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Revision_QuarterWithMonths_KeepsTheClosedMonthAndMovesTheRestOverTheOpenOnes(bool hardLocked)
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        var empA = await EmployeeTargetAsync(f, deptA, [100m, 150m, 150m, 200m]);
        var newcomer = new Employee
        {
            Id = Guid.NewGuid(),
            EmployeeCode = "YPNEW2",
            FullName = "Newcomer",
            Email = "yp-new2@test.com",
            DepartmentId = deptA,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        f.Db.Employees.Add(newcomer);
        await f.Db.SaveChangesAsync();
        var empB = await EmployeeTargetAsync(f, deptA, [0m, 0m, 0m, 0m], newcomer.Id);

        // A's Q4 is split into months 70 / 60 / 70 and October is locked
        var q4 = await f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == empA && t.EvaluationPeriod.PeriodType == PeriodType.Quarter && t.EvaluationPeriod.StartDate.Month == 10);
        var months = await f.Db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Month && p.StartDate.Year == year && p.StartDate.Month >= 10).OrderBy(p => p.StartDate).ToListAsync();
        f.Db.TargetAssignments.AddRange(months.Select((m, i) => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = q4.Id,
            EmployeeId = empA,
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = m.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = i == 1 ? 60m : 70m,
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = m.StartDate,
        }));
        await f.Db.SaveChangesAsync();
        if (!hardLocked)
        {
            await LockMonthsAsync(f, year, 10);
        }

        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Giảm Q4"), f.UserId, CancellationToken.None);
        var edits = hardLocked
            ? new TargetPlanVersionCellInput[]
            {
                new(f.NonRatioKpiId, deptA, "MONTH", 11, 60m),
                new(f.NonRatioKpiId, deptA, "MONTH", 12, 60m),
            }
            : [new(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m)];
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(edits), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("CORRECTION", "Giảm"), f.UserId, CancellationToken.None);
        if (hardLocked)
        {
            var quarter = await f.Db.EvaluationPeriods.SingleAsync(p => p.Id == q4.EvaluationPeriodId);
            quarter.HardLockedThrough = new DateOnly(year, 10, 1);
            await f.Db.SaveChangesAsync();
        }

        // the suggestion keeps A's locked October (70) and shares only the open part
        var employees = (await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!.Kpis.Single().Employees;
        Assert.Equal(180m, employees.Single(e => e.EmployeeId == empA).Suggested[0]);
        var below = await Assert.ThrowsAsync<ValidationException>(() => versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptA, draft.Id,
            [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [60m]), new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [120m])]), f.UserId, CancellationToken.None));
        Assert.Contains("không được thấp hơn", below.Message, StringComparison.Ordinal);

        var applied = await versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptA, draft.Id,
            [new EmployeeRevisionRowInput(f.NonRatioKpiId, empA, [170m]), new EmployeeRevisionRowInput(f.NonRatioKpiId, empB, [10m])]), f.UserId, CancellationToken.None);

        Assert.Equal("APPLIED", applied.Status);
        f.Db.ChangeTracker.Clear();
        var monthValues = await f.Db.TargetAssignments.Where(t => t.ParentAssignmentId == q4.Id).OrderBy(t => t.EvaluationPeriod.StartDate).Select(t => t.TargetValue).ToListAsync();
        Assert.Equal([70m, 46m, 54m], monthValues);
        Assert.Equal(170m, (await f.Db.TargetAssignments.SingleAsync(t => t.Id == q4.Id)).TargetValue);
    }

    /// <summary>An ACTIVE year row (a team when <paramref name="employeeId"/> is null) with 4 quarter rows under a parent.</summary>
    private static async Task<Guid> TargetRowsAsync(Fixture f, Guid parentId, Guid? employeeId, decimal[] quarters)
    {
        var parent = await f.Db.TargetAssignments.SingleAsync(t => t.Id == parentId);
        var periods = await f.Db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Quarter && p.ParentPeriodId == parent.EvaluationPeriodId).OrderBy(p => p.StartDate).ToListAsync();
        var year = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = parentId,
            EmployeeId = employeeId,
            DepartmentId = employeeId is null ? parent.DepartmentId : null,
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = parent.EvaluationPeriodId,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = quarters.Sum(),
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = parent.EffectiveFrom,
        };
        f.Db.TargetAssignments.Add(year);
        f.Db.TargetAssignments.AddRange(periods.Select((p, i) => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = year.Id,
            EmployeeId = employeeId,
            DepartmentId = year.DepartmentId,
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = p.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = quarters[i],
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = p.StartDate,
        }));
        await f.Db.SaveChangesAsync();
        return year.Id;
    }

    private static async Task<Guid> NewEmployeeAsync(Fixture f, Guid departmentId)
    {
        var id = Guid.NewGuid();
        f.Db.Employees.Add(new Employee
        {
            Id = id,
            EmployeeCode = "YPNEW",
            FullName = "Newcomer",
            Email = "yp-new@test.com",
            DepartmentId = departmentId,
            Status = EmployeeStatus.Active,
            LastSyncAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await f.Db.SaveChangesAsync();
        return id;
    }

    /// <summary>An ACTIVE employee year with 4 quarter rows under the department-year of the KPI.</summary>
    private static async Task<Guid> EmployeeTargetAsync(Fixture f, Guid departmentId, decimal[] quarters, Guid? employeeId = null)
    {
        var deptYear = await f.Db.TargetAssignments.SingleAsync(t => t.DepartmentId == departmentId && t.SplitDimension == TargetSplitDimension.Org && t.EmployeeId == null);
        var employee = employeeId ?? await f.Db.Employees.Where(e => e.DepartmentId == departmentId).Select(e => e.Id).FirstAsync();
        var periods = await f.Db.EvaluationPeriods.Where(p => p.PeriodType == PeriodType.Quarter && p.ParentPeriodId == deptYear.EvaluationPeriodId).OrderBy(p => p.StartDate).ToListAsync();
        var year = new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = deptYear.Id,
            EmployeeId = employee,
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = deptYear.EvaluationPeriodId,
            SplitDimension = TargetSplitDimension.Org,
            TargetValue = quarters.Sum(),
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = deptYear.EffectiveFrom,
        };
        f.Db.TargetAssignments.Add(year);
        f.Db.TargetAssignments.AddRange(periods.Select((p, i) => new TargetAssignment
        {
            Id = Guid.NewGuid(),
            ParentAssignmentId = year.Id,
            EmployeeId = employee,
            KpiDefinitionId = f.NonRatioKpiId,
            EvaluationPeriodId = p.Id,
            SplitDimension = TargetSplitDimension.Period,
            TargetValue = quarters[i],
            Version = 1,
            Status = TargetAssignmentStatus.Active,
            EffectiveFrom = p.StartDate,
        }));
        await f.Db.SaveChangesAsync();
        return employee;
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

    private static TargetPlanVersionService Versions(Fixture f, RecordingNotifier? notifier = null, IStorageService? storage = null) => new(
        new UnitOfWork(f.Db), f.Db, new AllocationPermissions(admin: true), new NoOpTargetChangeLogService(),
        notifier ?? new RecordingNotifier(), new NoOpDepartmentService(), storage ?? new MemoryStorageService());

    /// <summary>An active employee of <paramref name="departmentId"/> in the branch manager position.</summary>
    private static async Task<Guid> BranchManagerAsync(Fixture f, Guid departmentId)
    {
        var now = DateTimeOffset.UtcNow;
        var position = await f.Db.JobPositions.FirstOrDefaultAsync(p => p.Code == JobPositionCodes.BranchManager);
        if (position is null)
        {
            position = new JobPosition { Id = Guid.NewGuid(), Code = JobPositionCodes.BranchManager, Title = "BM", Status = RecordStatus.Active, LastSyncAt = now, UpdatedAt = now };
            f.Db.JobPositions.Add(position);
        }

        var id = Guid.NewGuid();
        f.Db.Employees.Add(new Employee
        {
            Id = id,
            EmployeeCode = $"BM{id:N}"[..12],
            FullName = "Branch Manager",
            Email = $"{id:N}@test.com",
            DepartmentId = departmentId,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = now,
            UpdatedAt = now,
        });
        await f.Db.SaveChangesAsync();
        return id;
    }
}
