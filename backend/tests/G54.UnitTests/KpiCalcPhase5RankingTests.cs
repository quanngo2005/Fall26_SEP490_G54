using G54.BLL.Common;
using G54.BLL.Common.Constants;
using G54.BLL.Common.Exceptions;
using G54.BLL.Common.Workflow;
using G54.BLL.Dtos.Employee;
using G54.BLL.Dtos.Permission;
using G54.BLL.Dtos.SystemParameter;
using G54.BLL.Services;
using G54.DAL;
using G54.DAL.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace G54.UnitTests;

/// <summary>
/// KPI-CALC Phase 5C acceptance: TC-D01, D03, Y01..Y06, A03, N01, N04..N07, N10, N24. The expected tiers and ranks come from
/// the acceptance matrix, not from the engine.
/// </summary>
public sealed class KpiCalcPhase5RankingTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 28, 3, 0, 0, TimeSpan.Zero);

    // ----- N01, D03, A03: thresholds, ties and the official order -------------------------------------

    [Theory]
    [InlineData(84.9960, "B")]
    [InlineData(85.0000, "A3")]
    [InlineData(85.0040, "A3")]
    public void N01_AThresholdIsComparedBeforeDisplayRounding(decimal score, string expected)
    {
        var id = Guid.NewGuid();

        var result = RankingRuleEngine.EvaluateRoster([Subject(id, "RM", score)], RankingRuleEngine.DefaultDefinition())[id];

        Assert.Equal(expected, result.ProposedTier);
        Assert.Equal(score, result.EffectiveScore);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void D03_EqualEmployeesShareARank_WhateverTheInputOrder(bool reversed)
    {
        var (a, b, c, d) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        List<RankingSubjectInput> subjects =
        [
            Subject(a, "RM-A", 90m, 90m, 90m, 90m),
            Subject(b, "RM-B", 90m, 92m, 85m, 86m),
            Subject(c, "RM-C", 90m, 90m, 90m, 90m),
            Subject(d, "RM-D", 85m, 85m, 85m, 85m),
        ];
        if (reversed)
        {
            subjects.Reverse();
        }

        var policy = RankingRuleEngine.DefaultDefinition() with { Tiers = [new("A1", 1, 80m), new("B", 2, 0m)], Rules = [] };
        var ranks = RankingRuleEngine.EvaluateRoster(subjects, policy);

        Assert.Equal([2, 1, 2, 4], new[] { a, b, c, d }.Select(id => ranks[id].Rank!.Value));
    }

    [Fact]
    public void D03_ComplianceDecidesWhenTheStoredOrderStopsAtServiceQuality()
    {
        var (low, high) = (Guid.NewGuid(), Guid.NewGuid());

        var ranks = RankingRuleEngine.EvaluateRoster(
            [Subject(low, "RM-A", 90m, 90m, 90m, 80m), Subject(high, "RM-B", 90m, 90m, 90m, 88m)],
            RankingRuleEngine.DefaultDefinition());

        Assert.Equal(1, ranks[high].Rank);
        Assert.Equal(2, ranks[low].Rank);
    }

    [Fact]
    public void A03_TheFinalTierComesBeforeTheScore()
    {
        (string Code, decimal Score, string Tier)[] roster =
            [("A", 98m, "A3"), ("B", 96m, "A1"), ("C", 92m, "A2"), ("D", 88m, "A3"), ("E", 86m, "A2")];
        var ids = roster.ToDictionary(r => r.Code, _ => Guid.NewGuid());

        var ranks = RankingRuleEngine.OfficialRanks(
            roster.Select(r => new RankCandidate(Subject(ids[r.Code], r.Code, r.Score), r.Score, r.Tier)),
            ["A1", "A2", "A3", "B", "C"],
            null);

        Assert.Equal("BCEAD", string.Concat(ids.OrderBy(i => ranks[i.Value]).Select(i => i.Key)));
    }

    [Fact]
    public async Task A03_CalibrationMovesTheOfficialRank()
    {
        using var w = new World();
        var first = w.Rm("RM1", 91m);
        var second = w.Rm("RM2", 90m);
        w.Evaluation(first, 91m, PerformanceEvaluationStatus.Submitted, calibrated: "A3");
        w.Evaluation(second, 90m, PerformanceEvaluationStatus.Submitted);

        var roster = await w.RosterAsync();

        Assert.Equal((1, "A2"), (roster[second.Id].Rank!.Value, roster[second.Id].CalibratedTier));
        Assert.Equal((2, "A3"), (roster[first.Id].Rank!.Value, roster[first.Id].CalibratedTier));
        Assert.Equal("A2", roster[first.Id].ProposedTier);
    }

    // ----- Y05, N07: caps ----------------------------------------------------------------------------

    [Theory]
    [InlineData("PROMOTE_STEPS")]
    [InlineData("SET_MIN_TIER")]
    [InlineData("SET_EXACT_TIER")]
    public void N07_NoLaterRuleLiftsTheTierAboveACap(string action)
    {
        var id = Guid.NewGuid();
        var policy = Policy(
            Rule("cap", new("CAP_MAX_TIER", TierCode: "B")),
            Rule("lift", new RankingRuleActionDto(action, TierCode: "A3", NumericValue: 1m)));

        var result = RankingRuleEngine.EvaluateRoster([Subject(id, "RM", 96m)], policy)[id];

        Assert.Equal(("A1", "B", "B"), (result.BaseTier, result.CapTier, result.ProposedTier));
    }

    [Fact]
    public void N07_ACapHoldsEvenWhenTheTierWasAlreadyUnderIt()
    {
        var id = Guid.NewGuid();
        var policy = Policy(Rule("cap", new("CAP_MAX_TIER", TierCode: "B")), Rule("lift", new("PROMOTE_STEPS", NumericValue: 3m)));

        var result = RankingRuleEngine.EvaluateRoster([Subject(id, "RM", 60m)], policy)[id];

        Assert.Equal(("C", "B"), (result.BaseTier, result.ProposedTier));
    }

    [Theory]
    [InlineData(98, new[] { "A3" }, "A3")]
    [InlineData(98, new[] { "A3", "B" }, "B")]
    [InlineData(98, new[] { "B", "A3" }, "B")]
    [InlineData(60, new[] { "A3" }, "C")]
    public void Y05_TheStrictestCapOnlyLowersOrKeeps_AndTheScoreStays(int score, string[] caps, string expected)
    {
        var id = Guid.NewGuid();
        var policy = Policy([.. caps.Select(c => Rule($"cap {c}", new("CAP_MAX_TIER", TierCode: c)))]);

        var result = RankingRuleEngine.EvaluateRoster([Subject(id, "RM", score)], policy)[id];

        Assert.Equal(expected, result.ProposedTier);
        Assert.Equal(score, result.EffectiveScore);
    }

    // ----- Y01, Y02, N04: which events count -----------------------------------------------------------

    [Fact]
    public async Task Y01_OnlyConfirmedAndResolvedEventsCount_OnEveryScreen()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 95m);
        w.Risk(rm, RiskEventStatus.Open, 3m);
        w.Risk(rm, RiskEventStatus.Confirmed, 5m);
        w.Risk(rm, RiskEventStatus.Resolved, 5m);
        w.Risk(rm, RiskEventStatus.Dismissed, 3m);

        var row = (await w.RosterAsync())[rm.Id];
        var form = await w.Evaluations.GetEvaluationFormAsync(rm.Id, w.Period.Id, w.Manager.Id);
        var board = (await w.Evaluations.GetRankingBoardAsync(w.Period.Id, w.Department.Id, null, w.Manager.Id)).StaffRows.Single(r => r.EmployeeId == rm.Id);
        var ledger = await w.Dashboards().GetEmployeeLedgerAsync(w.ManagerAccount.Id, rm.Id, w.Period.Id, null, 1, 50);

        Assert.Equal((85m, 10m), (row.TotalScore, row.RiskPenalty));
        Assert.Equal((85m, 10m), (form.Summary.TotalScore, form.Summary.TotalRiskPenalty));
        Assert.Equal((85m, 10m, 2m), (board.QuantitativeScore.Value, board.RiskPenalty.Value, board.RiskEventCount.Value));
        Assert.Equal(-10m, ledger.Summary.RiskPenaltyPoints);
    }

    [Fact]
    public async Task N04_AnOpenCriticalEventNeitherPenalisesNorCaps()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 96m);
        w.Risk(rm, RiskEventStatus.Open, null, RiskEventSeverity.Critical);

        var row = (await w.RosterAsync())[rm.Id];

        Assert.Equal((96m, "A1", null), (row.TotalScore, row.ProposedTier, row.TierCap));
    }

    [Theory]
    [InlineData(91.6, 86.6, "A3")] // the KPI itself lost 3.4 points on its own evidence
    [InlineData(95, 90, "A3")] // no KPI mapping: the event does not touch the KPI score
    public async Task Y02_TheKpiThePenaltyAndTheCapEachCountOnce(decimal kpiScore, decimal total, string tier)
    {
        using var w = new World(downgradeCap: "A3");
        var rm = w.Rm("RM1", kpiScore);
        w.Risk(rm, RiskEventStatus.Confirmed, 5m, RiskEventSeverity.Critical);

        var row = (await w.RosterAsync())[rm.Id];

        Assert.Equal((kpiScore, total, tier), (row.BusinessScore, row.TotalScore, row.ProposedTier));
    }

    // ----- Y03, N05, N24: the penalty is fixed at confirmation -----------------------------------------

    [Fact]
    public async Task Y03_N24_AConfirmedPenaltyKeepsItsAmountAndItsVersion()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m);
        var firstVersion = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
        var secondVersion = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero);
        var parameter = new SystemParameter { Key = "riskPenaltyHigh", Value = "10", UpdatedAt = firstVersion };
        w.Db.Add(parameter);
        var x = w.Risk(rm, RiskEventStatus.Open, null, RiskEventSeverity.High);
        var y = w.Risk(rm, RiskEventStatus.Open, null, RiskEventSeverity.High);
        var own = w.Risk(rm, RiskEventStatus.Open, 3m, RiskEventSeverity.High);
        var unconfigured = w.Risk(rm, RiskEventStatus.Open, null, RiskEventSeverity.Low);
        await w.Db.SaveChangesAsync();

        await w.Risks.ConfirmAsync(x.Id, w.Manager.Id);
        await w.Risks.ConfirmAsync(own.Id, w.Manager.Id);
        await w.Risks.ConfirmAsync(unconfigured.Id, w.Manager.Id);
        parameter.Value = "12";
        parameter.UpdatedAt = secondVersion;
        await w.Db.SaveChangesAsync();
        await w.Risks.ConfirmAsync(y.Id, w.Manager.Id);
        parameter.Value = "15";
        parameter.UpdatedAt = Now;
        await w.Db.SaveChangesAsync();

        Assert.Equal((10m, "PARAM:riskPenaltyHigh@2026-09-01T00:00:00.000000Z"), (x.ConfirmedPenalty, x.PenaltySource));
        Assert.Equal((12m, "PARAM:riskPenaltyHigh@2026-10-20T00:00:00.000000Z"), (y.ConfirmedPenalty, y.PenaltySource));
        Assert.Equal((3m, "EVENT"), (own.ConfirmedPenalty, own.PenaltySource));
        Assert.Equal((2m, "DEFAULT:riskPenaltyLow"), (unconfigured.ConfirmedPenalty, unconfigured.PenaltySource));
        Assert.All([x, y, own], e => Assert.Equal((w.Manager.Id, Now), (e.ConfirmedBy, e.ConfirmedAt)));
        Assert.Equal(73m, (await w.RosterAsync())[rm.Id].TotalScore); // 100 - 10 - 12 - 3 - 2
    }

    [Fact]
    public async Task N05_TheLedgerAndTheFormUseTheSameConfiguredPenalty()
    {
        var options = new SystemParametersOptions { RiskPenaltyHigh = 12m };
        using var w = new World(options);
        var rm = w.Rm("RM1", 100m);
        w.Risk(rm, RiskEventStatus.Confirmed, null, RiskEventSeverity.High);
        await w.Db.SaveChangesAsync();

        var form = await w.Evaluations.GetEvaluationFormAsync(rm.Id, w.Period.Id, w.Manager.Id);
        var ledger = await w.Dashboards(options).GetEmployeeLedgerAsync(w.ManagerAccount.Id, rm.Id, w.Period.Id, null, 1, 50);

        Assert.Equal(12m, form.Summary.TotalRiskPenalty);
        Assert.Equal(-12m, ledger.Summary.RiskPenaltyPoints);
    }

    // ----- Y04, N06: which period pays -----------------------------------------------------------------

    [Fact]
    public async Task Y04_AnEventCountsOnceInEachPeriodOfItsDay_OnlyOnceConfirmed()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m);
        var september = w.AddPeriod("2026-09", PeriodType.Month, new(2026, 9, 1), new(2026, 9, 30));
        var quarter = w.AddPeriod("2026-Q3", PeriodType.Quarter, new(2026, 7, 1), new(2026, 9, 30));
        var year = w.AddPeriod("2026", PeriodType.Year, new(2026, 1, 1), new(2026, 12, 31));
        var risk = w.Risk(rm, RiskEventStatus.Open, 5m, occurredAt: new DateTimeOffset(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        await w.Db.SaveChangesAsync();
        EvaluationPeriod[] periods = [september, quarter, year, w.Period];

        Assert.Equal([0m, 0m, 0m, 0m], await w.PenaltiesAsync(rm, periods));
        // Confirmed in October, before September's autoLockAt (12/10 17:00): past it the period takes no penalty (N21).
        var early = new RiskEventService(w.Db, NullLogger<RiskEventService>.Instance,
            new FixedTime(new DateTimeOffset(2026, 10, 5, 9, 0, 0, TimeSpan.FromHours(7))));
        await early.ConfirmAsync(risk.Id, w.Manager.Id);

        Assert.Equal([5m, 5m, 5m, 0m], await w.PenaltiesAsync(rm, periods));
    }

    // Review 5D-BE-3 group 3 (N21): past its autoLockAt a period refuses the penalty even if the sweep has not locked it;
    // the risk contract's code stays RISK_EVENT_PERIOD_UNAVAILABLE.
    [Fact]
    public async Task Y04_AnOverduePeriodStillOpen_RefusesTheConfirmation()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m);
        w.AddPeriod("2026-09", PeriodType.Month, new(2026, 9, 1), new(2026, 9, 30));
        var risk = w.Risk(rm, RiskEventStatus.Open, 5m, occurredAt: new DateTimeOffset(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        await w.Db.SaveChangesAsync();

        var refused = await Assert.ThrowsAsync<G54.BLL.Common.Exceptions.ConflictException>(() => w.Risks.ConfirmAsync(risk.Id, w.Manager.Id));
        Assert.Equal(G54.BLL.Common.Constants.ErrorCodes.RiskEventPeriodUnavailable, refused.ErrorCode);
        Assert.Null(risk.ConfirmedPenalty);
    }

    [Fact]
    public async Task Y04_ALockedPeriodRefusesTheConfirmation()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m);
        w.AddPeriod("2026-09", PeriodType.Month, new(2026, 9, 1), new(2026, 9, 30)).Status = PeriodStatus.Locked;
        var risk = w.Risk(rm, RiskEventStatus.Open, 5m, occurredAt: new DateTimeOffset(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        await w.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<G54.BLL.Common.Exceptions.ConflictException>(() => w.Risks.ConfirmAsync(risk.Id, w.Manager.Id));
        Assert.Null(risk.ConfirmedPenalty);
    }

    // 5F: real data also has a period per day, which never locks; the locked month still refuses the event.
    [Theory]
    [InlineData(PeriodStatus.Locked)]
    [InlineData(PeriodStatus.Open)] // past its autoLockAt
    public async Task Y04_AnOpenDayPeriodDoesNotReopenTheMonth(PeriodStatus monthStatus)
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m);
        w.AddPeriod("2026-09", PeriodType.Month, new(2026, 9, 1), new(2026, 9, 30)).Status = monthStatus;
        w.AddPeriod("D2026-09-28", PeriodType.Day, new(2026, 9, 28), new(2026, 9, 28));
        var risk = w.Risk(rm, RiskEventStatus.Open, 5m, occurredAt: new DateTimeOffset(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(7)));
        await w.Db.SaveChangesAsync();

        var refused = await Assert.ThrowsAsync<G54.BLL.Common.Exceptions.ConflictException>(() => w.Risks.ConfirmAsync(risk.Id, w.Manager.Id));
        Assert.Equal(G54.BLL.Common.Constants.ErrorCodes.RiskEventPeriodUnavailable, refused.ErrorCode);
        Assert.Null(risk.ConfirmedPenalty);
    }

    // 5F: a week has no lock of its own, so an ended week never closes a month that is still open.
    [Fact]
    public async Task N21_AnEndedWeekDoesNotRefuseAnEventOfTheOpenMonth()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m);
        w.AddPeriod("2026-W40", PeriodType.Week, new(2026, 9, 28), new(2026, 10, 4));
        var risk = w.Risk(rm, RiskEventStatus.Open, 5m, occurredAt: new DateTimeOffset(2026, 10, 2, 9, 0, 0, TimeSpan.FromHours(7)));
        await w.Db.SaveChangesAsync();
        var late = new RiskEventService(w.Db, NullLogger<RiskEventService>.Instance,
            new FixedTime(new DateTimeOffset(2026, 10, 25, 9, 0, 0, TimeSpan.FromHours(7))));

        await late.ConfirmAsync(risk.Id, w.Manager.Id);

        Assert.Equal(RiskEventStatus.Confirmed, risk.Status);
    }

    [Fact]
    public async Task N06_AnEventAtThreeInTheMorningBelongsToTheVietnameseDay()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m);
        var september = w.AddPeriod("2026-09", PeriodType.Month, new(2026, 9, 1), new(2026, 9, 30));
        w.Risk(rm, RiskEventStatus.Confirmed, 5m, occurredAt: new DateTimeOffset(2026, 10, 1, 3, 0, 0, TimeSpan.FromHours(7)));
        await w.Db.SaveChangesAsync();

        Assert.Equal([0m, 5m], await w.PenaltiesAsync(rm, september, w.Period));
    }

    // ----- Y06: focus KPIs -----------------------------------------------------------------------------

    [Fact]
    public async Task Y06_MissingAFocusKpiCapsTheTierAndKeepsTheScore()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 100m, service: 80m);
        w.Period.FocusKpiIds = $"[\"{w.ServiceKpi.Id}\"]";

        var row = (await w.RosterAsync())[rm.Id];

        Assert.Equal((96m, "A1", "A3", "A3"), (row.TotalScore, row.ScoreTier, row.TierCap, row.ProposedTier)); // 100x70% + 80x20% + 100x10%
    }

    [Fact]
    public async Task Y06_AMissingTargetKeepsTheTierPending()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 97m);
        w.Evaluation(rm, 97m, PerformanceEvaluationStatus.Submitted);
        w.Db.TargetAssignments.Local.Single(t => t.EmployeeId == rm.Id && t.KpiDefinitionId == w.ServiceKpi.Id).Status = TargetAssignmentStatus.Superseded;
        w.Period.FocusKpiIds = $"[\"{w.ServiceKpi.Id}\"]";

        var row = (await w.RosterAsync())[rm.Id];

        Assert.Equal((97m, null, null, null), (row.TotalScore, row.ProposedTier, row.CalibratedTier, row.Rank));
        Assert.Contains(row.ProposedTierExplanation!, line => line.Contains("Chưa đủ căn cứ xét KPI trọng tâm"));
    }

    [Fact]
    public async Task Y06_WhenEveryFocusKpiIsNotApplicable_TheTierWaitsForAPolicy()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 97m);
        w.Evaluation(rm, 97m, PerformanceEvaluationStatus.Submitted);
        w.Db.TargetAssignments.Local.Single(t => t.EmployeeId == rm.Id && t.KpiDefinitionId == w.ServiceKpi.Id).TargetValue = 0m;
        w.Period.FocusKpiIds = $"[\"{w.ServiceKpi.Id}\"]";

        var row = (await w.RosterAsync())[rm.Id];

        Assert.Null(row.ProposedTier);
        Assert.Contains(row.ProposedTierExplanation!, line => line.Contains("chờ chính sách"));
    }

    [Fact]
    public async Task Y06_AProfileWithoutTheFocusKpiHasNoRequirement()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 97m);
        w.Period.FocusKpiIds = $"[\"{Guid.NewGuid()}\"]";

        Assert.Equal("A1", (await w.RosterAsync())[rm.Id].ProposedTier);
    }

    // ----- N10: one rank everywhere --------------------------------------------------------------------

    [Fact]
    public async Task N10_ThePersonalPageShowsTheRankOfTheDepartmentBoard()
    {
        using var w = new World();
        var capped = w.Rm("RM1", 98m);
        var better = w.Rm("RM2", 91m);
        w.Evaluation(capped, 98m, PerformanceEvaluationStatus.Final, final: "A3");
        w.Evaluation(better, 91m, PerformanceEvaluationStatus.Final, final: "A2");
        // P5D-06: the personal page shows the rank once the results are published.
        foreach (var pe in w.Db.ChangeTracker.Entries<PerformanceEvaluation>().Select(e => e.Entity))
        {
            pe.SnapshotJson = """{"Kind":"PUBLISHED"}""";
        }

        var roster = await w.RosterAsync();
        var board = await w.Evaluations.GetRankingBoardAsync(w.Period.Id, w.Department.Id, null, w.Manager.Id);
        var personal = await w.Evaluations.GetPersonalEvaluationAsync(w.Period.Id, capped.Id);

        Assert.Equal(1, roster[better.Id].Rank);
        Assert.Equal(2, roster[capped.Id].Rank);
        Assert.Equal(2, board.StaffRows.Single(r => r.EmployeeId == capped.Id).Rank);
        Assert.Equal((2, 2), (personal.RankingPosition, personal.RankingTotalEmployees));
    }

    // ----- D01: leavers --------------------------------------------------------------------------------

    [Fact]
    public async Task D01_ALeaverKeepsTheFinishedPeriodsAndLeavesTheOthersWithAReason()
    {
        using var w = new World();
        var leaver = w.Rm("RM-D", 90m);
        w.Db.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = leaver.Id,
            DepartmentId = w.Department.Id,
            EffectiveFrom = new(2025, 1, 1),
            EffectiveTo = new(2026, 10, 1), // last working day 30/09
        });
        leaver.Status = EmployeeStatus.Terminated;
        var q3 = w.AddPeriod("2026-Q3", PeriodType.Quarter, new(2026, 7, 1), new(2026, 9, 30));
        var year = w.AddPeriod("2026", PeriodType.Year, new(2026, 1, 1), new(2026, 12, 31));
        w.Evaluation(leaver, 90m, PerformanceEvaluationStatus.Submitted, period: q3);
        w.Evaluation(leaver, 90m, PerformanceEvaluationStatus.Submitted, period: year);

        var inQ3 = (await w.RosterAsync(q3))[leaver.Id];
        var inYear = (await w.RosterAsync(year))[leaver.Id];
        var inOctober = await w.RosterAsync();

        Assert.Equal((1, (string?)null), (inQ3.Rank!.Value, inQ3.RankExclusionReason));
        Assert.Null(inYear.Rank);
        Assert.Null(inYear.ProposedTier);
        Assert.Contains("30/09/2026", inYear.RankExclusionReason);
        Assert.DoesNotContain(leaver.Id, inOctober.Keys);
    }

    // Review 5D-1 point 7, P5D-01: an employee left out of the ranking does not block the approval and is approved
    // without a tier; they never get a made-up one.
    [Fact]
    public async Task D01_ALeaverOutOfTheRanking_IsApprovedWithoutATier()
    {
        using var w = new World();
        var leaver = w.Rm("RM-D", 90m);
        w.Db.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = leaver.Id,
            DepartmentId = w.Department.Id,
            EffectiveFrom = new(2025, 1, 1),
            EffectiveTo = new(2026, 10, 1),
        });
        leaver.Status = EmployeeStatus.Terminated;
        var year = w.AddPeriod("2026", PeriodType.Year, new(2026, 1, 1), new(2026, 12, 31));
        w.Evaluation(leaver, 90m, PerformanceEvaluationStatus.Submitted, period: year);
        await w.Db.SaveChangesAsync();

        await w.Evaluations.ApproveDepartmentCalibrationAsync(
            w.Department.Id, new G54.BLL.Dtos.Evaluation.ApproveDepartmentRankingRequestDto(year.Id, null), w.Manager.Id);

        var stored = w.Db.PerformanceEvaluations.Single(pe => pe.EmployeeId == leaver.Id && pe.EvaluationPeriodId == year.Id);
        Assert.Equal(PerformanceEvaluationStatus.Final, stored.Status);
        Assert.Null(stored.FinalTier);
    }

    // M5 (P5D-01): a leaver left out of the ranking neither keeps the department from counting as sent nor blocks sending.
    [Fact]
    public async Task M5_ALeaverOutOfTheRanking_DoesNotHoldIsSentOrTheSendBlockers()
    {
        using var w = new World();
        w.ManagerHoldsTheManagerPosition();
        var leaver = w.Rm("RM-L", 90m);
        var stayer = w.Rm("RM-K", 80m);
        w.Db.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = leaver.Id,
            DepartmentId = w.Department.Id,
            EffectiveFrom = new(2025, 1, 1),
            EffectiveTo = new(2026, 10, 1),
        });
        leaver.Status = EmployeeStatus.Terminated;
        var year = w.AddPeriod("2026", PeriodType.Year, new(2026, 1, 1), new(2026, 12, 31));
        w.Evaluation(leaver, 90m, PerformanceEvaluationStatus.Calculated, period: year);
        w.Evaluation(stayer, 80m, PerformanceEvaluationStatus.Submitted, period: year);
        await w.Db.SaveChangesAsync();

        var board = await w.Evaluations.GetRankingBoardAsync(year.Id, w.Department.Id, null, w.Manager.Id);

        Assert.NotNull(board.StaffRows.Single(r => r.EmployeeId == leaver.Id).RankExclusionReason);
        Assert.True(board.IsSentToDirector);
        Assert.DoesNotContain(board.SendBlockers, b => b.Contains("RM-L", StringComparison.Ordinal));
    }

    [Fact]
    public async Task D01_AnEmployeeWhoHandedInTheirNoticeIsStillRanked()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 90m);
        rm.Status = EmployeeStatus.PendingResignation;

        Assert.Equal(1, (await w.RosterAsync())[rm.Id].Rank);
    }

    [Fact]
    public async Task D01_TerminatingAnEmployeeRecordsTheLastWorkingDay_AndTakingThemBackOpensANewInterval()
    {
        using var w = new World();
        var rm = w.Rm("RM1", 90m);
        w.Db.AddRange(
            new EmployeeDepartmentHistory { Id = Guid.NewGuid(), EmployeeId = rm.Id, DepartmentId = w.Department.Id, EffectiveFrom = new(2025, 1, 1), EffectiveTo = new(2026, 11, 1) },
            new EmployeeDepartmentHistory { Id = Guid.NewGuid(), EmployeeId = rm.Id, DepartmentId = Guid.NewGuid(), EffectiveFrom = new(2026, 11, 1) });
        await w.Db.SaveChangesAsync();
        var today = new DateOnly(2026, 10, 28);

        await EmployeeService.SyncEmploymentHistoryAsync(w.Db, rm, EmployeeStatus.Terminated, today, CancellationToken.None);
        rm.Status = EmployeeStatus.Terminated;
        await w.Db.SaveChangesAsync();
        Assert.Equal(new DateOnly(2026, 10, 29), Assert.Single(w.Db.EmployeeDepartmentHistories).EffectiveTo);

        await EmployeeService.SyncEmploymentHistoryAsync(w.Db, rm, EmployeeStatus.Active, today.AddDays(40), CancellationToken.None);
        await w.Db.SaveChangesAsync();
        Assert.Equal(today.AddDays(40), w.Db.EmployeeDepartmentHistories.Single(h => h.EffectiveTo == null).EffectiveFrom);
    }

    private static RankingSubjectInput Subject(
        Guid id, string code, decimal total, decimal? business = null, decimal? service = null, decimal? operations = null) =>
        new(id, code, "RM", total, BusinessScore: business, ServiceQualityScore: service, OperationsScore: operations);

    private static RankingPolicyDefinitionDto Policy(params RankingAutomationRuleDto[] rules) =>
        RankingRuleEngine.DefaultDefinition() with { Rules = rules };

    private static RankingAutomationRuleDto Rule(string name, RankingRuleActionDto action) =>
        new(name, name, true, false, new("AND", [], []), [action]);

    /// <summary>One department with a manager; every RM is scored on three groups weighing 70/20/10.</summary>
    // ----- D06: five employees, three blockers, then all published ---------------------------------------

    // TC-D06: A and B approved, C without a total, D approved then changed, E sent but not approved, F a leaver left out.
    // Publishing is refused as a whole with EVALUATION_STALE and changes nothing; once each blocker is cleared A to E
    // are published, F stays without a tier and does not block. (C lacks a target rather than a source: in one branch
    // the colleagues' rows would prove the source was loaded; MISSING_DATA covers both.)
    [Fact]
    public async Task D06_FiveEmployees_ThreeBlockers_NothingIsPublished_ThenAllAre()
    {
        using var w = new World();
        w.ManagerHoldsTheManagerPosition();
        var bm = w.AddBranch();
        var team2 = w.AddDepartment("D2");
        var team3 = w.AddDepartment("D3");
        var a = w.Rm("RM-A", 90m);
        var b = w.Rm("RM-B", 88m);
        var d = w.Rm("RM-D", 86m);
        var e = w.Rm("RM-E", 84m, department: team2);
        var f = w.Rm("RM-F", 70m, department: team2);
        var c = w.Rm("RM-C", 80m, department: team3);
        w.DropTarget(c, w.Compliance);
        w.Db.Add(new EmployeeDepartmentHistory
        {
            Id = Guid.NewGuid(),
            EmployeeId = f.Id,
            DepartmentId = team2.Id,
            EffectiveFrom = new(2025, 1, 1),
            EffectiveTo = new(2026, 10, 20),
        });
        f.Status = EmployeeStatus.Terminated;
        w.Evaluation(f, 70m, PerformanceEvaluationStatus.Submitted);
        w.Db.PerformanceEvaluations.Local.Single(pe => pe.EmployeeId == f.Id).DepartmentId = team2.Id;
        await w.CalculateAndSendAsync();
        await w.ApproveAsync();
        await w.CalculateAndSendAsync(team2);
        await w.CalculateAndSendAsync(team3);
        // The calculation stages nothing without a total, so C's evaluation is written as the form leaves it: no total.
        w.Evaluation(c, 0m, PerformanceEvaluationStatus.Calculated);
        var cEvaluation = w.Db.PerformanceEvaluations.Local.Single(pe => pe.EmployeeId == c.Id);
        (cEvaluation.TotalScore, cEvaluation.DepartmentId) = (null, team3.Id);
        w.AddActual(d, w.Business, 5m, null, new DateOnly(2026, 10, 12)); // D's source changes after the approval
        await w.Db.SaveChangesAsync();

        var blockers = (await w.Evaluations.GetBranchApprovalOverviewAsync(w.Period.Id, bm.Id)).Blockers!;
        Assert.Equal(
            [("RM-C", "MISSING_DATA"), ("RM-D", "STALE"), ("RM-E", "NOT_APPROVED")],
            blockers.Select(x => (x.EmployeeCode, x.Code)).OrderBy(x => x.EmployeeCode).ToList());

        var before = await w.Db.PerformanceEvaluations.AsNoTracking().OrderBy(pe => pe.EmployeeId)
            .Select(pe => new { pe.EmployeeId, pe.Status, pe.TotalScore, pe.FinalTier, pe.SnapshotJson }).ToListAsync();
        var refused = await Assert.ThrowsAsync<ConflictException>(() =>
            w.Evaluations.PublishPeriodResultsAsync(new G54.BLL.Dtos.Evaluation.PublishPeriodRequestDto(w.Period.Id), bm.Id));
        Assert.Equal(ErrorCodes.EvaluationStale, refused.ErrorCode);
        foreach (var code in (string[])["RM-C", "RM-D", "RM-E"])
        {
            Assert.Contains(code, refused.Message, StringComparison.Ordinal);
        }

        var after = await w.Db.PerformanceEvaluations.AsNoTracking().OrderBy(pe => pe.EmployeeId)
            .Select(pe => new { pe.EmployeeId, pe.Status, pe.TotalScore, pe.FinalTier, pe.SnapshotJson }).ToListAsync();
        Assert.Equal(before, after);
        Assert.DoesNotContain(after, pe => pe.SnapshotJson != null && pe.SnapshotJson.Contains("\"Kind\":\"PUBLISHED\"", StringComparison.Ordinal));

        w.AddResult(c, w.Compliance, 80m);
        await w.Evaluations.RejectDepartmentCalibrationAsync(
            w.Department.Id, new G54.BLL.Dtos.Evaluation.RejectCalibrationRequestDto(w.Period.Id, "Số liệu của RM-D đã đổi"), w.Manager.Id);
        await w.CalculateAndSendAsync();
        await w.ApproveAsync();
        await w.ApproveAsync(team2);
        await w.CalculateAndSendAsync(team3);
        await w.ApproveAsync(team3);

        var published = await w.Evaluations.PublishPeriodResultsAsync(new G54.BLL.Dtos.Evaluation.PublishPeriodRequestDto(w.Period.Id), bm.Id);

        Assert.Equal(5, published.TotalPublishedEvaluations);
        var stored = await w.Db.PerformanceEvaluations.AsNoTracking().ToDictionaryAsync(pe => pe.EmployeeId);
        Assert.All(new[] { a, b, c, d, e }, rm => Assert.Contains("\"Kind\":\"PUBLISHED\"", stored[rm.Id].SnapshotJson, StringComparison.Ordinal));
        Assert.Null(stored[f.Id].FinalTier);
        Assert.DoesNotContain("\"Kind\":\"PUBLISHED\"", stored[f.Id].SnapshotJson ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(PeriodStatus.Open, (await w.Db.EvaluationPeriods.AsNoTracking().SingleAsync(p => p.Id == w.Period.Id)).Status);
    }

    // M3 + review 5D item 2: a stale CALCULATED evaluation is restaged with the profile in force now and keeps
    // NumbersPublishedAt; a current one is left untouched.
    [Fact]
    public async Task M3_AStaleCalculatedEvaluation_IsRecalculatedWithTheCurrentProfile_AndACurrentOneIsUntouched()
    {
        using var w = new World();
        var stale = w.Rm("RM-S", 80m);
        var current = w.Rm("RM-C", 90m);
        await w.Db.SaveChangesAsync();
        await w.Evaluations.BulkCalculateDepartmentAsync(new G54.BLL.Dtos.Evaluation.BulkCalculateRankingBoardRequestDto(w.Department.Id, w.Period.Id), w.Manager.Id);
        var published = new DateTimeOffset(2026, 10, 27, 3, 0, 0, TimeSpan.Zero);
        var staleEvaluation = await w.Db.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == stale.Id);
        var oldScore = staleEvaluation.TotalScore;
        staleEvaluation.NumbersPublishedAt = published;
        staleEvaluation.EvaluationProfileId = Guid.NewGuid(); // scored earlier with a profile no longer in force
        w.DropActuals(stale, w.Business);
        w.AddActual(stale, w.Business, 40m, null, new DateOnly(2026, 10, 12));
        await w.Db.SaveChangesAsync();
        var untouched = await w.Db.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.EmployeeId == current.Id);

        await w.Evaluations.BulkCalculateDepartmentAsync(new G54.BLL.Dtos.Evaluation.BulkCalculateRankingBoardRequestDto(w.Department.Id, w.Period.Id), w.Manager.Id);

        var restaged = await w.Db.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.EmployeeId == stale.Id);
        Assert.Equal(PerformanceEvaluationStatus.Calculated, restaged.Status);
        Assert.NotEqual(oldScore, restaged.TotalScore);
        Assert.Equal(w.ProfileId, restaged.EvaluationProfileId);
        Assert.Equal(published, restaged.NumbersPublishedAt);
        var after = await w.Db.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.EmployeeId == current.Id);
        Assert.Equal((untouched.UpdatedAt, untouched.SnapshotJson, untouched.TotalScore), (after.UpdatedAt, after.SnapshotJson, after.TotalScore));
    }

    // Review 5D item 2: only the profile changed, so the fingerprint taken with the new profile restages the evaluation.
    [Fact]
    public async Task BulkCalculate_AnEvaluationOfAnOldProfile_TakesTheCurrentProfile()
    {
        using var w = new World();
        var rm = w.Rm("RM-P", 80m);
        await w.Db.SaveChangesAsync();
        await w.Evaluations.BulkCalculateDepartmentAsync(new G54.BLL.Dtos.Evaluation.BulkCalculateRankingBoardRequestDto(w.Department.Id, w.Period.Id), w.Manager.Id);
        (await w.Db.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == rm.Id)).EvaluationProfileId = Guid.NewGuid();
        await w.Db.SaveChangesAsync();

        await w.Evaluations.BulkCalculateDepartmentAsync(new G54.BLL.Dtos.Evaluation.BulkCalculateRankingBoardRequestDto(w.Department.Id, w.Period.Id), w.Manager.Id);

        Assert.Equal(w.ProfileId, (await w.Db.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.EmployeeId == rm.Id)).EvaluationProfileId);
    }

    // Review 5D item 5: a profiled employee without an evaluation is NOT_EVALUATED, and the message names the missing KPI.
    [Fact]
    public async Task NotEvaluated_WithAProfileAndAMissingTarget_NamesTheMissingKpi()
    {
        using var w = new World();
        var rm = w.Rm("RM-N", 80m);
        w.DropTarget(rm, w.ServiceKpi);
        await w.Db.SaveChangesAsync();

        var blocker = Assert.Single((await w.Evaluations.GetBranchApprovalOverviewAsync(w.Period.Id, w.Manager.Id)).Blockers!,
            b => b.EmployeeId == rm.Id);

        Assert.Equal("NOT_EVALUATED", blocker.Code);
        Assert.StartsWith("Chưa có đánh giá trong kỳ", blocker.Message, StringComparison.Ordinal);
        Assert.Contains(w.ServiceKpi.Name, blocker.Message, StringComparison.Ordinal);
        Assert.False(await w.Db.PerformanceEvaluations.AnyAsync(pe => pe.EmployeeId == rm.Id));
    }

    // ----- X03: a missing or partial source holds approval and publication -----------------------------

    // TC-X03: an empty source counts as 0 only when the department shows it was loaded. Missing or partly loaded, the total
    // stays null, approval and publication are refused with 409 PERFORMANCE_EVALUATION_INVALID_STATE and nothing changes.
    [Theory]
    [InlineData("loaded-empty")]
    [InlineData("missing-import")]
    [InlineData("missing-rows")]
    public async Task X03_AMissingOrPartialSource_BlocksApprovalAndPublishing(string source)
    {
        using var w = new World();
        w.ManagerHoldsTheManagerPosition();
        var rm = w.Rm("RM-X", 90m);
        w.DropActuals(rm, w.ServiceKpi);
        if (source == "loaded-empty")
        {
            w.Rm("RM-Y", 80m); // a colleague's row shows the department's service source was loaded
        }
        else
        {
            w.ServiceKpi.AggregationType = KpiAggregationType.Ratio;
            w.ServiceKpi.Unit = "%";
            if (source == "missing-rows")
            {
                w.AddActual(rm, w.ServiceKpi, 45m, 100m, new DateOnly(2026, 10, 10));
                w.AddActual(rm, w.ServiceKpi, 0m, null, new DateOnly(2026, 10, 20)); // its denominator never arrived
            }
        }

        await w.CalculateAndSendAsync();
        if (source != "loaded-empty")
        {
            // The calculation stages no evaluation without a total; the gate under test is the approval's, not the send's.
            w.Evaluation(rm, 0m, PerformanceEvaluationStatus.Submitted);
            w.Db.PerformanceEvaluations.Local.Single(pe => pe.EmployeeId == rm.Id).TotalScore = null;
            await w.Db.SaveChangesAsync();
        }

        var evaluation = await w.Db.PerformanceEvaluations.SingleAsync(pe => pe.EmployeeId == rm.Id);

        if (source == "loaded-empty")
        {
            Assert.NotNull(evaluation.TotalScore);
            await w.ApproveAsync();
            Assert.Equal(2, (await w.Evaluations.PublishPeriodResultsAsync(new G54.BLL.Dtos.Evaluation.PublishPeriodRequestDto(w.Period.Id), w.Manager.Id)).TotalPublishedEvaluations);
            var published = await w.Db.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.EmployeeId == rm.Id);
            Assert.Contains("\"Kind\":\"PUBLISHED\"", published.SnapshotJson, StringComparison.Ordinal);
            return;
        }

        var before = await w.Db.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        var blocker = Assert.Single((await w.Evaluations.GetBranchApprovalOverviewAsync(w.Period.Id, w.Manager.Id)).Blockers!,
            b => b.EmployeeId == rm.Id);
        Assert.Equal("MISSING_DATA", blocker.Code);
        Assert.Contains(w.ServiceKpi.Name, blocker.Message, StringComparison.Ordinal);
        var approve = await Assert.ThrowsAsync<ConflictException>(() => w.ApproveAsync());
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, approve.ErrorCode);
        var publish = await Assert.ThrowsAsync<ConflictException>(() =>
            w.Evaluations.PublishPeriodResultsAsync(new G54.BLL.Dtos.Evaluation.PublishPeriodRequestDto(w.Period.Id), w.Manager.Id));
        Assert.Equal(ErrorCodes.PerformanceEvaluationInvalidState, publish.ErrorCode);
        var after = await w.Db.PerformanceEvaluations.AsNoTracking().SingleAsync(pe => pe.Id == evaluation.Id);
        Assert.Equal((before.Status, before.TotalScore, before.FinalTier, before.SnapshotJson), (after.Status, after.TotalScore, after.FinalTier, after.SnapshotJson));
        Assert.Null(after.FinalTier);

        if (source == "missing-rows")
        {
            var form = await w.Evaluations.GetEvaluationFormAsync(rm.Id, w.Period.Id, w.ManagerAccount.Id);
            var service = form.CriteriaGroups.SelectMany(g => g.KpiItems).Single(k => k.KpiDefinitionId == w.ServiceKpi.Id);
            Assert.Equal("PARTIAL", service.ScoreStatus);
            Assert.NotNull(service.ComponentScore);
        }
    }

    private sealed class World : IDisposable
    {
        private readonly KpiDefinition _business;
        private readonly KpiDefinition _compliance;
        private readonly JobPosition _position = new() { Id = Guid.NewGuid(), Code = "RM", Title = "RM", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
        private readonly EvaluationProfile _profile;
        private readonly SystemParametersOptions _options;
        private int _order;

        public World(SystemParametersOptions? options = null, string downgradeCap = "B")
        {
            _options = options ?? new SystemParametersOptions();
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            DowngradeTestData.Seed(Db, downgradeCapTier: downgradeCap);
            Department = new Department { Id = Guid.NewGuid(), Code = "D", Name = "Phòng thử", LevelType = DepartmentLevelType.Department, Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Period = AddPeriod("2026-10", PeriodType.Month, new(2026, 10, 1), new(2026, 10, 31));
            _profile = new EvaluationProfile
            {
                Id = Guid.NewGuid(),
                JobPositionId = _position.Id,
                Code = "EP",
                Name = "EP",
                Version = 1,
                EffectiveFrom = new(2026, 1, 1),
                Status = EvaluationProfileStatus.Active,
                ApprovedAt = new DateTimeOffset(2025, 12, 20, 2, 0, 0, TimeSpan.Zero),
                UpdatedAt = Now,
            };
            var managerPosition = new JobPosition { Id = Guid.NewGuid(), Code = "DM", Title = "DM", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Manager = Person("DM1", managerPosition);
            ManagerAccount = new Account { Id = Guid.NewGuid(), EmployeeId = Manager.Id, Username = "dm1", PasswordHash = "x", LastSyncAt = Now, UpdatedAt = Now };
            Db.AddRange(Department, _position, managerPosition, _profile, ManagerAccount);
            _business = Group("KD", 70m);
            ServiceKpi = Group("CLDV", 20m);
            _compliance = Group("TT", 10m);
            var permissions = new FakePermissionService(
                null,
                new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ"),
                new UserPermissionDto("evaluation", "calibrate", "All", "EVALUATION_CALIBRATE"),
                new UserPermissionDto("evaluation", "finalize", "All", "EVALUATION_FINALIZE"));
            Evaluations = new EvaluationService(
                Db,
                NullLogger<EvaluationService>.Instance,
                permissions,
                new PerformanceScoreCalculator(Db, new PerformanceScoreFormula(), Options.Create(_options)),
                new RecordingNotifier(),
                new FixedTime(Now),
                Options.Create(_options));
            Risks = new RiskEventService(Db, NullLogger<RiskEventService>.Instance, new FixedTime(Now));
        }

        public AppDbContext Db { get; }
        public Department Department { get; }
        public EvaluationPeriod Period { get; }
        public Employee Manager { get; }
        public Account ManagerAccount { get; }
        public KpiDefinition ServiceKpi { get; }
        public EvaluationService Evaluations { get; }
        public RiskEventService Risks { get; }

        public PerformanceDashboardService Dashboards(SystemParametersOptions? options = null) => new(
            Db,
            new FakePermissionService(null, new UserPermissionDto("evaluation", "read", "All", "EVALUATION_READ")),
            new FixedTime(Now),
            Options.Create(options ?? _options));

        public EvaluationPeriod AddPeriod(string code, PeriodType type, DateOnly start, DateOnly end)
        {
            var period = new EvaluationPeriod { Id = Guid.NewGuid(), Code = code, Name = code, PeriodType = type, StartDate = start, EndDate = end, Status = PeriodStatus.Open, UpdatedAt = Now };
            Db.Add(period);
            return period;
        }

        /// <summary>An RM whose business and compliance groups reach <paramref name="score"/>, and the service group too unless given.</summary>
        public Employee Rm(string code, decimal score, decimal? service = null, Department? department = null)
        {
            var rm = Person(code, _position, department);
            Result(rm, _business, score);
            Result(rm, ServiceKpi, service ?? score);
            Result(rm, _compliance, score);
            return rm;
        }

        public RiskEvent Risk(
            Employee employee,
            RiskEventStatus status,
            decimal? points,
            RiskEventSeverity severity = RiskEventSeverity.Medium,
            DateTimeOffset? occurredAt = null)
        {
            var risk = new RiskEvent
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                RecordedBy = Manager.Id,
                Code = $"R{++_order}",
                EventType = "QA",
                Description = "risk",
                OccurredAt = occurredAt ?? new DateTimeOffset(2026, 10, 14, 2, 0, 0, TimeSpan.Zero),
                PenaltyPoints = points,
                Severity = severity,
                Status = status,
                UpdatedAt = Now,
            };
            Db.Add(risk);
            return risk;
        }

        public void Evaluation(
            Employee employee, decimal score, PerformanceEvaluationStatus status, string? calibrated = null, string? final = null, EvaluationPeriod? period = null) =>
            Db.Add(new PerformanceEvaluation
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                EvaluationPeriodId = (period ?? Period).Id,
                EvaluationProfileId = _profile.Id,
                DepartmentId = Department.Id,
                TotalScore = score,
                Status = status,
                FinalTier = final,
                Comment = calibrated is null ? null : $"<!-- CALIBRATION_JSON: {{\"calibratedTier\":\"{calibrated}\",\"coachingFlag\":false,\"reason\":\"có căn cứ\"}} -->",
                UpdatedAt = Now,
            });

        public async Task<Dictionary<Guid, G54.BLL.Dtos.Evaluation.CalibrationEmployeeRowDto>> RosterAsync(EvaluationPeriod? period = null)
        {
            await Db.SaveChangesAsync();
            var overview = await Evaluations.GetDepartmentCalibrationAsync((period ?? Period).Id, Department.Id, null, Manager.Id);
            return overview.RankedRoster.ToDictionary(r => r.EmployeeId);
        }

        public async Task<decimal[]> PenaltiesAsync(Employee employee, params EvaluationPeriod[] periods)
        {
            var penalties = new List<decimal>();
            foreach (var period in periods)
            {
                penalties.Add((await RosterAsync(period))[employee.Id].RiskPenalty!.Value);
            }

            return [.. penalties];
        }

        /// <summary>The manager holds a manager position, so the board treats them as the department manager the BM ranks.</summary>
        public void ManagerHoldsTheManagerPosition() =>
            Db.JobPositions.Local.Single(p => p.Id == Manager.JobPositionId).Code = G54.BLL.Common.Constants.JobPositionCodes.SalesManager;

        public KpiDefinition Business => _business;

        public Guid ProfileId => _profile.Id;

        public KpiDefinition Compliance => _compliance;

        private Department? _branch;

        /// <summary>Puts the department under a branch and returns the account of its branch manager.</summary>
        public Account AddBranch()
        {
            _branch = new Department { Id = Guid.NewGuid(), Code = "CN", Name = "Chi nhánh thử", LevelType = DepartmentLevelType.Branch, Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Department.ParentDepartmentId = _branch.Id;
            var position = new JobPosition { Id = Guid.NewGuid(), Code = G54.BLL.Common.Constants.JobPositionCodes.BranchManager, Title = "GĐCN", Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Db.AddRange(_branch, position);
            var bm = Person("BM1", position, _branch);
            var account = new Account { Id = Guid.NewGuid(), EmployeeId = bm.Id, Username = "bm1", PasswordHash = "x", LastSyncAt = Now, UpdatedAt = Now };
            Db.Add(account);
            return account;
        }

        public Department AddDepartment(string code)
        {
            var department = new Department { Id = Guid.NewGuid(), Code = code, Name = $"Phòng {code}", LevelType = DepartmentLevelType.Department, ParentDepartmentId = _branch?.Id, Status = RecordStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Db.Add(department);
            return department;
        }

        public void DropTarget(Employee employee, KpiDefinition kpi)
        {
            DropActuals(employee, kpi);
            Db.TargetAssignments.Local.Where(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == kpi.Id).ToList().ForEach(t => Db.Remove(t));
        }

        public void AddResult(Employee employee, KpiDefinition kpi, decimal score) => Result(employee, kpi, score);

        public void DropActuals(Employee employee, KpiDefinition kpi)
        {
            var targets = Db.TargetAssignments.Local.Where(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == kpi.Id).Select(t => t.Id).ToHashSet();
            Db.ActualProgresses.Local.Where(a => targets.Contains(a.TargetAssignmentId)).ToList().ForEach(a => Db.Remove(a));
        }

        public void AddActual(Employee employee, KpiDefinition kpi, decimal value, decimal? denominator, DateOnly day)
        {
            var target = Db.TargetAssignments.Local.Single(t => t.EmployeeId == employee.Id && t.KpiDefinitionId == kpi.Id);
            Db.Add(new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = target.Id, ProgressDate = day, Value = value, Denominator = denominator, Status = ActualProgressStatus.Valid, UpdatedAt = Now });
        }

        /// <summary>Calculates the department through the service and sends the board with the system tiers.</summary>
        public async Task CalculateAndSendAsync(Department? department = null)
        {
            await Db.SaveChangesAsync();
            var dept = department ?? Department;
            await Evaluations.BulkCalculateDepartmentAsync(new G54.BLL.Dtos.Evaluation.BulkCalculateRankingBoardRequestDto(dept.Id, Period.Id), Manager.Id);
            var board = await Evaluations.GetRankingBoardAsync(Period.Id, dept.Id, null, Manager.Id);
            var tiers = board.StaffRows.Where(r => r.SystemTier is not null)
                .Select(r => new G54.BLL.Dtos.Evaluation.RankingBoardAdjustmentItemDto(r.EmployeeId, r.SystemTier!, null)).ToList();
            try
            {
                await Evaluations.SendRankingBoardToDirectorAsync(new G54.BLL.Dtos.Evaluation.SaveRankingBoardRequestDto(dept.Id, Period.Id, tiers, "Phòng thử có nhiều người đạt hạng A"), Manager.Id);
            }
            catch (BusinessRuleException)
            {
                // A board with a missing total cannot be sent; the callers check the approval's own gate.
            }
        }

        public Task<G54.BLL.Dtos.Evaluation.DepartmentApprovalResultDto> ApproveAsync(Department? department = null) => Evaluations.ApproveDepartmentCalibrationAsync(
            (department ?? Department).Id, new G54.BLL.Dtos.Evaluation.ApproveDepartmentRankingRequestDto(Period.Id, null), Manager.Id);

        public void Dispose() => Db.Dispose();

        private Employee Person(string code, JobPosition position, Department? department = null)
        {
            var employee = new Employee { Id = Guid.NewGuid(), EmployeeCode = code, FullName = code, Email = $"{code}@bpms.test", DepartmentId = (department ?? Department).Id, JobPositionId = position.Id, Status = EmployeeStatus.Active, LastSyncAt = Now, UpdatedAt = Now };
            Db.Add(employee);
            return employee;
        }

        private KpiDefinition Group(string code, decimal weight)
        {
            var catalog = new KpiGroup { Id = Guid.NewGuid(), Code = code, Name = code, Status = KpiStatus.Active, UpdatedAt = Now };
            var kpi = new KpiDefinition { Id = Guid.NewGuid(), KpiGroupId = catalog.Id, KpiGroup = catalog, Code = $"K-{code}", Name = $"K-{code}", Unit = "đơn vị", AggregationType = KpiAggregationType.Sum, Direction = KpiDirection.HigherBetter, Status = KpiStatus.Active, UpdatedAt = Now };
            var group = new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = _profile.Id, Name = code, WeightPercent = weight, DisplayOrder = ++_order, UpdatedAt = Now };
            Db.AddRange(catalog, kpi, group, new EvaluationProfileItem { Id = Guid.NewGuid(), EvaluationProfileId = _profile.Id, ParentItemId = group.Id, KpiDefinitionId = kpi.Id, KpiDefinition = kpi, WeightPercent = 100m, DisplayOrder = ++_order, UpdatedAt = Now });
            return kpi;
        }

        private void Result(Employee employee, KpiDefinition kpi, decimal score)
        {
            var target = new TargetAssignment { Id = Guid.NewGuid(), KpiDefinitionId = kpi.Id, EmployeeId = employee.Id, EvaluationPeriodId = Period.Id, Version = 1, TargetValue = 100m, EffectiveFrom = Period.StartDate, Status = TargetAssignmentStatus.Active, CreatedAt = Now, UpdatedAt = Now };
            Db.AddRange(target, new ActualProgress { Id = Guid.NewGuid(), TargetAssignmentId = target.Id, ProgressDate = new(2026, 10, 10), Value = score, Status = ActualProgressStatus.Valid, UpdatedAt = Now });
        }
    }

    private sealed class FixedTime(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
