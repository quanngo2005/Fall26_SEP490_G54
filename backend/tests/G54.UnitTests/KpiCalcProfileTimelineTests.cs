using System.Globalization;
using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Dtos.Evaluation;
using G54.BLL.Dtos.EvaluationProfile;
using G54.BLL.Dtos.SystemParameter;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

public sealed class KpiCalcProfileTimelineTests
{
    private static readonly DateOnly Jan2027 = new(2027, 1, 1);
    private static readonly DateTimeOffset ApprovalTime = new(2027, 1, 18, 2, 0, 0, TimeSpan.Zero);

    // KPI-CALC decision 21/12/2026: approving a new version closes the range of the ACTIVE version it supersedes on the
    // day before the new one starts, instead of rejecting the overlap.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Approve_ClosesTheSupersededActiveVersionRange(bool openEnded)
    {
        using var world = await Timeline.CreateAsync();
        world.A2026.EffectiveTo = openEnded ? null : Jan2027;
        await world.Db.SaveChangesAsync();

        await world.ApproveProfileAsync();

        var previous = await world.ReadProfileAsync(world.A2026);
        Assert.Equal(EvaluationProfileStatus.Inactive, previous.Status);
        Assert.Equal(Jan2027.AddDays(-1), previous.EffectiveTo);
        Assert.NotNull(previous.ApprovedAt);
        Assert.Equal(EvaluationProfileStatus.Active, (await world.ReadProfileAsync(world.B2027)).Status);
    }

    [Fact]
    public async Task Approve_RejectsOverlapWithAnApprovedInactiveVersion()
    {
        var status = EvaluationProfileStatus.Inactive;
        using var world = await Timeline.CreateAsync();
        world.A2026.Status = status;
        world.A2026.EffectiveTo = Jan2027;
        await world.Db.SaveChangesAsync();
        await world.SubmitProfileAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.ApproveProfileAsync(world.B2027.Id));

        Assert.Equal(ErrorCodes.Conflict, error.ErrorCode);
        Assert.Contains(world.A2026.Code, error.Message);
        Assert.Contains($"v{world.A2026.Version}", error.Message);
        Assert.Equal(status, (await world.ReadProfileAsync(world.A2026)).Status);
        var pending = await world.ReadProfileAsync(world.B2027);
        Assert.Equal(EvaluationProfileStatus.PendingApproval, pending.Status);
        Assert.Null(pending.ApprovedAt);
    }

    [Fact]
    public async Task Approve_AcceptsAdjacentRangesAndKeepsPreviousEndDate()
    {
        using var world = await Timeline.CreateAsync();

        await world.ApproveProfileAsync();

        var previous = await world.ReadProfileAsync(world.A2026);
        Assert.Equal(EvaluationProfileStatus.Inactive, previous.Status);
        Assert.Equal(Jan2027.AddDays(-1), previous.EffectiveTo);
        Assert.NotNull(previous.ApprovedAt);
        Assert.Equal(EvaluationProfileStatus.Active, (await world.ReadProfileAsync(world.B2027)).Status);
    }

    [Fact]
    public async Task Update_ApprovedActiveProfileCannotMoveItsEffectiveFrom()
    {
        using var world = await Timeline.CreateAsync();
        var group = world.A2026.EvaluationProfileItems.Single(i => i.ParentItemId is null);
        var update = new UpdateEvaluationProfileDto
        {
            Name = world.A2026.Name,
            JobPositionId = world.A2026.JobPositionId,
            EffectiveFrom = world.A2026.EffectiveFrom.AddDays(-1),
            EffectiveTo = world.A2026.EffectiveTo,
            Items = [new()
            {
                Name = group.Name,
                WeightPercent = group.WeightPercent,
                DisplayOrder = group.DisplayOrder,
                Children = world.A2026.EvaluationProfileItems.Where(i => i.ParentItemId == group.Id)
                    .Select(i => new EvaluationProfileItemInputDto
                    {
                        KpiDefinitionId = i.KpiDefinitionId,
                        WeightPercent = i.WeightPercent,
                        DisplayOrder = i.DisplayOrder,
                    }).ToList(),
            }],
        };

        var error = await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.UpdateProfileAsync(world.A2026.Id, update));

        // KPI-CALC P2R-05: an approved version's dates are immutable before an overlap check is needed.
        Assert.Equal(ErrorCodes.EvaluationProfileImmutable, error.ErrorCode);
        Assert.Equal(ErrorCodes.GetDefaultMessage(ErrorCodes.EvaluationProfileImmutable), error.Message);
        Assert.Equal(new DateOnly(2026, 1, 1), (await world.ReadProfileAsync(world.A2026)).EffectiveFrom);
    }

    [Fact]
    public async Task JanuaryWithDraftProfileHasNoOfficialScoreAndKeepsWorkAndActual()
    {
        using var world = await Timeline.CreateAsync();
        var draft = await world.ReadProfileAsync(world.B2027);
        Assert.Equal(EvaluationProfileStatus.Draft, draft.Status);
        Assert.Null(draft.ApprovedAt);

        var formError = await Assert.ThrowsAsync<NotFoundException>(() => world.FormAsync(world.January));
        Assert.Equal(404, formError.StatusCode);
        await Assert.ThrowsAsync<NotFoundException>(() => world.SubmitEvaluationAsync());
        Assert.Empty(await world.Calculator.CalculateAsync([], world.January));
        var subject = new PerformanceScoreSubject(world.Employee.Id, world.Department.Id, draft,
            new Dictionary<Guid, QualitativeScoreInputDto>());
        var scoreError = await Assert.ThrowsAsync<ValidationException>(
            () => world.Calculator.CalculateAsync([subject], world.January));
        Assert.InRange(scoreError.StatusCode, 400, 499);

        var sales = await world.Sales.GetSalesAsync(world.Employee.Id, world.January.Id);
        var month = Assert.Single(sales.Scopes, s => s.Scope == "MONTH");
        Assert.Equal(new decimal?[] { 40m, 80m }, month.Kpis.OrderBy(k => k.Code).Select(k => k.Actual));
        Assert.All(month.Kpis, kpi => Assert.Null(kpi.Weight));
        Assert.Equal(2, sales.Overview.BusinessRateParts.Count);
        Assert.All(sales.Overview.BusinessRateParts, part => Assert.Equal(50m, part.WeightShare));
        Assert.Equal(60m, sales.Overview.BusinessRate);

        var policy = await world.Ranking.LoadEffectiveDefinitionAsync(world.January);
        var simulation = await world.Ranking.SimulateAsync(new SimulateRankingPolicyRequestDto(
            world.January.Id, world.Department.Id, policy));
        Assert.True(simulation.IsSyntheticSample);
        Assert.DoesNotContain(simulation.Rows, row => row.EmployeeId == world.Employee.Id);

        var department = await world.Departments.GetOverviewAsync(world.Manager.Id, world.Department.Id, world.January.Id);
        Assert.Null(department.Performance.Average);
        Assert.Equal(0, department.Performance.EvaluatedEmployeeCount);
        Assert.Empty(Assert.Single(department.Performance.Positions).Groups);
        Assert.Empty(await world.Db.PerformanceEvaluations.ToListAsync());
        Assert.Equal(2, await world.Db.ActualProgresses.CountAsync(a => a.Status == ActualProgressStatus.Valid));
        Assert.True(await world.Db.Works.AnyAsync(w => w.Id == world.Work.Id && w.Status == WorkStatus.InProgress));
    }

    [Fact]
    public async Task Calculator_RejectsExpired2026ProfileForJanuary2027()
    {
        using var world = await Timeline.CreateAsync();
        var subject = new PerformanceScoreSubject(world.Employee.Id, world.Department.Id, world.A2026,
            new Dictionary<Guid, QualitativeScoreInputDto>());

        await Assert.ThrowsAsync<ValidationException>(() => world.Calculator.CalculateAsync([subject], world.January));
    }

    [Fact]
    public async Task ApprovedProfileIsSelectedFor2027While2026KeepsItsOwnVersion()
    {
        using var world = await Timeline.CreateAsync();
        await world.ApproveProfileAsync();

        Assert.Equal(world.B2027.Id, (await world.FormAsync(world.January)).Profile.Id);
        Assert.Equal(world.A2026.Id, (await world.FormAsync(world.December)).Profile.Id);
    }

    [Fact]
    public async Task MidMonthApprovalUsesJanuaryActualOnDemandWithoutCreatingResults_CurrentBehaviour()
    {
        using var world = await Timeline.CreateAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => world.FormAsync(world.January));

        await world.ApproveProfileAsync();

        var approved = await world.ReadProfileAsync(world.B2027);
        Assert.Equal(ApprovalTime, approved.ApprovedAt);
        Assert.Equal(Jan2027, approved.EffectiveFrom);
        Assert.Empty(await world.Db.PerformanceEvaluations.ToListAsync());
        var form = await world.FormAsync(world.January);
        Assert.Equal(approved.Id, form.Profile.Id);
        Assert.Equal(70m, form.Summary.TotalScore);
        Assert.Empty(await world.Db.PerformanceEvaluations.ToListAsync());
    }

    internal sealed class Timeline : IDisposable
    {
        public AppDbContext Db { get; } = new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public EvaluationProfileService Profiles { get; }
        public EvaluationService Evaluation { get; }
        public PerformanceScoreCalculator Calculator { get; }
        public MyDashboardService Sales { get; }
        public RankingPolicyService Ranking { get; }
        public DepartmentService Departments { get; }
        public Department Department { get; } = new()
        {
            Id = Guid.NewGuid(),
            Code = "BR",
            Name = "Branch",
            LevelType = DepartmentLevelType.Branch,
            Status = RecordStatus.Active,
        };
        public Employee Employee { get; }
        public Employee Manager { get; }
        public EvaluationPeriod December { get; } = Month(Jan2027.AddMonths(-1));
        public EvaluationPeriod January { get; } = Month(Jan2027);
        public EvaluationProfile A2026 { get; }
        public EvaluationProfile B2027 { get; }
        public Work Work { get; }

        private Timeline(TimeProvider clock)
        {
            var options = Options.Create(new SystemParametersOptions());
            var permissions = new FakePermissionService(null,
                new("evaluation", "submit", PermissionScopes.All, "EVALUATION_SUBMIT"),
                new(OrganizationAccessCodes.Resource, OrganizationAccessCodes.Read, PermissionScopes.All, OrganizationAccessCodes.Code));
            var formula = new PerformanceScoreFormula();
            Calculator = new PerformanceScoreCalculator(Db, formula, options, clock);
            Profiles = new EvaluationProfileService(Db, NullLogger<EvaluationProfileService>.Instance, timeProvider: clock);
            Evaluation = new EvaluationService(Db, NullLogger<EvaluationService>.Instance, permissions,
                Calculator, new RecordingNotifier(), clock, options);
            Sales = new MyDashboardService(Db, new WeekdayWorkingDayCalendar(), formula, clock, options);
            Ranking = new RankingPolicyService(Db, Calculator);
            Departments = new DepartmentService(Db, permissions, clock, options);
            DowngradeTestData.Seed(Db);

            var position = new JobPosition
            {
                Id = Guid.NewGuid(),
                Code = JobPositionCodes.Sales,
                Title = "Sales",
                Status = RecordStatus.Active,
            };
            Db.AddRange(Department, position, December, January);
            Employee = AddEmployee("SALES", position.Id);
            Manager = AddEmployee("MANAGER", position.Id);
            Work = new Work
            {
                Id = Guid.NewGuid(),
                Code = "W1",
                Title = "Sales work",
                AssigneeEmployeeId = Employee.Id,
                CreatedBy = Manager.Id,
                Status = WorkStatus.InProgress,
                PlannedEndDate = DateOnly.FromDateTime(ApprovalTime.UtcDateTime),
            };
            Db.Add(Work);
            var catalog = new KpiGroup { Id = Guid.NewGuid(), Code = "KD", Name = "Business", Status = KpiStatus.Active };
            Db.Add(catalog);
            var first = AddKpi("KPI-1", catalog.Id, 40m, position);
            var second = AddKpi("KPI-2", catalog.Id, 80m, position);
            AddProfile(1, EvaluationProfileStatus.Inactive, 90m);
            A2026 = AddProfile(2, EvaluationProfileStatus.Active, 90m);
            B2027 = AddProfile(3, EvaluationProfileStatus.Draft, 25m);

            EvaluationProfile AddProfile(int version, EvaluationProfileStatus status, decimal firstWeight)
            {
                var year = 2024 + version;
                var profile = new EvaluationProfile
                {
                    Id = Guid.NewGuid(),
                    Code = "EP-SALES",
                    Name = $"Sales {year}",
                    Version = version,
                    JobPositionId = position.Id,
                    EffectiveFrom = new DateOnly(year, 1, 1),
                    EffectiveTo = new DateOnly(year, 12, 31),
                    Status = status,
                    ApprovedAt = status == EvaluationProfileStatus.Draft ? null : new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero),
                };
                var root = new EvaluationProfileItem
                {
                    Id = Guid.NewGuid(),
                    EvaluationProfileId = profile.Id,
                    Name = "Business",
                    WeightPercent = 100m,
                    DisplayOrder = 1,
                };
                Db.AddRange(profile, root, Leaf(first, firstWeight, 1), Leaf(second, 100m - firstWeight, 2));
                return profile;

                EvaluationProfileItem Leaf(KpiDefinition kpi, decimal weight, int order) => new()
                {
                    Id = Guid.NewGuid(),
                    EvaluationProfileId = profile.Id,
                    ParentItemId = root.Id,
                    KpiDefinitionId = kpi.Id,
                    WeightPercent = weight,
                    DisplayOrder = order,
                };
            }
        }

        public static async Task<Timeline> CreateAsync(TimeProvider? clock = null)
        {
            var world = new Timeline(clock ?? new FixedTime());
            await world.Db.SaveChangesAsync();
            return world;
        }

        public Task SubmitProfileAsync() =>
            Profiles.ChangeStatusAsync(B2027.Id, new EvaluationProfileStatusDto { Status = "PENDING_APPROVAL" });

        public async Task ApproveProfileAsync()
        {
            await SubmitProfileAsync();
            await Profiles.ApproveProfileAsync(B2027.Id);
        }

        public Task<EvaluationProfile> ReadProfileAsync(EvaluationProfile profile) =>
            Db.EvaluationProfiles.AsNoTracking().SingleAsync(p => p.Id == profile.Id);

        public Task<EvaluationFormDto> FormAsync(EvaluationPeriod period) =>
            Evaluation.GetEvaluationFormAsync(Employee.Id, period.Id, Employee.Id);

        public Task<EvaluationResultDto> SubmitEvaluationAsync() =>
            Evaluation.SubmitEvaluationAsync(new SubmitEvaluationRequestDto(Employee.Id, January.Id, Comment: "Review"), Manager.Id);

        private Employee AddEmployee(string code, Guid positionId)
        {
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                EmployeeCode = code,
                FullName = code,
                Email = $"{code}@example.test",
                DepartmentId = Department.Id,
                JobPositionId = positionId,
                Status = EmployeeStatus.Active,
            };
            Db.AddRange(employee, new Account
            {
                Id = employee.Id,
                EmployeeId = employee.Id,
                Username = employee.Email,
                PasswordHash = "test",
            });
            return employee;
        }

        private KpiDefinition AddKpi(string code, Guid catalogId, decimal actual, JobPosition position)
        {
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = code,
                Unit = "unit",
                KpiGroupId = catalogId,
                AggregationType = KpiAggregationType.Sum,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Active,
                JobPositions = [position],
            };
            var target = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                EvaluationPeriodId = January.Id,
                EmployeeId = Employee.Id,
                KpiDefinitionId = kpi.Id,
                EffectiveFrom = Jan2027,
                Version = 1,
                TargetValue = 100m,
                Status = TargetAssignmentStatus.Active,
            };
            Db.AddRange(kpi, target, new ActualProgress
            {
                Id = Guid.NewGuid(),
                TargetAssignmentId = target.Id,
                ProgressDate = Jan2027.AddDays(4),
                Value = actual,
                Status = ActualProgressStatus.Valid,
            });
            return kpi;
        }

        private static EvaluationPeriod Month(DateOnly start)
        {
            var code = start.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            return new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = code,
                Name = code,
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                PeriodType = PeriodType.Month,
                Status = PeriodStatus.Open,
            };
        }

        public void Dispose() => Db.Dispose();
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ApprovalTime;
    }
}
