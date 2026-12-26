namespace G54.BLL.Dtos.UnitDashboard;

/// <summary>The dashboard of one department or branch over a month, quarter, half year or year. Contract: docs/api/UNIT_DASHBOARD_CONTRACT.md.</summary>
/// <param name="PriorityKpiIds">Every KPI that needs attention, in priority order; the screen shows the first five.</param>
/// <param name="WeightReference">The profile whose weights the unit borrows; null when none is configured for the period.</param>
/// <param name="ImportedFile">The latest Core Banking file with rows of the unit; null when there is none.</param>
public sealed record UnitDashboardDto(
    UnitDashboardUnitDto Unit,
    UnitDashboardPeriodDto Period,
    IReadOnlyList<UnitDashboardPeriodDto> AvailablePeriods,
    DateOnly SystemDate,
    DateOnly? ClosedThrough,
    int WorkingDays,
    int ClosedWorkingDays,
    int RemainingWorkingDays,
    decimal? ExpectedRate,
    IReadOnlyList<UnitDashboardSourceDto> Sources,
    UnitDashboardOverviewDto Overview,
    IReadOnlyList<UnitDashboardKpiDto> Kpis,
    IReadOnlyList<Guid> PriorityKpiIds,
    UnitDashboardWeightReferenceDto? WeightReference,
    IReadOnlyList<UnitDashboardChildDto> Children,
    UnitDashboardImportedFileDto? ImportedFile);

/// <param name="SalesStaffCount">Active sales officers of the unit today.</param>
public sealed record UnitDashboardUnitDto(Guid Id, string Code, string Name, string Level, string? BranchName, int SalesStaffCount);

/// <param name="PeriodId">Null for a half year that is only the sum of its two quarters.</param>
/// <param name="IsFinal">The period is locked or closed.</param>
public sealed record UnitDashboardPeriodDto(
    Guid? PeriodId, string Code, string Name, string Type, DateOnly StartDate, DateOnly EndDate, bool IsFinal, bool IsEnded);

/// <param name="Source">CORE_BANKING or SERVICE_RATING.</param>
/// <param name="CompleteThrough">The day every unit below is confirmed complete through; null when one of them has no confirmation.</param>
/// <param name="RequiredThrough">The last working day the source must cover for the viewed period.</param>
/// <param name="LateUnits">The units below that are not covered through <paramref name="RequiredThrough"/>.</param>
public sealed record UnitDashboardSourceDto(
    string Source, DateOnly? CompleteThrough, DateOnly RequiredThrough, IReadOnlyList<UnitDashboardLateUnitDto> LateUnits);

public sealed record UnitDashboardLateUnitDto(Guid UnitId, string Name, DateOnly? CompleteThrough);

/// <summary>Counts before any filter of the screen. `AtRiskKpiCount` counts the NOT_MET KPIs once the period is over.</summary>
/// <param name="EvaluatedKpiCount">KPIs with a conclusion: the denominator of the risk card.</param>
/// <param name="ChildrenNeedingSupport">Children with at least one KPI at risk (or not met).</param>
/// <param name="ResultsToHandle">Results of the period that are in review, not matched or returned, apart from the file rows.</param>
public sealed record UnitDashboardOverviewDto(
    int KpiCount, int EvaluatedKpiCount, int MetKpiCount, int OnTrackKpiCount, int SlowKpiCount, int AtRiskKpiCount,
    int NoDataKpiCount, int NoTargetKpiCount, int UnclassifiedKpiCount, int NotStartedKpiCount,
    int ChildCount, int ChildrenNeedingSupport, int ResultsToHandle);

public sealed record UnitDashboardWeightReferenceDto(string ProfileCode, int ProfileVersion, string Basis);

/// <summary>
/// `Actual`, `AchievementRate` and `Gap` are the latest total, today included. Everything about pace is taken at the last closed
/// day, as on the sales dashboard.
/// </summary>
/// <param name="Source">CORE_BANKING, SERVICE_RATING, INTERNAL, BALANCE or UNPROVEN.</param>
/// <param name="Weight">Weight in the whole reference profile, percent; null when the profile does not hold the KPI.</param>
/// <param name="IsFocus">Null when the period does not say which KPIs are in focus.</param>
/// <param name="AllocatedTarget">Sum of the children's own targets; volumes and balances only.</param>
/// <param name="UnallocatedTarget">Target minus `AllocatedTarget`; negative when more was handed out than received.</param>
/// <param name="UnassignedActual">The part of `Actual` recorded on the unit and not on a person.</param>
/// <param name="UnattributedCount">Readings left out because the person's department on that day is unknown.</param>
public sealed record UnitDashboardKpiDto(
    Guid KpiId, string Code, string Name, string Unit, string AggregationType, string Direction, string Source,
    decimal? Target, decimal? Actual, decimal? AchievementRate, decimal? Gap,
    decimal? ClosedActual, decimal? Expected, decimal? AdherenceRate, decimal? PaceGap,
    string Status, string? StatusReason, DateOnly? SourceCompleteThrough,
    decimal? SampleCount, bool IsLowSample,
    decimal? RequiredDailyPace, decimal? CurrentDailyPace, decimal? PaceIncreaseRate, UnitDashboardForecastDto Forecast,
    decimal? Weight, bool? IsFocus, decimal? PriorityScore, IReadOnlyList<string> PriorityMissing,
    int PendingCount, decimal? AllocatedTarget, decimal? UnallocatedTarget, decimal? UnassignedActual, int UnattributedCount);

/// <summary>`Reason` is set, and the values are null, when there is no forecast.</summary>
public sealed record UnitDashboardForecastDto(decimal? Value, decimal? Rate, decimal? Shortfall, bool IsHigh, string? Reason);

/// <summary>A sales officer of the department, or a department of the branch. The ones that need support most come first.</summary>
/// <param name="Type">EMPLOYEE or UNIT.</param>
/// <param name="UnitName">The person's team or department; null for a unit.</param>
/// <param name="TopKpiId">The child's first priority KPI.</param>
/// <param name="Cells">One cell per KPI of the unit, in the same order; a KPI the child was not given has NO_TARGET.</param>
public sealed record UnitDashboardChildDto(
    Guid Id, string Type, string Code, string Name, string? UnitName, int EvaluatedKpiCount, int AtRiskKpiCount, int SlowKpiCount,
    Guid? TopKpiId, IReadOnlyList<UnitDashboardCellDto> Cells);

public sealed record UnitDashboardCellDto(
    Guid KpiId, decimal? Target, decimal? Actual, decimal? AchievementRate, decimal? Gap, decimal? ClosedActual, decimal? Expected,
    decimal? AdherenceRate, decimal? GapRatio, string Status, string? StatusReason);

/// <summary>File rows of the unit's people only; a row is counted once and never mixed with the business results.</summary>
/// <param name="UnreconciledRows">No result claims the code yet, or the claim is still in review.</param>
/// <param name="MatchRate">Matched over matched plus not matched, percent; null before anything is reconciled.</param>
public sealed record UnitDashboardImportedFileDto(
    Guid BatchId, string FileName, DateTimeOffset ImportedAt, DateOnly? CompleteThrough,
    int Rows, int MatchedRows, int NotMatchedRows, int UnreconciledRows, decimal? MatchRate);

/// <summary>Six months of the business rate, ending with the running month (or the last month of an ended period).</summary>
/// <param name="ClosedBusinessRate">Rate of the last month up to the last closed day, the only one compared with `ExpectedRate`.</param>
/// <param name="Parts">How the rate of the last month is made.</param>
public sealed record UnitDashboardTrendDto(
    IReadOnlyList<UnitDashboardTrendPointDto> Points, decimal? ClosedBusinessRate, decimal? ExpectedRate,
    IReadOnlyList<UnitDashboardRatePartDto> Parts);

/// <param name="HasProfileWeights">False when no reference profile covers the month, so the KPIs weigh the same.</param>
public sealed record UnitDashboardTrendPointDto(
    Guid PeriodId, string Code, DateOnly StartDate, decimal? BusinessRate, bool IsCurrent, bool IsFinal, bool HasProfileWeights);

/// <param name="ExcludedReason">NOT_VOLUME, NO_TARGET or NO_DATA; null when the KPI counts.</param>
/// <param name="Contribution">`AchievementRate` times `WeightShare`; the parts add up to the rate.</param>
public sealed record UnitDashboardRatePartDto(
    Guid KpiId, string Code, string Name, decimal? Target, decimal? Actual, decimal? AchievementRate, decimal? WeightShare,
    decimal? Contribution, string? ExcludedReason);

public sealed record UnitDashboardExportDto(byte[] Content, string FileName);
