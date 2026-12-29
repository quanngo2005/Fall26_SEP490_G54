using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.TargetAllocation;
using G54.BLL.Services;
using G54.DAL.Entities;
using G54.DAL.Uow;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace G54.UnitTests;

/// <summary>Why a version is made, the document behind it, and what the managers confirm for an average or ratio.</summary>
public sealed partial class TargetSetupServiceTests
{
    [Theory]
    [InlineData("BRANCH", "DOCUMENT", "STAFFING")]
    [InlineData("DEPARTMENTS", "STAFFING", "DOCUMENT")]
    [InlineData("PERIODS", "MARKET", "DOCUMENT")]
    public async Task Apply_TheReasonFitsWhatTheNumbersChange(string kind, string allowed, string refused)
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "V2"), f.UserId, CancellationToken.None);
        Assert.Null(draft.Kind);
        Assert.Empty(draft.Reasons);
        TargetPlanVersionCellInput Quarter(Guid department, int quarter, decimal value) => new(f.NonRatioKpiId, department, "QUARTER", quarter, value);
        var edited = await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(kind switch
        {
            "BRANCH" => [Quarter(deptA, 4, 180m)],
            "DEPARTMENTS" => [Quarter(deptA, 4, 180m), Quarter(deptB, 4, 120m)],
            _ => [Quarter(deptA, 3, 130m), Quarter(deptA, 4, 220m)],
        }), f.UserId, CancellationToken.None);

        Assert.Equal(kind, edited.Kind);
        Assert.Contains(allowed, edited.Reasons);
        Assert.Contains("CORRECTION", edited.Reasons);
        Assert.DoesNotContain(refused, edited.Reasons);
        Task<TargetPlanVersionDetailDto> Send(string? type) =>
            versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest(type, "Nội dung"), f.UserId, CancellationToken.None);
        await Assert.ThrowsAsync<ValidationException>(() => Send(refused));
        await Assert.ThrowsAsync<ValidationException>(() => Send(null));
        var sent = await Send(allowed);
        Assert.Equal((allowed, "PENDING_DM", kind), (sent.ReasonType, sent.Status, sent.Kind));
        Assert.Null(sent.Document);
    }

    [Fact]
    public async Task Document_IsReplacedOnTheDraft_ReadByTheManagersItWasSentTo_AndGoesWithTheVersion()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var storage = new MemoryStorageService();
        var versions = Versions(f, storage: storage);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "V2"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m)]), f.UserId, CancellationToken.None);
        static FormFile Pdf(string name, byte size) => new(new MemoryStream(new byte[size]), 0, size, "file", name);

        await Assert.ThrowsAsync<ValidationException>(() => versions.SaveDocumentAsync(draft.Id, null, f.UserId, CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(() => versions.OpenDocumentAsync(draft.Id, f.UserId, CancellationToken.None));
        await versions.SaveDocumentAsync(draft.Id, Pdf("cu.pdf", 5), f.UserId, CancellationToken.None);
        var saved = await versions.SaveDocumentAsync(draft.Id, Pdf("QD-1287.pdf", 9), f.UserId, CancellationToken.None);
        Assert.Equal(("QD-1287.pdf", 9L), (saved.Document!.FileName, saved.Document.FileSize!.Value));
        Assert.Single(storage.Files);
        Assert.Null((await versions.DeleteDocumentAsync(draft.Id, f.UserId, CancellationToken.None)).Document);
        Assert.Empty(storage.Files);
        await versions.SaveDocumentAsync(draft.Id, Pdf("QD-1287.pdf", 9), f.UserId, CancellationToken.None);

        TargetPlanVersionService ManagerOf(Guid account, Guid department) =>
            new(new UnitOfWork(f.Db), f.Db, new AllocationPermissions(admin: false), new NoOpTargetChangeLogService(), new RecordingNotifier(), new NoOpDepartmentService(), storage);
        var managerA = await AccountInAsync(f, deptA);
        var managerB = await AccountInAsync(f, deptB);
        await Assert.ThrowsAsync<ForbiddenException>(() => ManagerOf(managerA, deptA).OpenDocumentAsync(draft.Id, managerA, CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() => versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest(
            "DOCUMENT", "Giảm Q4", "1287/QĐ", DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2)), f.UserId, CancellationToken.None));
        var sent = await versions.ApplyAsync(
            draft.Id, new ApplyTargetPlanVersionRequest("DOCUMENT", "Giảm Q4", " 1287/QĐ ", new DateOnly(2026, 11, 18)), f.UserId, CancellationToken.None);
        Assert.Equal(new TargetPlanVersionDocumentDto("1287/QĐ", new DateOnly(2026, 11, 18), "QD-1287.pdf", 9), sent.Document);

        var file = await ManagerOf(managerA, deptA).OpenDocumentAsync(draft.Id, managerA, CancellationToken.None);
        Assert.Equal(("QD-1287.pdf", "application/pdf", true), (file.FileName, file.ContentType, file.CanPreview));
        await Assert.ThrowsAsync<ForbiddenException>(() => ManagerOf(managerB, deptB).OpenDocumentAsync(draft.Id, managerB, CancellationToken.None));
        Assert.Equal(sent.Document, (await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!.Document);
        await Assert.ThrowsAsync<ConflictException>(() => versions.DeleteDocumentAsync(draft.Id, f.UserId, CancellationToken.None));

        await versions.DeleteAsync(draft.Id, f.UserId, CancellationToken.None);
        Assert.Empty(storage.Files);
    }

    [Theory]
    // from 90: the 90 follows; the 95 asks more until the department passes it; the 85 was let off by the branch manager
    [InlineData(KpiDirection.HigherBetter, 92, 92, 95, 85, false)]
    [InlineData(KpiDirection.HigherBetter, 97, 97, 97, 85, false)]
    [InlineData(KpiDirection.HigherBetter, 88, 88, 95, 85, false)]
    // where less is better the 95 is the one let off
    [InlineData(KpiDirection.LowerBetter, 88, 88, 95, 85, false)]
    [InlineData(KpiDirection.LowerBetter, 80, 80, 95, 80, false)]
    [InlineData(KpiDirection.LowerBetter, 92, 92, 95, 85, false)]
    // the same with every quarter and month stored as a tree of its own, from the branch down to the employee
    [InlineData(KpiDirection.HigherBetter, 97, 97, 97, 85, true)]
    [InlineData(KpiDirection.LowerBetter, 80, 80, 95, 80, true)]
    public async Task Revision_AnAverageOrRatio_FollowsTheDepartment_AndNobodyGetsItEasier(
        KpiDirection direction, int level, int follower, int asked95, int asked85, bool byPeriod)
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.RatioKpiId)).Direction = direction;
        var people = await RatioPlanAsync(f, year, deptA, 90m, [90m, 95m, 85m], byPeriod);
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Đổi tỷ lệ"), f.UserId, CancellationToken.None);
        var edited = await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.RatioKpiId, deptA, "YEAR", 1, level)]), f.UserId, CancellationToken.None);
        Assert.Equal("DEPARTMENTS", edited.Kind);
        var expected = new Dictionary<Guid, decimal> { [people[0]] = follower, [people[1]] = asked95, [people[2]] = asked85 };
        var impact = await versions.GetImpactAsync(draft.Id, f.UserId, CancellationToken.None);
        Assert.Equal(
            expected.Where(e => e.Value != (e.Key == people[0] ? 90m : e.Key == people[1] ? 95m : 85m)).Select(e => e.Key).Order(),
            impact.Employees.Select(e => e.EmployeeId).Distinct().Order());

        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("STAFFING", "Đổi mức"), f.UserId, CancellationToken.None);
        var kpi = Assert.Single((await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!.Kpis);
        Assert.Equal(4, kpi.Quarters.Count);
        Assert.All(kpi.Employees, e => Assert.All(e.Suggested, v => Assert.Equal(expected[e.EmployeeId], v)));
        Assert.All(kpi.Employees, e => Assert.All(e.Achieved, Assert.Null));
        Task<EmployeeRevisionDto> Confirm(decimal first) => versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptA, draft.Id,
            [.. kpi.Employees.Select(e => new EmployeeRevisionRowInput(kpi.KpiId, e.EmployeeId,
                [.. e.Suggested.Select(v => e.EmployeeId == people[0] ? first : v)]))]), f.UserId, CancellationToken.None);
        var easier = direction == KpiDirection.HigherBetter ? level - 1m : level + 1m;
        Assert.Contains("hơn chỉ tiêu phòng", (await Assert.ThrowsAsync<ValidationException>(() => Confirm(easier))).Message, StringComparison.Ordinal);
        Assert.Equal("APPLIED", (await Confirm(follower)).Status);

        f.Db.ChangeTracker.Clear();
        var rows = await f.Db.TargetAssignments.Where(t => t.KpiDefinitionId == f.RatioKpiId && t.EmployeeId != null).ToListAsync();
        Assert.Equal(3 * (1 + 4 + 3), rows.Count);
        Assert.All(rows, r => Assert.Equal(expected[r.EmployeeId!.Value], r.TargetValue));
        Assert.All(
            await f.Db.TargetAssignments.Where(t => t.KpiDefinitionId == f.RatioKpiId && t.DepartmentId == deptA).ToListAsync(),
            r => Assert.Equal(level, r.TargetValue));
    }

    [Fact]
    public async Task Plan_ATotalOfZeroStoredByPeriod_IsSplit_AndStaysZeroInAVersion()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.RatioKpiId)).AggregationType = KpiAggregationType.Sum;
        await RatioPlanAsync(f, year, deptA, 0m, [], byPeriod: true);

        var summary = (await f.Service.ListYearPlansAsync(f.BranchId, f.UserId, CancellationToken.None)).Single(y => y.Year == year);
        Assert.Equal((2, 2), (summary.KpiCount, summary.QuarterDone));
        var kpi = (await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis.Single(k => k.KpiId == f.RatioKpiId);
        Assert.All(kpi.Quarters.Concat(kpi.Departments.Single(d => d.DepartmentId == deptA).Quarters), q => Assert.Equal(0m, q.Value));

        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Có khiếu nại"), f.UserId, CancellationToken.None);
        var line = draft.Kpis.Single(k => k.KpiId == f.RatioKpiId);
        Assert.All(line.Departments.Single().Quarters.Concat(line.Branch.Quarters), q => Assert.Equal((0m, 0m, false), (q.Value, q.Applied, q.Editable)));
        var refused = await Assert.ThrowsAsync<ValidationException>(() => versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
            [new TargetPlanVersionCellInput(f.RatioKpiId, deptA, "QUARTER", 4, 3m)]), f.UserId, CancellationToken.None));
        Assert.Contains("0 cả năm", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_APublishedLevel_KeepsWhatEachPeriodHas()
    {
        var f = await CreateAsync();
        var (year, deptA, _) = await PublishedPlanAsync(f, storeVersionOne: true);
        (await f.Db.KpiDefinitions.SingleAsync(k => k.Id == f.RatioKpiId)).AggregationType = KpiAggregationType.Ratio;
        await RatioPlanAsync(f, year, deptA, 90m, [], byPeriod: true);
        // 80 in the first quarter, 88 in October
        await f.Db.TargetAssignments
            .Where(t => t.KpiDefinitionId == f.RatioKpiId && t.EvaluationPeriod.StartDate.Year == year && t.EvaluationPeriod.PeriodType == PeriodType.Quarter && t.EvaluationPeriod.StartDate.Month == 1)
            .ForEachAsync(t => t.TargetValue = 80m);
        await f.Db.TargetAssignments
            .Where(t => t.KpiDefinitionId == f.RatioKpiId && t.EvaluationPeriod.StartDate.Year == year && t.EvaluationPeriod.PeriodType == PeriodType.Month && t.EvaluationPeriod.StartDate.Month == 10)
            .ForEachAsync(t => t.TargetValue = 88m);
        await f.Db.SaveChangesAsync();
        var plan = (await f.Service.GetYearPlanAsync(f.BranchId, year, f.UserId, CancellationToken.None)).Kpis.Single(k => k.KpiId == f.RatioKpiId);
        foreach (var (quarters, months) in new[] { (plan.Quarters, plan.Months), (plan.Departments.Single(d => d.DepartmentId == deptA).Quarters, plan.Departments.Single(d => d.DepartmentId == deptA).Months) })
        {
            Assert.Equal([80m, 90m, 90m, 90m], quarters.Select(q => q.Value));
            Assert.Equal([80m, 80m, 80m, 90m, 90m, 90m, 90m, 90m, 90m, 88m, 90m, 90m], months.Select(m => m.Value));
        }
    }

    [Fact]
    public async Task Revision_TargetsMovedAfterConfirming_SendsTheDepartmentBackToWaiting()
    {
        var f = await CreateAsync();
        var (year, deptA, deptB) = await PublishedPlanAsync(f, storeVersionOne: true);
        var first = await EmployeeTargetAsync(f, deptA, [50m, 75m, 75m, 100m]);
        var second = await EmployeeTargetAsync(f, deptA, [50m, 75m, 75m, 100m], await NewEmployeeAsync(f, deptA));
        var versions = Versions(f);
        var draft = await versions.CreateAsync(new CreateTargetPlanVersionRequest(f.BranchId, year, "Dời Q4"), f.UserId, CancellationToken.None);
        await versions.SaveCellsAsync(draft.Id, new SaveTargetPlanVersionCellsRequest(
        [
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptA, "QUARTER", 4, 180m),
            new TargetPlanVersionCellInput(f.NonRatioKpiId, deptB, "QUARTER", 4, 120m),
        ]), f.UserId, CancellationToken.None);
        await versions.ApplyAsync(draft.Id, new ApplyTargetPlanVersionRequest("STAFFING", "Dời 20 sang B"), f.UserId, CancellationToken.None);
        Task<EmployeeRevisionDto> ConfirmA(decimal x, decimal y) => versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptA, draft.Id,
            [new EmployeeRevisionRowInput(f.NonRatioKpiId, first, [x]), new EmployeeRevisionRowInput(f.NonRatioKpiId, second, [y])]), f.UserId, CancellationToken.None);
        await ConfirmA(90m, 90m);

        // the manager moves 10 between them before department B has answered
        foreach (var (employee, delta) in new[] { (first, -10m), (second, 10m) })
        {
            (await f.Db.TargetAssignments.SingleAsync(t => t.EmployeeId == employee && t.EvaluationPeriod.StartDate.Month == 10)).TargetValue += delta;
        }

        await f.Db.SaveChangesAsync();
        var result = await versions.ConfirmRevisionAsync(new ConfirmEmployeeRevisionRequest(deptB, draft.Id, []), f.UserId, CancellationToken.None);

        Assert.Equal(("CONFIRMED", 1), (result.Status, result.ConfirmedCount));
        var again = (await versions.GetRevisionAsync(deptA, year, f.UserId, CancellationToken.None))!;
        Assert.Equal("WAITING", again.Status);
        Assert.Equal([81m, 99m], again.Kpis.Single().Employees.Select(e => e.Suggested[0]).Order());
        Assert.Equal("APPLIED", (await ConfirmA(81m, 99m)).Status);
    }

    private static async Task<Guid> AccountInAsync(Fixture f, Guid departmentId)
    {
        var employee = await f.Db.Employees.FirstAsync(e => e.DepartmentId == departmentId);
        var account = new Account { Id = Guid.NewGuid(), EmployeeId = employee.Id, Username = $"dm{departmentId:N}", PasswordHash = "x" };
        f.Db.Accounts.Add(account);
        await f.Db.SaveChangesAsync();
        return account.Id;
    }

    /// <summary>
    /// A ratio KPI in effect at one level: branch, department (year and quarters) and one employee per item of
    /// <paramref name="levels"/>, whose fourth quarter also has its months.
    /// </summary>
    private static async Task<List<Guid>> RatioPlanAsync(Fixture f, int year, Guid departmentId, decimal level, decimal[] levels, bool byPeriod = false)
    {
        var periods = await f.Db.EvaluationPeriods.Where(p => p.StartDate.Year == year).ToListAsync();
        var yearPeriod = periods.Single(p => p.PeriodType == PeriodType.Year);
        var quarters = periods.Where(p => p.PeriodType == PeriodType.Quarter).OrderBy(p => p.StartDate).ToList();
        TargetAssignment Add(Guid? parent, TargetSplitDimension? split, EvaluationPeriod period, decimal value, Guid? department, Guid? employee)
        {
            var row = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                ParentAssignmentId = parent,
                DepartmentId = department,
                EmployeeId = employee,
                KpiDefinitionId = f.RatioKpiId,
                EvaluationPeriodId = period.Id,
                SplitDimension = split,
                TargetValue = value,
                Version = 1,
                Status = TargetAssignmentStatus.Active,
                EffectiveFrom = period.StartDate,
            };
            f.Db.TargetAssignments.Add(row);
            return row;
        }

        // the rows of an owner by period: under its own year, or (by period) under the row of the same period above it
        Dictionary<Guid, Guid> Level(Dictionary<Guid, Guid>? above, decimal value, Guid? department, Guid? employee)
        {
            TargetSplitDimension? org = above is null ? null : TargetSplitDimension.Org;
            var rows = new Dictionary<Guid, Guid> { [yearPeriod.Id] = Add(above?[yearPeriod.Id], org, yearPeriod, value, department, employee).Id };
            void Below(EvaluationPeriod period, Guid own) => rows[period.Id] = byPeriod
                ? Add(above?[period.Id], org, period, value, department, employee).Id
                : Add(own, TargetSplitDimension.Period, period, value, department, employee).Id;
            foreach (var quarter in quarters)
            {
                Below(quarter, rows[yearPeriod.Id]);
                if ((byPeriod || employee is not null) && quarter == quarters[3])
                {
                    periods.Where(p => p.PeriodType == PeriodType.Month && p.ParentPeriodId == quarter.Id).ToList()
                        .ForEach(m => Below(m, rows[quarter.Id]));
                }
            }

            return rows;
        }

        var branch = Level(null, level, f.BranchId, null);
        var department = Level(branch, level, departmentId, null);
        var people = new List<Guid>();
        foreach (var value in levels)
        {
            var id = Guid.NewGuid();
            people.Add(id);
            f.Db.Employees.Add(new Employee
            {
                Id = id,
                EmployeeCode = $"RT{people.Count}",
                FullName = $"Ratio {people.Count}",
                Email = $"rt{people.Count}@test.com",
                DepartmentId = departmentId,
                Status = EmployeeStatus.Active,
                LastSyncAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            Level(department, value, null, id);
        }

        await f.Db.SaveChangesAsync();
        return people;
    }
}
