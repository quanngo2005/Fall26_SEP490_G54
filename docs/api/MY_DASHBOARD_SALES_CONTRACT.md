# My Dashboard — Sales Officer Contract (SCR-PRF-01)

Status: **IMPLEMENTED** (2026-12-17; pace, status, forecast and priority rules replaced by Phase 6, 2026-12-23). Screen source: team mockup `D:/code/Mockup/design/screens/dashboard-tac-nhan/prf-01-sales-officer.html`.

Served by `MyDashboardController` (`/my-dashboard`), logic in `MyDashboardService` (new partial file
`MyDashboardService.Sales.cs`). Read-only. Follows `API_CONVENTIONS.md`: `ApiResponse<T>`, camelCase, enums as
UPPER_SNAKE strings, dates `YYYY-MM-DD`, timestamps ISO 8601, decimals rounded to 2 places away from zero, `null`
means "no data" (never `0`).

## Authorization

- `[Authorize]`, no `[HasPermission]`: self-scoped like `/my-dashboard/progress-card`. Listed in `$intentionallyOpen`
  of `scripts/codereview-backend.ps1` with the guarantee "caller's own employee only, resolved from JWT `sub`".
- Caller resolved from JWT `sub` → active, unlocked account → active employee. Otherwise `403 FORBIDDEN`.
- Caller's job position must be `SALES`. Any other position → `403 FORBIDDEN` (the frontend then keeps the welcome
  card). Nothing in the request selects another employee.

## Endpoints

| Method | Route | Description |
| --- | --- | --- |
| `GET` | `/my-dashboard/sales` | Whole dashboard for the caller (one request) |
| `GET` | `/my-dashboard/sales/kpis/{kpiId}` | KPI drawer: outstanding results or service-rating feedback for one KPI |
| `GET` | `/my-dashboard/sales/export` | Personal report (`.xlsx`) built from the same data as `/my-dashboard/sales` (SO07) |

`/export` takes the same optional `periodId` and returns the same errors (401 / 403 / 400 / 404 as an `ApiResponse`
envelope). On success it returns the file `dashboard-ca-nhan-{periodCode}.xlsx` with sheets `Thang`, `Tuan`, `Ngay`
(one row per KPI of that scope: code, name, unit, direction, target, actual, achievement %, gap to the threshold, required daily pace,
sample count, status, partial flag, pending and returned counts / values) and `Xu huong` (6 months, empty months
labelled "Chưa có dữ liệu"). Row 2 names the caller, department, period, data dates and export time. Only the
caller's data is ever written; extra query parameters such as `employeeId` are ignored.

Both take optional query `periodId` (uuid). It must be a `MONTH` period, otherwise `400 VALIDATION_ERROR`; unknown →
`404 NOT_FOUND`. Without it: the `MONTH` period containing today, else the latest `MONTH` period that ended.
No `MONTH` period at all → `404 NOT_FOUND`.

## Shared definitions

- **Today** = the business date (`TimeProvider.GetBusinessToday()`, Asia/Ho_Chi_Minh). Working days come from `IWorkingDayCalendar`
  (`GetWorkingDaysAsync(null, start, end)`): Monday to Friday, minus the holidays and plus the make-up days of
  `backend/src/G54.Api/working-calendar.json` (P6Z-01). A year without any declared holiday is not configured, so it has no
  working day (`NO_CALENDAR`) rather than a guessed calendar.
- **Scopes**: `MONTH` = the period; `DAY` = the anchor = the latest working day of the month that is `<= today`
  (the month's first day when none); `WEEK` = Monday–Sunday week containing the anchor, clipped to the month.
- **KPI rows** = the caller's `TargetAssignment` rows with `Status = ACTIVE`, `EmployeeId = caller` and
  `EvaluationPeriodId = month`. If none exist and the month has a parent `QUARTER`, prorate the quarter targets by
  working-day ratio for `SUM` KPIs; the other KPIs keep the quarter value (Phase 6).
- **Target per scope**: `MONTH` = target. `WEEK`/`DAY` = reference only: `target × workingDays(scope) /
  workingDays(month)` for `SUM` KPIs; for `AVG`/`RATIO`/`BALANCE` the month target is used unchanged.
- **Actual per scope**: every `ActualProgress` with `Status = VALID` of the caller for the KPI (any of the caller's
  assignments, month or quarter, as in `CalculateRateForPeriodAsync`) whose `ProgressDate` is inside the scope dates. `SUM`/`BALANCE`: sum of
  `Value`. `AVG`: `sum(Value) / sum(Denominator)` when denominators exist, else average of `Value`. `RATIO`:
  `PerformanceScoreFormula.ResolveActual` (× 100 only when the unit is `%`). No rows → `null`.
- **achievementRate** = `actual / target × 100` (uncapped) for volume KPIs only (`SUM` `HIGHER_BETTER`). `null` for every
  other KPI (quality, ratio, lower-is-better, `ON_TARGET`): those are read as the value against the threshold
  (`≥ target` / `≤ target`), because a time-based expectation does not apply to them (17/12/2026). Also `null` when
  `actual` is `null` or the target is `<= 0`.
- **Closed cutoff** (Phase 6, P6D-04): only finished working days count, so today is still a remaining day.
  `elapsedWorkingDays` = working days `< today`, `remainingWorkingDays` = the others, `closedThrough` = the last closed day of the
  scope (`null` when none). `actual`, `achievementRate` and `gap` are the latest total, today included; everything about pace uses
  the closed cutoff and never the latest total.
- **expectedRate** (per scope) = `elapsedWorkingDays / totalWorkingDays × 100`. `null` when the scope has no working day. It is
  compared only with `overview.closedBusinessRate` (the business rate up to the last closed day), not with `businessRate`.
- **expected** (E, KPI unit; `null` when it does not apply or cannot be known):
  - `SUM` `HIGHER_BETTER`: `MONTH` = month target × closed days / working days; a target version that starts mid-month continues
    from the E reached before it, `E0 + (T1 − E0) × closed days of the new version / days left at the change`, and a target below
    `E0` applies at once (P6X-07). `WEEK`/`DAY` = reference target × closed share of the scope. A finished scope: the target.
  - `BALANCE`: `B0 + (B1 − B0) × closed share of the month`, `B0` = the target of the month right before, `B1` = this month's
    target. The same in the three scopes.
- **closedActual** = the Actual up to `closedThrough`; `0` for a `SUM` KPI whose only results are from today.
  **paceGap** = `closedActual − expected`. **adherenceRate** = `closedActual / expected × 100` for volume KPIs; for `BALANCE`
  `100 × [1 − (E − A) / D]` with `D = max(E − P, 0.25 × (T − P))`, `P` = the opening plan.
- **gap** (18/12/2026: every direction) = distance to the threshold in the KPI's unit, `0` once met:
  `HIGHER_BETTER` `max(0, target − actual)` (shortfall), `LOWER_BETTER` `max(0, actual − target)` (excess over the
  limit), `ON_TARGET` `|actual − target|`. For `%` KPIs this is in percentage points. `null` when `actual` is `null`
  or the target is invalid (`NO_TARGET`). The UI words it "Thiếu / Vượt / Lệch {value}" or "Đạt ngưỡng".
- **requiredDailyPace** = `(target − closedActual) / remainingWorkingDays`, volume KPIs only, while the scope runs, `gap > 0` and days
  remain; else `null`. It does not wait for the forecast conditions. **currentDailyPace** = `closedActual / elapsedWorkingDays`.
  **paceIncreaseRate** = `(required / current − 1) × 100`, `null` when the current pace is not positive.
- **forecast** (`MONTH` only, else `null`) = `{ value, rate, shortfall, isHigh, reason }`: `value = target × closedActual / expected`,
  `rate = closedActual / expected × 100`, `shortfall = max(target − value, 0)`, `isHigh` when `rate > 200` (warned, never capped).
  Needs a supported KPI, a running month, a target and E `> 0`, at least 5 closed days and `E / target >= 10 %`. Otherwise the
  values are `null` and `reason` is `NOT_SUPPORTED`, `PERIOD_NOT_RUNNING`, `NO_TARGET`, `NO_DATA`, `NO_PLAN`, `TOO_EARLY` or
  `NEGATIVE_COUNT`. Supported: NFI, FEE_CARD, INSURANCE, CASA, TERM_DEP, ACC_OPEN, NEW_CUST, CARD_DEBIT, CARD_CREDIT, EBANK_ACTIVE,
  INSURANCE_CNT, AUTO_SAVING, FX_FEE, QR, DIRECT_LOAN_DISB. Pending results are never part of it.
- **status** (UPPER_SNAKE; Phase 6, `KpiRiskClassifier`, compared before rounding, on `closedActual`), checked in this order:
  1. `NO_TARGET` (target `<= 0`, except a `0` target of a `LOWER_BETTER` KPI); `NOT_STARTED` (future scope); a withdrawn KPI
     (`INACTIVE` / `ARCHIVED`) in a scope that ends after its last period (`effectiveTo`), or in a running scope when it has
     none: `UNCLASSIFIED` / `OUT_OF_CATALOG`; `NO_DATA`.
  2. Finished scope: `MET` / `NOT_MET` by direction. The 95/85 marks no longer apply.
  3. `KPI_LOAN_DISB`: `UNCLASSIFIED` / `OUT_OF_CATALOG`.
  4. `SUM` `HIGHER_BETTER`: `MET` when the target is reached. A count (unit neither VND nor %) with target 1: closed share
     `< 50 %` `ON_TRACK`, `< 80 %` `SLOW`, else `AT_RISK`; a count with `0 < E < 1`: `ON_TRACK`. Otherwise `adherenceRate >= 95`
     `ON_TRACK`, `>= 85` `SLOW`, else `AT_RISK`.
  5. `BALANCE`: `MET` when the target is reached, else the same marks on its `adherenceRate`.
  6. `LOWER_BETTER` `SUM` with target 0: `ON_TRACK` at 0, `AT_RISK` from the first confirmed case.
  7. Quality KPIs with a margin `b`: target met `ON_TRACK`, missed by at most `b` `SLOW`, else `AT_RISK`. `KPI_TRAINING` (target 100 %, value = share
     of due duties done on time): no duty due `UNCLASSIFIED` / `NOT_DUE`, 100 % `ON_TRACK`, else `AT_RISK` even when made up later.
  8. Everything else: `UNCLASSIFIED`.
- **statusReason** of `UNCLASSIFIED`: `NO_CALENDAR`, `NO_CLOSED_DAY`, `NO_PLAN`, `NOTHING_DUE_YET`, `NO_OPENING_PLAN`, `NO_GROWTH_PLAN`,
  `NO_POLICY`, `OUT_OF_CATALOG`, `SOURCE_UNKNOWN`, `SOURCE_LATE`, `SOURCE_PARTIAL` (units: a person has no balance on the closing day), `NOT_DUE`; else `null`.
- **Source completeness** (P6D-05, P6Z-01; `KpiSourceMarks`). The source must cover the last closed working day of the viewed scope:

  | Source | KPIs | Proof | Without proof |
  | --- | --- | --- | --- |
  | Core Banking file, daily | the other volume, average and ratio KPIs | mark of a `TRANSACTION` batch for the unit or one above it | `SOURCE_UNKNOWN` (no mark) / `SOURCE_LATE` (mark too old) |
  | Service rating file, daily | `DataSource = SERVICE_RATING` | mark of a `SERVICE_RATING` batch, same rule | same |
  | BPMS event (work verified by QA, CIF credit) | `CreditedFromCifEvent` | recorded at the event | not needed |
  | Balance snapshot | `BALANCE` | the dated reading itself | `NO_DATA` |
  | Single readings with no feed | `KPI_LEAD_CONV`, `KPI_RISK_SEVERE`, `KPI_COMPLAINT`, `KPI_DOC_COMPLIANCE`, `KPI_TRAINING` | none exists in the model | no reading stays `NO_DATA`, never `0` |

  Without proof a status that more rows could change becomes `UNCLASSIFIED` with the reason; a reached volume target and a confirmed
  violation stay. With a late source, actual and E are compared at the marked day, so `adherenceRate` is kept but the Risk is not
  concluded, and forecast and required pace are `null`. With proof, a volume KPI without rows is a real `0`. A mark of unit A never
  serves unit B. `LOCKED` / `CLOSED` months are settled and are not questioned.
- **sourceCompleteThrough** (per KPI row): the confirmed day of its source; `null` when unknown or not an imported source.
- **isLowSample**: the closed observations are fewer than the mark of the KPI (and not 0). A label only.
- Marks are system parameters (group `DASHBOARD_SECURITY`, see `SYSTEM_PARAMETER_CONTRACT.md`), read on every request:
  `personalOnTrackPercent`, `personalSlowPercent`, the seven `riskMargin*` and the six `lowSample*`.
- **businessRate** = weighted average of `achievementRate` over `SUM` `HIGHER_BETTER` KPIs with a non-null rate, weights from the
  active `EvaluationProfile` of the caller's job position (`EvaluationProfileItem.WeightPercent` by KPI); KPIs missing a
  weight use `100 / number of qualifying KPIs`. `NO_AGGREGATION` KPIs use the latest dated actual. `null` when no KPI qualifies.
  No achievement cap is applied, and KPIs without data are left out rather than counted as 0 (**team to confirm** both).
- **businessRateParts** (18/12/2026, "Cách tính") = every KPI of the month in display order with `kpiId`, `name`,
  `weightShare` (its weight as a share of the counted KPIs, summing to 100), `achievementRate` and `excludedReason`
  (`null` when counted, else `NOT_VOLUME`, `NO_TARGET` or `NO_DATA`; share and rate are then `null`).
  `businessRate = Σ achievementRate × weightShare / 100`.
- **source**: `SERVICE_RATING` when `KpiDefinition.DataSource = SERVICE_RATING`, else `CORE_BANKING`. The Actual of a `SERVICE_RATING` `AVG`
  KPI is computed from the caller's `service_rating` rows; ledger rows of such a KPI are ignored.
- **Outstanding results** (month, always cumulative for the month): the caller's latest non-draft `ResultSubmission`
  per `Work` assigned to the caller, whose work maps to the KPI through `WorkType → WorkTypeKpi`, submitted inside the
  month, in one of these states:
  - `IN_REVIEW`: reconciliation `matchStatus = IN_REVIEW` (same aggregation as `GET /submissions/mine`) or the
    submission is `SUBMITTED`/`UNDER_REVIEW` with no final verification;
  - `NOT_MATCHED`: reconciliation `matchStatus = NOT_MATCHED`;
  - `REWORK`: latest `Verification.Decision` is `REJECTED` or `NEED_MORE_INFO` and no newer submission exists.
  `value` = `Work.TargetValue` (may be `null`).

## GET `/my-dashboard/sales`

```json
{
  "success": true,
  "status": 200,
  "data": {
    "employee": { "fullName": "Phạm Thu Trang", "departmentName": "Phòng Khách hàng cá nhân", "branchName": "Chi nhánh Hòa Lạc" },
    "period": { "id": "guid", "code": "2026-12", "name": "Tháng 12/2026", "startDate": "2026-12-01", "endDate": "2026-12-31" },
    "systemDate": "2026-12-16",
    "dataDate": "2026-12-15",
    "qualityDate": "2026-12-14",
    "overview": {
      "businessRate": 41.25,
      "isPartial": true,
      "expectedRate": 47.83,
      "kpiCount": 5,
      "atRiskKpiCount": 2,
      "slowKpiCount": 1,
      "overdueWorkCount": 2,
      "dueTodayWorkCount": 3,
      "actionRequiredCount": 4,
      "waitingCount": 6,
      "slaSummary": {
        "onTimeCompletedCount": 7, "overdueCount": 2, "inProgressCount": 3, "onTimeRatePercent": 77.78,
        "completedWithDeadlineCount": 9, "pendingCount": 1, "legacyExcludedCount": 0
      },
      "businessRateParts": [
        { "kpiId": "guid", "name": "Tiền gửi có kỳ hạn", "weightShare": 100.00, "achievementRate": 41.25, "excludedReason": null },
        { "kpiId": "guid", "name": "Điểm hài lòng", "weightShare": null, "achievementRate": null, "excludedReason": "NOT_VOLUME" }
      ],
      "evaluatedKpiCount": 16,
      "noDataKpiCount": 3,
      "noTargetKpiCount": 3,
      "priorityKpiIds": ["guid", "guid"],
      "closedBusinessRate": 39.80,
      "unclassifiedKpiCount": 0,
      "isPeriodEnded": false
    },
    "scopes": [
      {
        "scope": "MONTH",
        "startDate": "2026-12-01",
        "endDate": "2026-12-31",
        "totalWorkingDays": 23,
        "elapsedWorkingDays": 11,
        "remainingWorkingDays": 12,
        "expectedRate": 47.83,
        "closedThrough": "2026-12-15",
        "kpis": [
          {
            "kpiId": "guid",
            "code": "HDV",
            "name": "Huy động tiền gửi có kỳ hạn mới",
            "unit": "triệu đồng",
            "aggregationType": "SUM",
            "source": "CORE_BANKING",
            "weight": 30.00,
            "target": 3000.00,
            "actual": 1180.00,
            "achievementRate": 39.33,
            "gap": 1820.00,
            "requiredDailyPace": 151.67,
            "sampleCount": null,
            "direction": "HIGHER_BETTER",
            "status": "AT_RISK",
            "isPartial": false,
            "ratingDistribution": null,
            "pendingCount": 4,
            "pendingValue": 500.00,
            "returnedCount": 1,
            "returnedValue": 200.00,
            "closedActual": 1180.00,
            "expected": 1434.78,
            "adherenceRate": 82.24,
            "paceGap": -254.78,
            "statusReason": null,
            "isLowSample": false,
            "currentDailyPace": 107.27,
            "paceIncreaseRate": 41.38,
            "forecast": { "value": 2467.27, "rate": 82.24, "shortfall": 532.73, "isHigh": false, "reason": null },
            "priorityScore": 80.00,
            "priorityMissing": []
          }
        ]
      },
      { "scope": "WEEK", "...": "same shape" },
      { "scope": "DAY", "...": "same shape" }
    ],
    "todayWorks": [
      {
        "workId": "guid",
        "code": "W-2026-0123",
        "title": "Mở thẻ tín dụng",
        "customerCif": "1029384",
        "customerName": "Nguyễn Văn B",
        "kpiId": "guid",
        "kpiName": "Thẻ tín dụng phát hành mới",
        "targetValue": 1.00,
        "plannedEndDate": "2026-12-15",
        "timing": "OVERDUE"
      }
    ],
    "actionItems": [
      {
        "type": "NOT_MATCHED",
        "submissionId": "guid",
        "workId": "guid",
        "workCode": "W-2026-0101",
        "kpiName": "Huy động tiền gửi có kỳ hạn mới",
        "customerCif": "2201457",
        "reason": "Sai giá trị",
        "dueDate": null
      },
      {
        "type": "TARGET_CONFIRMATION",
        "submissionId": null,
        "workId": null,
        "workCode": null,
        "kpiName": null,
        "customerCif": null,
        "reason": "Xác nhận chỉ tiêu năm 2027",
        "dueDate": null,
        "year": 2027
      }
    ],
    "waiting": { "inReviewCount": 5, "openAppealCount": 1 },
    "trend": [
      { "periodId": "guid", "code": "2026-07", "startDate": "2026-07-01", "businessRate": 92.10, "isCurrent": false }
    ]
  },
  "traceId": "…"
}
```

Field rules:

- `employee.branchName`: name of the nearest ancestor-or-self department with `LevelType = BRANCH`, else `null`.
- `dataDate` / `qualityDate`: the day the Core Banking / service rating source is **confirmed complete** for the caller's unit
  (Phase 6, "Source completeness"); `null` when nobody confirmed it. No longer the latest transaction or rating date.
- **Partial data (C04)**: a source is complete for a scope when its date is `>= min(scope.endDate, systemDate − 1 day)`.
  Each KPI row has `isPartial = true` when its source date (`dataDate` for `CORE_BANKING`, `qualityDate` for
  `SERVICE_RATING`) is `null` or earlier than that. `overview.isPartial` is `true` when any `SUM` `HIGHER_BETTER` KPI
  row of the `MONTH` scope is partial. A closed period is settled and never partial. A missing day is never treated as `0`.
- `overview.slaSummary` = the on-time figures of the selected month by `WORK_LIFECYCLE_CONTRACT.md` §8; a waiting work is not in the rate.
- `overview` always uses the `MONTH` scope. `atRiskKpiCount` / `slowKpiCount` count `AT_RISK` / `SLOW` KPI rows (`atRiskKpiCount` counts `NOT_MET` once `isPeriodEnded`);
  `actionRequiredCount = actionItems.length`; `waitingCount = inReviewCount + openAppealCount`.
- PRF-01 decision of 18/12/2026 (BR-01, BR-02): `evaluatedKpiCount` counts the month KPIs whose status is `AT_RISK`,
  `SLOW`, `ON_TRACK`, `MET` or `NOT_MET` (partial KPIs included, a recorded 0 is evaluated); `unclassifiedKpiCount` counts
  `UNCLASSIFIED`; `noDataKpiCount` / `noTargetKpiCount`
  count `NO_DATA` / `NO_TARGET`. The risk card reads `atRiskKpiCount / evaluatedKpiCount` and shows
  "Chưa đủ dữ liệu đánh giá" when `evaluatedKpiCount = 0`. `kpiCount` stays the full month list (22).
- `period.isClosed` and `trend[].isClosed` (19/12/2026): `true` when a `LOCKED` or `CLOSED` evaluation period (month,
  quarter, half-year or year) contains the whole month, the same rule as `PeriodLockGuard`; an `IN_REVIEW` or `OPEN`
  month is not closed. The screen names the scope "Kỳ đánh giá tháng" and shows the closing state apart from it ("Đã
  chốt kỳ" / "Chưa chốt kỳ · số liệu còn thay đổi") in the title, the table note, the KPI drawer and each trend
  month's tooltip; previous months read "Cả tháng" (whole-month data), never "chốt" unless `isClosed`.
- `priorityKpiIds` (Phase 6, P6P-02 to P6P-05; replaces the order of 18/12/2026): the month's `AT_RISK` and `SLOW` KPIs.
  `priorityScore = 50R + 30W + 20F`: `R` = 1 for `AT_RISK`, 0.5 for `SLOW`; `W` = weight in the whole profile (root group weight ×
  share inside the group, KPIs assigned with target 0 leaving their share to the group) over the largest such weight of the profile;
  `F` = 1 when the month's `focusKpiIds` holds the KPI, 0 when it does not. Order: score, relative adverse gap (`(E − A) / E`, `/ D` for
  a balance, `/ target` for a threshold; skipped for a tie when one KPI has none), `code`. A KPI without a weight or in a month
  without a focus list has no score: `priorityMissing` names `WEIGHT` / `FOCUS` and it comes after the scored ones, by status, gap,
  code. Once the month is over the list holds the `NOT_MET` KPIs by gap, without a score. A confirmed mandatory-violation
  flag puts a KPI before every other one (`KpiPriorityRanker`), but no data source provides the flag yet (P6Z-02), so it is never
  set. Ranking only.
- `ratingDistribution`: only for `SERVICE_RATING` KPIs, else `null`: an array of 5 counts for scores 1..5 of the caller's
  `ServiceRating` rows whose `RatingDate` is inside the scope (rows outside the scope are ignored). For those KPIs
  `sampleCount` is the number of ratings in the scope.
- `pendingCount` / `pendingValue` = `IN_REVIEW` outstanding results; `returnedCount` / `returnedValue` = `NOT_MATCHED`
  plus `REWORK` (they wait for the employee, not the reconciliation). Neither is added to `actual` (SO03: target 100,
  recorded 70, pending 20, returned 5 → 70 %, gap 30, pending 20).
- `scopes`: always 3 entries in the order `MONTH`, `WEEK`, `DAY`; KPI rows ordered by profile `DisplayOrder`, then
  KPI code. The pending / returned counts and values are month-cumulative and identical in all 3 scopes (`0` / `null`
  when none). `sampleCount` = sum of `Denominator` (or row count) for non-`SUM` KPIs, `null` for `SUM`.
- `direction`: `KpiDefinition.Direction` (`HIGHER_BETTER` | `LOWER_BETTER` | `ON_TARGET`).
- `todayWorks` (every `PlannedEndDate` below, and the `plannedEndDate` returned, is the effective deadline of
  `WORK_LIFECYCLE_CONTRACT.md` §7): works with `AssigneeEmployeeId = caller`, status not in `DONE`, `VERIFIED`, `CANCELLED`, `SUBMITTED`,
  and `PlannedEndDate <= today` (`timing = OVERDUE` when `< today` or status `OVERDUE`, else `TODAY`). Works overdue by
  more than `dashboardOverdueMaxDays` calendar days (system parameter, default 7) are left out here and of `overdueWorkCount`. Due today
  first, then overdue with the most recent `PlannedEndDate` first (18/12/2026: old backlog no longer hides today's
  work), then code. At most 20. `kpiId`/`kpiName`: first KPI of the work type, else `null`.
- `actionItems`: every `NOT_MATCHED` and `REWORK` outstanding result of the month (all KPIs), newest first, then one
  `TARGET_CONFIRMATION` item when the caller has an `EmployeeTargetAck` for a year `>=` the period's year whose
  `Status` is not confirmed (same rule `/my-targets/{year}` uses). `reason` for results: the reconciliation reason of
  the first not-matched transaction, or the latest verification comment. `year` only on `TARGET_CONFIRMATION`.
- `waiting.inReviewCount`: `IN_REVIEW` outstanding results of the month; `openAppealCount`: caller's appeals with
  status `OPEN` or `UNDER_REVIEW`.
- `trend`: up to `perfTrendPeriodCount` (system parameter, default 6) `MONTH` periods ending with the selected one, oldest first, each with that month's `businessRate`
  computed by the same rule (`null` when no target or no data; the chart shows a gap, never `0`).

## GET `/my-dashboard/sales/kpis/{kpiId}`

`kpiId` must be one of the caller's KPI rows for the month, otherwise `404 NOT_FOUND` (no information about other
employees' KPIs is returned).

```json
{
  "success": true,
  "status": 200,
  "data": {
    "kpiId": "guid",
    "openWorkCount": 3,
    "results": [
      { "submissionId": "guid", "workId": "guid", "workCode": "W-2026-0101", "customerCif": "2201457", "value": 200.00, "state": "NOT_MATCHED", "reason": "Sai giá trị" }
    ],
    "feedback": [
      { "ratingDate": "2026-12-14", "score": 3, "transactionCode": "88412093", "comment": "…" }
    ]
  },
  "traceId": "…"
}
```

- `openWorkCount`: caller's works of that KPI with status not in `DONE`, `VERIFIED`, `CANCELLED`.
- `results`: outstanding results of that KPI for the month (all three states), newest first, at most 50. Empty for
  `SERVICE_RATING` KPIs.
- `feedback`: only for `SERVICE_RATING` KPIs: the caller's `ServiceRating` rows in the month with a non-empty
  `CustomerComment`, newest first, at most 20. Empty otherwise.

## Errors

| Status | Code | When |
| --- | --- | --- |
| 400 | `VALIDATION_ERROR` | `periodId` is not a `MONTH` period |
| 401 | — | no/invalid token |
| 403 | `FORBIDDEN` | account not linked to an active employee, locked, or job position is not `SALES` |
| 404 | `NOT_FOUND` | unknown period, no `MONTH` period, or `kpiId` not in the caller's month KPIs |

## Frontend

- `/home` for a user with role `EMPLOYEE` calls `GET /my-dashboard/sales`; on `403` it keeps the welcome card, any
  other error shows the error state with the trace id. QA keeps `app-qa-dashboard`.
- Layout (decided with the team 2026-12-17: the dashboard shows only what is urgent): 4 overview cards; the
  "KPI có nguy cơ" card scrolls to the KPI table; the "Công việc quá hạn" card toggles an overdue filter on the works
  list and its subline "n đến hạn hôm nay" toggles a due-today filter (SO01: overdue → 1, today → 2, clear → all);
  works list shows the first 5 matching `todayWorks` without filter selects plus "Xem tất cả" → `/my-work`; requests block; KPI table
  with Ngày / Tuần / Tháng toggle and 4 columns (KPI · achieved vs expected with actual/target for volume KPIs, actual vs `≥`/`≤` target for the others · gap · status),
  showing by default only `AT_RISK` / `SLOW` KPIs ordered by weight, with a "Hiện tất cả (n)" toggle; formulas,
  outstanding count and required pace live in the KPI drawer; 6-month trend + "KPI cần ưu tiên". No notifications or
  campaign block (the header bell covers notifications). 18/12/2026: the business-rate card has a "Cách tính"
  disclosure listing `businessRateParts`; the trend draws a dashed 100%-of-target line across all months and the
  expected rate only on the current month; "KPI cần ưu tiên" lists the attention KPIs with an action
  ("Cần đạt {pace}/ngày" for volume KPIs, else the worded gap) instead of repeating the status badge; the works and
  requests blocks size to their content.
- 18/12/2026 (second review): row order is title (period next to "Xuất báo cáo") · data dates · 4 cards of equal
  height · action row (works 40 / requests 30 / "KPI cần ưu tiên" 30, one column under 1100 px) · KPI table · trend.
  "Cách tính" opens a popover over the page (Esc closes, focus returns). Works are grouped under "Đến hạn hôm nay · n"
  and "Quá hạn · n". A KPI with `status = NO_TARGET` shows only actual / target, without expected rate or bar.
  "KPI cần ưu tiên" shows the daily pace only for money KPIs or a pace of at least 1 unit, else the worded gap
  ("Thiếu 1 KH" rather than "0,11 KH/ngày"). Secondary text is 13 px, links are underlined on hover only.
- 18/12/2026 (third review, frontend only, no new rule): the risk card reads "7 / 22 KPI" and, when the month has
  `NO_TARGET` or `NO_DATA` KPIs, "Trong đó n chưa giao · n chưa có dữ liệu"; "Không có KPI hơi chậm" when
  `slowKpiCount = 0`; the overdue card turns red with an icon when `overdueWorkCount > 0`; the requests card adds
  "n đang chờ phản hồi" from `waitingCount`; clickable cards show a chevron. The KPI table has 6 columns
  (KPI · Thực đạt · Chỉ tiêu / Ngưỡng · Tiến độ (rate / expected + bar for volume KPIs with a target, else "—") ·
  Khoảng cách · Trạng thái). The trend has 0 / 50 / 100% axis labels, marks the current month as
  "Lũy kế đến {dataDate}" and closed months as "Chốt tháng", and each month's tooltip gives the rate, its reference
  (100% closed, expected rate running) and the difference; beside it (65 / 35, stacked under 1024 px)
  "Tổng hợp trạng thái KPI" counts the month's KPIs per status. "KPI cần ưu tiên" marks partial KPIs "Tạm tính".
- 18/12/2026 (fourth review, frontend only): months read "Tháng 12/2026" instead of the period code; overdue works
  show "Quá hạn n ngày" (calendar days from `plannedEndDate` to `systemDate`); the table note explains the "—" in
  Tiến độ; axis labels sit left of the chart lines. `source` has two values because only two files are imported:
  `SERVICE_RATING` for the rating file, `CORE_BANKING` for every KPI read from the transaction file (training, lead
  conversion and card activation included); there is no LMS or CRM source.
- 18/12/2026 (PRF-01 decision): "KPI cần ưu tiên" shows the first 3 of `priorityKpiIds` and "Xem tất cả (N)" expands
  the rest; each line states only the quantified step (BR-08): volume KPIs "Cần thêm {gap}" plus "Cần đạt
  {pace}/ngày làm việc" when the pace is money or at least 1 unit, higher-is-better quality "Thiếu {gap}", lower-is-
  better "Cần giảm {gap}", on-target "Lệch {gap}"; "Tạm tính" stays. Status filter (UX-03, UX-04): the table filter is
  "Chỉ KPI cần chú ý" (default, AT_RISK + SLOW) / all / one status. Picking a status with a count above 0 in "Tổng hợp
  trạng thái KPI" switches the table to the month tab, shows a chip "{status} · n KPI" with "Bỏ lọc" (→ all KPIs) and
  scrolls to the table; statuses at 0 are not buttons. Filtering is client-side (the response carries every KPI of
  the caller). The filter resets to the default when the dashboard loads. UX-05: VND keeps the shared GB-1058
  formatter (under 1 tỷ in full, e.g. 999.999.999 VND; 1 tỷ and above shortened), an accepted exception to the
  triệu / tỷ rule in `CLAUDE.md` for this dashboard. Text sizes follow the decision: title 22, block titles 16, card
  numbers 28, table body 14, column headers / dates / secondary 13, axis labels 12 px.
- Dates line: system date, transaction data date and service-rating date (C04); a "Tạm tính" badge with a tooltip
  naming the late source on the business-rate card when `overview.isPartial`, and on each partial KPI row.
- Drawer for a `SERVICE_RATING` KPI: rating count, average and the 1..5 distribution of the current scope (SO06).
- Links: works → `/my-work`, results → `/submissions`, appeals → `/appeals/mine`, target confirmation and trend months → `/my-targets`.
