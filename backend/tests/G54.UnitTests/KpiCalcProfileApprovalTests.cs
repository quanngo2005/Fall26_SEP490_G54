using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Extensions;
using G54.BLL.Dtos.EvaluationProfile;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Timeline = G54.UnitTests.KpiCalcProfileTimelineTests.Timeline;

namespace G54.UnitTests;

public sealed class KpiCalcProfileApprovalTests
{
    private static readonly DateOnly ApprovalDate = new(2027, 1, 18);

    [Fact]
    public async Task P2R01_T01_T02_OpenPeriodUsesActualsEnteredBeforeApproval()
    {
        using var world = await Timeline.CreateAsync(new BusinessClockTimeProvider(ApprovalDate));
        var effectiveFrom = world.B2027.EffectiveFrom;
        var actuals = await world.Db.ActualProgresses.OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, actuals.Count);
        Assert.All(actuals, actual => Assert.InRange(actual.ProgressDate, effectiveFrom, ApprovalDate.AddDays(-1)));

        await world.ApproveProfileAsync();

        var profile = await world.ReadProfileAsync(world.B2027);
        Assert.Equal(EvaluationProfileStatus.Active, profile.Status);
        Assert.Equal(effectiveFrom, profile.EffectiveFrom);
        Assert.Equal(ApprovalDate, DateOnly.FromDateTime(profile.ApprovedAt!.Value.ToOffset(TimeProviderExtensions.BusinessUtcOffset).DateTime));
        var form = await world.FormAsync(world.January);
        Assert.Equal(profile.Id, form.Profile.Id);
        Assert.Equal(70m, form.Summary.TotalScore);
        Assert.Equal(actuals.Select(a => a.Id), await world.Db.ActualProgresses.OrderBy(a => a.Id).Select(a => a.Id).ToListAsync());
        Assert.Empty(await world.Db.PerformanceEvaluations.ToListAsync());
    }

    [Theory]
    [InlineData(PeriodType.Month, PeriodStatus.Locked)]
    [InlineData(PeriodType.Month, PeriodStatus.Closed)]
    [InlineData(PeriodType.Quarter, PeriodStatus.Locked)]
    [InlineData(PeriodType.Year, PeriodStatus.Locked)]
    public async Task P2R01_T03_T04_RejectsLockedOrClosedPeriod(PeriodType type, PeriodStatus status)
    {
        using var world = await Timeline.CreateAsync();
        var period = type == PeriodType.Month ? world.January : new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = type.ToString(),
            Name = type.ToString(),
            PeriodType = type,
            StartDate = world.January.StartDate,
            EndDate = world.January.StartDate.AddMonths(type == PeriodType.Quarter ? 3 : 12).AddDays(-1),
        };
        if (type != PeriodType.Month)
        {
            world.Db.EvaluationPeriods.Add(period);
        }

        period.Status = status;
        await world.Db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(world.ApproveProfileAsync);

        Assert.Equal(ErrorCodes.PeriodLocked, error.ErrorCode);
        Assert.Equal(EvaluationProfileStatus.PendingApproval, (await world.ReadProfileAsync(world.B2027)).Status);
    }

    [Fact]
    public async Task P2R01_T03_RejectsOpenPeriodWithHardLockWatermark()
    {
        using var world = await Timeline.CreateAsync();
        world.January.HardLockedThrough = world.January.StartDate;
        await world.Db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(world.ApproveProfileAsync);

        Assert.Equal(ErrorCodes.MonthHardLocked, error.ErrorCode);
    }

    [Theory]
    [InlineData(PerformanceEvaluationStatus.Final, false)]
    [InlineData(PerformanceEvaluationStatus.Submitted, true)]
    [InlineData(PerformanceEvaluationStatus.Disputed, false)]
    public async Task P2R01_T05_RejectsOfficialResultOnAnOpenPeriod(PerformanceEvaluationStatus status, bool numbersPublished)
    {
        using var world = await Timeline.CreateAsync();
        var official = await AddResultAsync(world, world.January, status);
        official.NumbersPublishedAt = numbersPublished ? DateTimeOffset.UtcNow : null;
        official.PreDisputeStatus = status == PerformanceEvaluationStatus.Disputed ? PerformanceEvaluationStatus.Final : null;
        await world.Db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<ConflictException>(world.ApproveProfileAsync);

        Assert.Equal(ErrorCodes.EvaluationProfileOfficialResult, error.ErrorCode);
        Assert.Equal(81m, await world.Db.PerformanceEvaluations.Select(e => e.TotalScore).SingleAsync());
    }

    [Fact]
    public async Task P2R01_T06_PendingVersionDoesNotProduceAScoreOrReuseAnExpiredProfile()
    {
        using var world = await Timeline.CreateAsync();
        await world.SubmitProfileAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => world.FormAsync(world.January));
        await Assert.ThrowsAsync<NotFoundException>(() => world.SubmitEvaluationAsync());
        Assert.Empty(await world.Db.PerformanceEvaluations.ToListAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P2R01_T07_OpeningShortReplacementCannotCutProtectedLaterRange(bool official)
    {
        using var world = await Timeline.CreateAsync();
        var march = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Code = "2027-03",
            Name = "March",
            PeriodType = PeriodType.Month,
            StartDate = new DateOnly(2027, 3, 1),
            EndDate = new DateOnly(2027, 3, 31),
            Status = official ? PeriodStatus.Open : PeriodStatus.Locked,
        };
        world.Db.EvaluationPeriods.Add(march);
        world.A2026.EffectiveTo = null;
        world.B2027.EffectiveTo = world.January.EndDate;
        await world.Db.SaveChangesAsync();
        if (official)
        {
            await AddResultAsync(world, march, PerformanceEvaluationStatus.Final);
        }

        var previousApproval = world.A2026.ApprovedAt;
        var error = await Assert.ThrowsAsync<ConflictException>(world.ApproveProfileAsync);

        Assert.Equal(official ? ErrorCodes.EvaluationProfileOfficialResult : ErrorCodes.PeriodLocked, error.ErrorCode);
        var previous = await world.ReadProfileAsync(world.A2026);
        Assert.Equal(EvaluationProfileStatus.Active, previous.Status);
        Assert.Equal(previousApproval, previous.ApprovedAt);
        Assert.Null(previous.EffectiveTo);
        Assert.Null((await world.ReadProfileAsync(world.B2027)).ApprovedAt);
    }

    [Theory]
    [InlineData(EvaluationProfileStatus.Active)]
    [InlineData(EvaluationProfileStatus.Inactive)]
    public async Task P2R05_T01_T02_ApprovedProfileRejectsContentStatusAndDeletionChanges(EvaluationProfileStatus status)
    {
        using var world = await Timeline.CreateAsync();
        var previous = world.A2026;
        previous.Status = status;
        await world.Db.SaveChangesAsync();
        var root = previous.EvaluationProfileItems.Single(i => i.ParentItemId == null);
        var leaf = previous.EvaluationProfileItems.First(i => i.ParentItemId == root.Id);
        var current = (await world.Profiles.GetProfileByIdAsync(previous.Id))!;
        var input = current.Items.Select(ToInput).ToList();
        var changed = input[0].Children[0] with { WeightPercent = 15m };
        input[0].Children[0] = changed;

        await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.UpdateProfileAsync(previous.Id, new()
        {
            Name = previous.Name,
            JobPositionId = previous.JobPositionId,
            EffectiveFrom = previous.EffectiveFrom,
            EffectiveTo = previous.EffectiveTo,
            Items = input,
        }));
        await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.AddItemAsync(previous.Id,
            new() { Name = "New group", WeightPercent = 5m, DisplayOrder = 2 }));
        await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.UpdateItemAsync(previous.Id, leaf.Id,
            new() { WeightPercent = 15m, DisplayOrder = leaf.DisplayOrder }));
        await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.RemoveItemAsync(previous.Id, root.Id));
        await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.DeleteProfileAsync(previous.Id));
        await Assert.ThrowsAsync<ConflictException>(() => world.Profiles.ChangeStatusAsync(previous.Id,
            new() { Status = status == EvaluationProfileStatus.Active ? "INACTIVE" : "ACTIVE" }));

        var renamed = await world.Profiles.UpdateProfileAsync(previous.Id, new()
        {
            Name = "New name",
            Description = "New description",
            JobPositionId = previous.JobPositionId,
            EffectiveFrom = previous.EffectiveFrom,
            EffectiveTo = previous.EffectiveTo,
            Items = current.Items.Select(ToInput).ToList(),
        });
        Assert.Equal("New name", renamed.Name);
        Assert.Equal("New description", renamed.Description);
        Assert.Equal(status, (await world.ReadProfileAsync(previous)).Status);
        Assert.Equal(previous.ApprovedAt, (await world.ReadProfileAsync(previous)).ApprovedAt);
    }

    [Fact]
    public async Task P2R05_T03_T04_NewDraftInheritsItemsAndCanBeEdited()
    {
        using var world = await Timeline.CreateAsync();
        var source = (await world.Profiles.GetProfileByIdAsync(world.A2026.Id))!;

        var draft = await world.Profiles.CreateProfileAsync(new()
        {
            Code = source.Code,
            Name = "Next version",
            JobPositionId = source.JobPositionId,
            EffectiveFrom = new DateOnly(2028, 1, 1),
        });

        Assert.Equal("DRAFT", draft.Status);
        Assert.Equal(world.B2027.Version + 1, draft.Version);
        Assert.Null(await world.Db.EvaluationProfiles.Where(p => p.Id == draft.Id).Select(p => p.ApprovedAt).SingleAsync());
        var copiedRoot = Assert.Single(draft.Items);
        var sourceRoot = Assert.Single(source.Items);
        Assert.Equal(sourceRoot.Name, copiedRoot.Name);
        Assert.Equal(sourceRoot.WeightPercent, copiedRoot.WeightPercent);
        Assert.NotEqual(sourceRoot.Id, copiedRoot.Id);
        Assert.Equal(sourceRoot.Children.Select(i => (i.KpiDefinitionId, i.WeightPercent, i.DisplayOrder)),
            copiedRoot.Children.Select(i => (i.KpiDefinitionId, i.WeightPercent, i.DisplayOrder)));
        Assert.Empty(sourceRoot.Children.Select(i => i.Id).Intersect(copiedRoot.Children.Select(i => i.Id)));
        var changed = await world.Profiles.UpdateItemAsync(draft.Id, copiedRoot.Id, new() { WeightPercent = 75m, DisplayOrder = 1 });
        Assert.Equal(75m, changed.WeightPercent);
    }

    [Fact]
    public async Task P2R05_T05_T06_SupersededProfileKeepsContentAndHistoricalResult()
    {
        using var world = await Timeline.CreateAsync();
        await AddResultAsync(world, world.December, PerformanceEvaluationStatus.Final);
        var before = await world.FormAsync(world.December);
        var approvedAt = world.A2026.ApprovedAt;
        var items = await ReadItemsAsync();

        await world.ApproveProfileAsync();

        var old = await world.ReadProfileAsync(world.A2026);
        Assert.Equal(EvaluationProfileStatus.Inactive, old.Status);
        Assert.Equal(approvedAt, old.ApprovedAt);
        Assert.Equal(items, await ReadItemsAsync());
        var after = await world.FormAsync(world.December);
        Assert.Equal(world.A2026.Id, after.Profile.Id);
        Assert.Equal(before.Summary.TotalScore, after.Summary.TotalScore);
        Assert.Equal(81m, after.Summary.TotalScore);

        async Task<(Guid, Guid?, Guid?, string?, decimal, int)[]> ReadItemsAsync()
        {
            var stored = await world.Db.EvaluationProfileItems.AsNoTracking()
                .Where(i => i.EvaluationProfileId == world.A2026.Id).OrderBy(i => i.Id).ToListAsync();
            return stored.Select(i => (i.Id, i.ParentItemId, i.KpiDefinitionId, i.Name, i.WeightPercent, i.DisplayOrder)).ToArray();
        }
    }

    private static EvaluationProfileItemInputDto ToInput(EvaluationProfileItemDto item) => new()
    {
        Name = item.KpiDefinitionId.HasValue ? null : item.Name,
        KpiDefinitionId = item.KpiDefinitionId,
        WeightPercent = item.WeightPercent,
        DisplayOrder = item.DisplayOrder,
        Children = item.Children.Select(ToInput).ToList(),
    };

    private static async Task<PerformanceEvaluation> AddResultAsync(Timeline world, EvaluationPeriod period, PerformanceEvaluationStatus status)
    {
        var result = new PerformanceEvaluation
        {
            Id = Guid.NewGuid(),
            EmployeeId = world.Employee.Id,
            DepartmentId = world.Department.Id,
            EvaluationProfileId = world.A2026.Id,
            EvaluationPeriodId = period.Id,
            Status = status,
            TotalScore = 81m,
        };
        world.Db.PerformanceEvaluations.Add(result);
        await world.Db.SaveChangesAsync();
        return result;
    }
}
