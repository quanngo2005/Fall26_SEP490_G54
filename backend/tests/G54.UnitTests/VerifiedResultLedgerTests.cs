using G54.BLL.Common.Constants;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.Submission;
using G54.BLL.Dtos.Verification;
using G54.BLL.Dtos.WorkTransaction;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace G54.UnitTests;

/// <summary>
/// How a matched Core Banking transaction writes the KPI ledger (<c>VerifiedResultRecorder</c>, reached through
/// <see cref="WorkTransactionService.AddAsync"/>): which target receives the result, how results add up, and what is
/// written when nothing can be attributed. A manager's decision never writes it (WORK_LIFECYCLE_CONTRACT.md §3, W01).
/// </summary>
public sealed class VerifiedResultLedgerTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 21, 4, 0, 0, TimeSpan.Zero); // 11:00 in Vietnam, 21 Oct
    private static readonly DateOnly BusinessToday = new(2026, 10, 21);

    // ----- Which target receives the result -------------------------------------------------

    [Fact]
    public async Task Import_AttributesTheResultToTheTargetWhosePeriodEndsFirst()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var wide = rig.AddTarget(kpi, rig.AddPeriod("YEAR", BusinessToday.AddDays(-200), BusinessToday.AddDays(100)));
        var narrow = rig.AddTarget(kpi, rig.AddPeriod("MONTH", BusinessToday.AddDays(-10), BusinessToday.AddDays(10)));
        await rig.SaveAsync();

        await rig.ImportAsync(25m);

        var progress = await rig.Db.ActualProgresses.SingleAsync();
        Assert.Equal(narrow.Id, progress.TargetAssignmentId);
        Assert.NotEqual(wide.Id, progress.TargetAssignmentId);
        Assert.Equal(25m, progress.Value);
        Assert.Equal(BusinessToday, progress.ProgressDate);
    }

    [Theory]
    [InlineData(0, 10)] // starts today
    [InlineData(-10, 0)] // ends today
    public async Task Import_UsesATargetWhileItsPeriodCoversTheBusinessToday(int startOffset, int endOffset)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(startOffset), BusinessToday.AddDays(endOffset)));
        await rig.SaveAsync();

        await rig.ImportAsync(25m);

        Assert.Equal(1, await rig.Db.WorkResultItems.CountAsync());
        Assert.Equal(1, await rig.Db.ActualProgresses.CountAsync());
        Assert.Equal(1, await rig.Db.VerifiedWorkResults.CountAsync());
        Assert.Equal(WorkStatus.Done, (await rig.Db.Works.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(1, 10)] // starts tomorrow
    [InlineData(-10, -1)] // ended yesterday
    public async Task Import_NotCreditedWhenTheTargetPeriodDoesNotCoverTheBusinessToday(int startOffset, int endOffset)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(startOffset), BusinessToday.AddDays(endOffset)));
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.KpiTargetNotAssigned, 25m);
    }

    [Fact]
    public async Task Import_NotCreditedWhenThereIsNoTargetAtAll()
    {
        using var rig = await Rig.CreateAsync();
        rig.AddWorkTypeKpi();
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.KpiTargetNotAssigned, 25m);
    }

    [Theory]
    [InlineData(TargetAssignmentStatus.Superseded)]
    [InlineData(TargetAssignmentStatus.Closed)]
    [InlineData(TargetAssignmentStatus.Draft)]
    public async Task Import_NotCreditedWhenTheOnlyTargetIsNotActive(TargetAssignmentStatus status)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)), status);
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.KpiTargetNotAssigned, 25m);
    }

    // ----- BR-15 mid-period target change: a result is attributed to the version in effect on its date -----

    [Fact]
    public async Task Import_OnOrAfterTheNewVersionsEffectiveDate_UsesTheActiveVersion()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var period = rig.AddPeriod("P", BusinessToday.AddDays(-30), BusinessToday.AddDays(30));
        var old = rig.AddTarget(kpi, period, TargetAssignmentStatus.Superseded);
        old.EffectiveFrom = BusinessToday.AddDays(-30);
        old.EffectiveTo = BusinessToday.AddDays(-1);
        var active = rig.AddTarget(kpi, period);
        active.EffectiveFrom = BusinessToday;
        active.PreviousVersionId = old.Id;
        active.Version = 2;
        await rig.SaveAsync();

        await rig.ImportAsync(25m);

        var progress = await rig.Db.ActualProgresses.SingleAsync();
        Assert.Equal(active.Id, progress.TargetAssignmentId);
    }

    [Fact]
    public async Task Import_BeforeTheNewVersionsEffectiveDate_FallsBackToTheFrozenVersionInEffectOnThatDate()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var period = rig.AddPeriod("P", BusinessToday.AddDays(-30), BusinessToday.AddDays(30));
        var old = rig.AddTarget(kpi, period, TargetAssignmentStatus.Superseded);
        old.EffectiveFrom = BusinessToday.AddDays(-30);
        old.EffectiveTo = BusinessToday.AddDays(5);
        var active = rig.AddTarget(kpi, period);
        active.EffectiveFrom = BusinessToday.AddDays(6); // starts after today: today's late result still belongs to "old"
        active.PreviousVersionId = old.Id;
        active.Version = 2;
        await rig.SaveAsync();

        await rig.ImportAsync(25m);

        var progress = await rig.Db.ActualProgresses.SingleAsync();
        Assert.Equal(old.Id, progress.TargetAssignmentId);
    }

    [Fact]
    public async Task Import_NotCreditedWhenTheOnlyTargetBelongsToAnotherEmployee()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)), owner: rig.Checker);
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.KpiTargetNotAssigned, 25m);
    }

    [Fact]
    public async Task Import_NotCreditedWhenOnlyOneHandoverRecipientHasATarget()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var period = rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5));
        rig.AddTarget(kpi, period); // the maker (referrer) has a target, the checker (processor) does not
        rig.AddAcceptedHandover(from: rig.Maker, to: rig.Checker, referrerSharePercent: 30m);
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.KpiTargetNotAssigned, 100m);
    }

    [Fact]
    public async Task Import_SplitsAcrossBothHandoverRecipientsWhenBothHaveATarget()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var period = rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5));
        rig.AddTarget(kpi, period);
        rig.AddTarget(kpi, period, owner: rig.Checker);
        rig.AddAcceptedHandover(from: rig.Maker, to: rig.Checker, referrerSharePercent: 30m);
        await rig.SaveAsync();

        await rig.ImportAsync(100m);

        var items = await rig.Db.WorkResultItems.ToListAsync();
        Assert.Equal(30m, items.Single(i => i.EmployeeId == rig.Maker.Id).Value);
        Assert.Equal(70m, items.Single(i => i.EmployeeId == rig.Checker.Id).Value);
    }

    [Fact]
    public async Task Import_StillCreditsATargetThatAlreadyReachedItsGoal()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var target = rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        target.TargetValue = 10m;
        await rig.SaveAsync();
        await rig.ImportAsync(10m);

        var second = await rig.AddSecondWorkAsync();
        await rig.ImportAsync(5m, second);

        Assert.Equal(15m, (await rig.Db.ActualProgresses.SingleAsync()).Value);
        Assert.Equal(2, await rig.Db.WorkResultItems.CountAsync());
    }

    // ----- Accumulation ---------------------------------------------------------------------

    [Fact]
    public async Task Import_AddsASecondResultOfTheSameDayToTheExistingProgressRow()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var target = rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();
        await rig.ImportAsync(25m);

        var second = await rig.AddSecondWorkAsync();
        await rig.ImportAsync(15m, second);

        var progress = await rig.Db.ActualProgresses.SingleAsync(); // one row for the day, not two
        Assert.Equal(target.Id, progress.TargetAssignmentId);
        Assert.Equal(40m, progress.Value);
        var items = await rig.Db.WorkResultItems.OrderBy(i => i.Value).ToListAsync();
        Assert.Equal([15m, 25m], items.Select(i => i.Value));
        Assert.All(items, item => Assert.Equal(progress.Id, item.ActualProgressId));
        Assert.Equal(2, await rig.Db.VerifiedWorkResults.CountAsync());
    }

    [Fact]
    public async Task Import_AValueOfZeroIsRecordedAsAnItemWithNoPoints()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.ImportAsync(0m);

        var item = await rig.Db.WorkResultItems.SingleAsync();
        Assert.Equal(0m, item.Value);
        Assert.Equal(0m, (await rig.Db.ActualProgresses.SingleAsync()).Value);
    }

    // ----- Multiplier (BR-48 Task Multiplier) -----------------------------------------------

    [Fact]
    public async Task Import_AppliesTheMappingMultiplierToTheRawValueAndStoresBoth()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi(multiplier: 1.5m);
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.ImportAsync(1m);

        var item = await rig.Db.WorkResultItems.SingleAsync();
        Assert.Equal(1m, item.RawValue);
        Assert.Equal(1.5m, item.MultiplierApplied);
        Assert.Equal(1.5m, item.Value);
        // The ledger holds the real amount; the multiplier is applied only when the KPI is scored.
        Assert.Equal(1m, (await rig.Db.ActualProgresses.SingleAsync()).Value);
    }

    [Fact]
    public async Task Import_SplitsTheHandoverOnTheRawValueThenAppliesTheMultiplierToEachShare()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi(multiplier: 1.5m);
        var period = rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5));
        rig.AddTarget(kpi, period);
        rig.AddTarget(kpi, period, owner: rig.Checker);
        rig.AddAcceptedHandover(from: rig.Maker, to: rig.Checker, referrerSharePercent: 30m);
        await rig.SaveAsync();

        await rig.ImportAsync(1m);

        var items = await rig.Db.WorkResultItems.ToListAsync();
        var referrer = items.Single(i => i.EmployeeId == rig.Maker.Id);
        var processor = items.Single(i => i.EmployeeId == rig.Checker.Id);
        Assert.Equal(0.3m, referrer.RawValue);
        Assert.Equal(0.45m, referrer.Value);
        Assert.Equal(0.7m, processor.RawValue);
        Assert.Equal(1.05m, processor.Value);
        Assert.All(items, i => Assert.Equal(1.5m, i.MultiplierApplied));
    }

    [Fact]
    public async Task Import_UsesTheMappingInEffectTodayOverAnExpiredOne()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpiWithMapping(1.0m, BusinessToday.AddDays(-365), BusinessToday.AddDays(-1)); // expired yesterday
        rig.AddMapping(kpi, 1.5m, BusinessToday, null); // in effect from today
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.ImportAsync(1m);

        var item = await rig.Db.WorkResultItems.SingleAsync();
        Assert.Equal(1.5m, item.MultiplierApplied);
        Assert.Equal(1.5m, item.Value);
    }

    [Fact]
    public async Task Import_UsesTheLatestEffectiveFromWhenMultipleMappingsAreInEffect()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpiWithMapping(1.0m, BusinessToday.AddDays(-365), null); // open-ended, older
        rig.AddMapping(kpi, 1.2m, BusinessToday.AddDays(-30), null); // open-ended, more recent EffectiveFrom
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.ImportAsync(1m);

        Assert.Equal(1.2m, (await rig.Db.WorkResultItems.SingleAsync()).MultiplierApplied);
    }

    [Fact]
    public async Task Import_CreditsEveryMappedKpiIncludingAnOptionalOne()
    {
        using var rig = await Rig.CreateAsync();
        var optional = rig.AddWorkTypeKpi(isRequired: false, effectiveFromDaysAgo: 1);
        var required = rig.AddWorkTypeKpi(effectiveFromDaysAgo: 365);
        var period = rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5));
        rig.AddTarget(optional, period);
        var requiredTarget = rig.AddTarget(required, period);
        await rig.SaveAsync();

        await rig.ImportAsync(1m);

        var progress = await rig.Db.ActualProgresses.ToListAsync();
        Assert.Equal(2, progress.Count);
        Assert.Contains(progress, p => p.TargetAssignmentId == requiredTarget.Id);
    }

    [Fact]
    public void SelectInEffectMapping_BreaksATieByIdWhateverTheOrderOfTheMappings()
    {
        var from = BusinessToday.AddDays(-1);
        var low = new WorkTypeKpi { Id = new Guid("00000000-0000-0000-0000-000000000001"), IsRequired = true, EffectiveFrom = from };
        var high = new WorkTypeKpi { Id = new Guid("00000000-0000-0000-0000-000000000002"), IsRequired = true, EffectiveFrom = from };

        Assert.Same(low, VerifiedResultRecorder.SelectInEffectMapping(new WorkType { WorkTypeKpis = [high, low] }, BusinessToday));
        Assert.Same(low, VerifiedResultRecorder.SelectInEffectMapping(new WorkType { WorkTypeKpis = [low, high] }, BusinessToday));
    }

    [Fact]
    public async Task Import_RecordsNoContributionWhenNoMappingIsInEffectToday()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpiWithMapping(1.5m, BusinessToday.AddDays(-365), BusinessToday.AddDays(-1)); // expired
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        var code = await rig.ImportAsync(1m);

        Assert.Equal(WorkTransactionStatus.Matched, code.Status);
        Assert.Equal(1, await rig.Db.VerifiedWorkResults.CountAsync());
        Assert.Empty(await rig.Db.WorkResultItems.ToListAsync());
        Assert.Empty(await rig.Db.ActualProgresses.ToListAsync());
    }

    [Fact]
    public async Task Import_EditingTheMultiplierAfterwardsDoesNotChangeAlreadyStoredItems()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi(multiplier: 1.5m);
        var target = rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();
        await rig.ImportAsync(1m);

        var firstItem = await rig.Db.WorkResultItems.SingleAsync();
        Assert.Equal(1.5m, firstItem.Value);

        // Admin changes the rate in place (same mapping row, new multiplier) for future approvals.
        var mapping = await rig.Db.WorkTypeKpis.SingleAsync(k => k.KpiDefinitionId == kpi.Id);
        mapping.Multiplier = 1.6m;
        await rig.SaveAsync();

        var second = await rig.AddSecondWorkAsync();
        await rig.ImportAsync(1m, second);

        // The already-stored item keeps its old value; only the new approval uses the new rate.
        var items = await rig.Db.WorkResultItems.OrderBy(i => i.Value).ToListAsync();
        Assert.Equal([1.5m, 1.6m], items.Select(i => i.Value));
        Assert.Equal(2m, (await rig.Db.ActualProgresses.SingleAsync(p => p.TargetAssignmentId == target.Id)).Value);
    }

    // ----- Nothing to credit ----------------------------------------------------------------

    [Fact]
    public async Task Import_AWorkTypeWithoutAnyKpiStillRecordsTheVerifiedResultButNoItem()
    {
        using var rig = await Rig.CreateAsync(); // its work type has no KPI mapping

        var code = await rig.ImportAsync(25m);

        Assert.Equal(WorkTransactionStatus.Matched, code.Status);
        Assert.Equal(1, await rig.Db.VerifiedWorkResults.CountAsync());
        Assert.Empty(await rig.Db.WorkResultItems.ToListAsync());
        Assert.Empty(await rig.Db.ActualProgresses.ToListAsync());
    }

    // ----- Several KPIs and the aggregation types -------------------------------------------

    [Fact]
    public async Task Import_CreditsACountKpiWithOneAndAnAmountKpiWithTheAmount()
    {
        using var rig = await Rig.CreateAsync();
        var cards = rig.AddKpi(KpiAggregationType.Sum);
        cards.ConversionBasis = KpiValueSource.Count;
        var amount = rig.AddKpi(KpiAggregationType.Sum, multiplier: 2m);
        var period = rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5));
        var cardsTarget = rig.AddTarget(cards, period);
        var amountTarget = rig.AddTarget(amount, period);
        await rig.SaveAsync();

        await rig.ImportAsync(500m);

        var progress = await rig.Db.ActualProgresses.ToListAsync();
        Assert.Equal(1m, progress.Single(p => p.TargetAssignmentId == cardsTarget.Id).Value);
        Assert.Equal(500m, progress.Single(p => p.TargetAssignmentId == amountTarget.Id).Value);
        var items = await rig.Db.WorkResultItems.ToListAsync();
        Assert.Equal(2, items.Count);
        Assert.Equal(1000m, items.Single(i => i.RawValue == 500m).Value);
        Assert.Equal(1, await rig.Db.VerifiedWorkResults.CountAsync());
    }

    [Fact]
    public async Task Import_WhenOneOfSeveralKpisHasNoTarget_WritesNothing()
    {
        using var rig = await Rig.CreateAsync();
        var cards = rig.AddKpi(KpiAggregationType.Sum);
        rig.AddKpi(KpiAggregationType.Sum);
        rig.AddTarget(cards, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.KpiTargetNotAssigned, 500m);
    }

    [Fact]
    public async Task Import_ARatioKpiAddsItsNumeratorAndDenominatorToTheDayRow()
    {
        using var rig = await Rig.CreateAsync();
        var ratio = rig.AddKpi(KpiAggregationType.Ratio);
        rig.AddTarget(ratio, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();
        await rig.ImportAsync(2m, denominator: 50m);

        var second = await rig.AddSecondWorkAsync();
        await rig.ImportAsync(1m, second, denominator: 50m);

        var progress = await rig.Db.ActualProgresses.SingleAsync();
        Assert.Equal(3m, progress.Value);
        Assert.Equal(100m, progress.Denominator);
    }

    [Fact]
    public async Task Import_ARatioKpiWithoutADenominatorIsNotCredited()
    {
        using var rig = await Rig.CreateAsync();
        var ratio = rig.AddKpi(KpiAggregationType.Ratio);
        rig.AddTarget(ratio, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.ValidationError, 2m);
    }

    [Fact]
    public async Task Import_AnAverageKpiCountsOneEntryPerContribution()
    {
        using var rig = await Rig.CreateAsync();
        var avg = rig.AddKpi(KpiAggregationType.Avg);
        rig.AddTarget(avg, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();
        await rig.ImportAsync(4m);

        var second = await rig.AddSecondWorkAsync();
        await rig.ImportAsync(6m, second);

        var progress = await rig.Db.ActualProgresses.SingleAsync();
        Assert.Equal(10m, progress.Value);
        Assert.Equal(2m, progress.Denominator); // average = 10 / 2 = 5
    }

    [Fact]
    public async Task Import_ASumKpiLeavesTheDenominatorEmpty()
    {
        using var rig = await Rig.CreateAsync();
        var sum = rig.AddKpi(KpiAggregationType.Sum);
        rig.AddTarget(sum, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.ImportAsync(4m);

        Assert.Null((await rig.Db.ActualProgresses.SingleAsync()).Denominator);
    }

    [Fact]
    public async Task Import_ANoAggregationKpiIsNotCredited()
    {
        using var rig = await Rig.CreateAsync();
        var none = rig.AddKpi(KpiAggregationType.NoAggregation);
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.KpiAggregationNotSupported, 4m);
    }

    // ----- Decisions that must not touch the ledger -----------------------------------------

    [Theory]
    [InlineData("REVISION_REQUIRED")]
    [InlineData("REJECTED")]
    public async Task NonApprovingDecisions_NeverWriteTheLedger(string decision)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        await rig.SaveAsync();

        await rig.Service().SubmitDecisionAsync(rig.Submission.Id, rig.CheckerAccount.Id, new SubmitVerificationDecisionDto
        {
            Decision = decision,
            Feedback = "Lý do đủ dài để hợp lệ.",
            // The payload check compares with the real clock, not the injected TimeProvider.
            ResubmitDeadline = DateTimeOffset.UtcNow.AddDays(3),
        });

        Assert.Empty(await rig.Db.VerifiedWorkResults.ToListAsync());
        Assert.Empty(await rig.Db.WorkResultItems.ToListAsync());
        Assert.Empty(await rig.Db.ActualProgresses.ToListAsync());
    }

    // W01, W03: with a mapping, a target and declared metrics in place, and even in a locked period, approval confirms the dossier only.
    [Theory]
    [InlineData(PeriodStatus.Open)]
    [InlineData(PeriodStatus.Locked)]
    public async Task Approving_ConfirmsTheDossierAndNeverWritesTheLedger(PeriodStatus status)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5), status));
        rig.Submission.Comment = ResultSubmissionService.BuildStoredComment(null, [new SubmissionMetricInputDto(kpi.Id, 25m, null)]);
        rig.Submission.EvidenceDate = null;
        await rig.SaveAsync();

        var result = await rig.Service().SubmitDecisionAsync(
            rig.Submission.Id, rig.CheckerAccount.Id, new SubmitVerificationDecisionDto { Decision = "APPROVED" });

        Assert.Equal("APPROVED", result.SubmissionStatus);
        Assert.Equal("VERIFIED", result.WorkStatus);
        Assert.Equal(1, await rig.Db.VerifiedWorkResults.CountAsync());
        Assert.Empty(await rig.Db.WorkResultItems.ToListAsync());
        Assert.Empty(await rig.Db.ActualProgresses.ToListAsync());
    }

    // ----- a locked period never receives progress ------------------------------------------------

    [Theory]
    [InlineData(PeriodStatus.Locked)]
    [InlineData(PeriodStatus.Closed)]
    public async Task Import_IntoALockedOrClosedPeriod_StaysInReviewAndWritesNothing(PeriodStatus status)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5), status));
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.PeriodLocked, 25m);
    }

    // BR-29: the target's own period is open, but a wider period containing the date (quarter, year) is locked.
    [Theory]
    [InlineData(PeriodStatus.Locked)]
    [InlineData(PeriodStatus.Closed)]
    public async Task Import_WhenAWiderPeriodContainingTheDateIsLocked_StaysInReviewAndWritesNothing(PeriodStatus status)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        rig.AddTarget(kpi, rig.AddPeriod("P-MONTH", BusinessToday.AddDays(-5), BusinessToday.AddDays(5)));
        rig.AddPeriod("P-QUARTER", BusinessToday.AddDays(-40), BusinessToday.AddDays(40), status);
        await rig.SaveAsync();

        await rig.AssertNotCreditedAsync(ErrorCodes.PeriodLocked, 25m);
    }

    [Theory]
    [InlineData(PeriodStatus.Open)]
    [InlineData(PeriodStatus.InReview)]
    public async Task Import_IntoAnOpenOrInReviewPeriod_StillRecordsProgress(PeriodStatus status)
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        var target = rig.AddTarget(kpi, rig.AddPeriod("P", BusinessToday.AddDays(-5), BusinessToday.AddDays(5), status));
        await rig.SaveAsync();

        await rig.ImportAsync(25m);

        Assert.Equal(25m, (await rig.Db.ActualProgresses.SingleAsync(p => p.TargetAssignmentId == target.Id)).Value);
    }

    [Fact]
    public async Task Import_WhenSeveralTargetsCoverTheDate_UsesTheEarliestEndingOne()
    {
        using var rig = await Rig.CreateAsync();
        var kpi = rig.AddWorkTypeKpi();
        // The month ends first, so it is the one that receives the progress. (A locked year now blocks the open month,
        // BR-29: see Approve_WhenAWiderPeriodContainingTheDateIsLocked_StaysInReviewAndWritesNothing.)
        var year = rig.AddTarget(kpi, rig.AddPeriod("YEAR", BusinessToday.AddDays(-200), BusinessToday.AddDays(100)));
        var month = rig.AddTarget(kpi, rig.AddPeriod("MONTH", BusinessToday.AddDays(-10), BusinessToday.AddDays(10)));
        await rig.SaveAsync();

        await rig.ImportAsync(25m);

        Assert.Equal(25m, (await rig.Db.ActualProgresses.SingleAsync(p => p.TargetAssignmentId == month.Id)).Value);
        Assert.False(await rig.Db.ActualProgresses.AnyAsync(p => p.TargetAssignmentId == year.Id));
    }

    // ----- Fixture --------------------------------------------------------------------------

    private sealed class Rig : IDisposable
    {
        private const string Product = "TX";
        private int _periodCounter;

        public required AppDbContext Db { get; init; }
        public required Department Department { get; init; }
        public required JobPosition Position { get; init; }
        public required Employee Maker { get; init; }
        public required Employee Checker { get; init; }
        public required Account CheckerAccount { get; init; }
        public required Work Work { get; init; }
        public required ResultSubmission Submission { get; init; }
        public required WorkType WorkType { get; init; }

        public static async Task<Rig> CreateAsync()
        {
            var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);

            var department = new Department
            {
                Id = Guid.NewGuid(),
                Code = "D",
                Name = "Department",
                LevelType = DepartmentLevelType.Department,
                Status = RecordStatus.Active,
                UpdatedAt = Now,
            };
            var position = new JobPosition
            {
                Id = Guid.NewGuid(),
                Code = "P",
                Title = "Position",
                Status = RecordStatus.Active,
                UpdatedAt = Now,
            };
            db.Departments.Add(department);
            db.JobPositions.Add(position);

            var maker = Person("MAKER", department, position);
            var checker = Person("CHECKER", department, position);
            db.Employees.AddRange(maker, checker);
            var account = new Account
            {
                Id = Guid.NewGuid(),
                EmployeeId = checker.Id,
                Username = "checker",
                PasswordHash = "hash",
                LastSyncAt = Now,
                UpdatedAt = Now,
            };
            db.Accounts.Add(account);

            var workType = new WorkType
            {
                Id = Guid.NewGuid(),
                Code = "WT",
                Name = "Work type",
                ProductCode = Product,
                Status = RecordStatus.Active,
                UpdatedAt = Now,
            };
            db.WorkTypes.Add(workType);

            var (work, submission) = NewSubmittedWork("WRK-1", maker, workType);
            db.Works.Add(work);
            db.ResultSubmissions.Add(submission);
            await db.SaveChangesAsync();

            return new Rig
            {
                Db = db,
                Department = department,
                Position = position,
                Maker = maker,
                Checker = checker,
                CheckerAccount = account,
                Work = work,
                Submission = submission,
                WorkType = workType,
            };
        }

        public VerificationService Service() => new(
            Db,
            NullLogger<VerificationService>.Instance,
            new FixedTime(Now),
            new FakePermissionService(null, new UserPermissionDto("verification", "decide", "All", "VERIFICATION_DECIDE")));

        public Task<int> SaveAsync() => Db.SaveChangesAsync();

        /// <summary>Imports a Core Banking row of <paramref name="amount"/> dated today and sends its code on the submission's work.</summary>
        public async Task<WorkTransactionDto> ImportAsync(decimal amount, ResultSubmission? submission = null, decimal? denominator = null)
        {
            var work = await Db.Works.SingleAsync(w => w.Id == (submission ?? Submission).WorkId);
            var code = $"TX-{work.Code}";
            Db.ImportedTransactions.Add(new ImportedTransaction
            {
                Id = Guid.NewGuid(),
                ImportBatchId = Guid.NewGuid(),
                TransactionCode = code,
                EmployeeId = work.AssigneeEmployeeId,
                ProductCode = Product,
                TransactionDate = BusinessToday,
                Amount = amount,
                Denominator = denominator,
            });
            await Db.SaveChangesAsync();
            var result = await new WorkTransactionService(Db, new FixedTime(Now))
                .AddAsync(work.Id, work.AssigneeEmployeeId, new AddWorkTransactionsRequestDto([code]));
            return Assert.Single(result.Items);
        }

        public KpiDefinition AddKpi(KpiAggregationType aggregation, bool isRequired = true, decimal multiplier = 1m)
        {
            var kpi = NewKpiDefinition();
            kpi.AggregationType = aggregation;
            AddMapping(kpi, multiplier, BusinessToday.AddDays(-365), null, isRequired);
            return kpi;
        }

        public KpiDefinition AddWorkTypeKpi(decimal multiplier = 1m, bool isRequired = true, int effectiveFromDaysAgo = 365)
        {
            var kpi = NewKpiDefinition();
            AddMapping(kpi, multiplier, BusinessToday.AddDays(-effectiveFromDaysAgo), null, isRequired);
            return kpi;
        }

        /// <summary>Adds another WorkTypeKpi mapping row for the same (new) KPI, with its own effective window and multiplier.</summary>
        public KpiDefinition AddWorkTypeKpiWithMapping(decimal multiplier, DateOnly effectiveFrom, DateOnly? effectiveTo)
        {
            var kpi = NewKpiDefinition();
            AddMapping(kpi, multiplier, effectiveFrom, effectiveTo);
            return kpi;
        }

        /// <summary>Adds a second mapping row of <paramref name="kpi"/> on the same work type (BR-48: a new EffectiveFrom row for a rate change).</summary>
        public void AddMapping(KpiDefinition kpi, decimal multiplier, DateOnly effectiveFrom, DateOnly? effectiveTo, bool isRequired = true)
        {
            Db.WorkTypeKpis.Add(new WorkTypeKpi
            {
                Id = Guid.NewGuid(),
                WorkTypeId = WorkType.Id,
                KpiDefinitionId = kpi.Id,
                IsRequired = isRequired,
                Multiplier = multiplier,
                EffectiveFrom = effectiveFrom,
                EffectiveTo = effectiveTo,
                UpdatedAt = Now,
            });
        }

        private KpiDefinition NewKpiDefinition()
        {
            var group = new KpiGroup { Id = Guid.NewGuid(), Code = "G", Name = "Group", Status = KpiStatus.Active, UpdatedAt = Now };
            var kpi = new KpiDefinition
            {
                Id = Guid.NewGuid(),
                KpiGroupId = group.Id,
                Code = "KPI",
                Name = "KPI",
                Unit = "unit",
                AggregationType = KpiAggregationType.Sum,
                ConversionBasis = KpiValueSource.Amount,
                Direction = KpiDirection.HigherBetter,
                Status = KpiStatus.Active,
                UpdatedAt = Now,
            };
            Db.KpiGroups.Add(group);
            Db.KpiDefinitions.Add(kpi);
            return kpi;
        }

        public EvaluationPeriod AddPeriod(string code, DateOnly start, DateOnly end, PeriodStatus status = PeriodStatus.Open)
        {
            var period = new EvaluationPeriod
            {
                Id = Guid.NewGuid(),
                Code = $"{code}-{++_periodCounter}",
                Name = code,
                PeriodType = PeriodType.Month,
                StartDate = start,
                EndDate = end,
                Status = status,
                UpdatedAt = Now,
            };
            Db.EvaluationPeriods.Add(period);
            return period;
        }

        public TargetAssignment AddTarget(
            KpiDefinition kpi,
            EvaluationPeriod period,
            TargetAssignmentStatus status = TargetAssignmentStatus.Active,
            Employee? owner = null)
        {
            var target = new TargetAssignment
            {
                Id = Guid.NewGuid(),
                KpiDefinitionId = kpi.Id,
                EmployeeId = (owner ?? Maker).Id,
                EvaluationPeriodId = period.Id,
                Version = 1,
                TargetValue = 100m,
                Status = status,
                CreatedAt = Now,
                UpdatedAt = Now,
            };
            Db.TargetAssignments.Add(target);
            return target;
        }

        public TaskHandover AddAcceptedHandover(Employee from, Employee to, decimal referrerSharePercent)
        {
            var handover = new TaskHandover
            {
                Id = Guid.NewGuid(),
                WorkId = Work.Id,
                FromEmployeeId = from.Id,
                ToEmployeeId = to.Id,
                Status = HandoverStatus.Accepted,
                Reason = "Handover",
                ReferrerSharePercent = referrerSharePercent,
                HandoverAt = Now,
                AcceptedAt = Now,
                UpdatedAt = Now,
            };
            Db.TaskHandovers.Add(handover);
            Work.AssigneeEmployeeId = to.Id;
            return handover;
        }

        /// <summary>The imported code stays IN_REVIEW with <paramref name="reason"/>; nothing reaches the ledger and the work is not done.</summary>
        public async Task AssertNotCreditedAsync(string reason, decimal amount)
        {
            var code = await ImportAsync(amount);

            Assert.Equal(WorkTransactionStatus.InReview, code.Status);
            Assert.Equal(reason, code.Reason);
            Assert.Empty(await Db.VerifiedWorkResults.ToListAsync());
            Assert.Empty(await Db.WorkResultItems.ToListAsync());
            Assert.Empty(await Db.ActualProgresses.ToListAsync());
            Assert.Equal(WorkStatus.Submitted, (await Db.Works.SingleAsync()).Status);
        }

        public async Task<ResultSubmission> AddSecondWorkAsync()
        {
            var (work, submission) = NewSubmittedWork("WRK-2", Maker, WorkType);
            Db.Works.Add(work);
            Db.ResultSubmissions.Add(submission);
            await Db.SaveChangesAsync();
            return submission;
        }

        public void Dispose() => Db.Dispose();

        private static (Work Work, ResultSubmission Submission) NewSubmittedWork(string code, Employee maker, WorkType workType)
        {
            var work = new Work
            {
                Id = Guid.NewGuid(),
                Code = code,
                Title = code,
                WorkTypeId = workType.Id,
                AssigneeEmployeeId = maker.Id,
                CreatedBy = maker.Id,
                Status = WorkStatus.Submitted,
                Priority = WorkPriority.Medium,
                UpdatedAt = Now,
            };
            var submission = new ResultSubmission
            {
                Id = Guid.NewGuid(),
                WorkId = work.Id,
                SubmitterEmployeeId = maker.Id,
                SubmissionNo = 1,
                Status = SubmissionStatus.Submitted,
                SubmittedAt = Now,
                UpdatedAt = Now,

                // KPI-CALC F2 (P3R-01): the evidenced event happened on the business day these cases approve on.
                EvidenceDate = BusinessToday,
            };
            return (work, submission);
        }

        private static Employee Person(string code, Department department, JobPosition position) => new()
        {
            Id = Guid.NewGuid(),
            EmployeeCode = code,
            FullName = code,
            Email = $"{code.ToLowerInvariant()}@example.test",
            DepartmentId = department.Id,
            JobPositionId = position.Id,
            Status = EmployeeStatus.Active,
            LastSyncAt = Now,
            UpdatedAt = Now,
        };
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
