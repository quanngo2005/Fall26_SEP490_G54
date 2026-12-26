# Unit Dashboard Contract (home page of DM and BM)

Status: **IMPLEMENTED** (2026-12-23, Phase 6E). Read-only. Served by `UnitDashboardsController` (`/unit-dashboards`), logic in
`UnitDashboardService`. Follows `API_CONVENTIONS.md`: `ApiResponse<T>`, camelCase, enums as UPPER_SNAKE strings, dates `YYYY-MM-DD`,
decimals rounded to 2 places away from zero (`expected`, `paceGap`, `gapRatio`: 4), `null` means "not known", never `0`.

Every figure comes from the calculation shared with `MY_DASHBOARD_SALES_CONTRACT.md` ("Shared definitions": closed cutoff, `expected`,
`status`, `statusReason`, source completeness, forecast, pace). This file lists only what is different for a unit.

## Endpoints

| Method | Route | Returns |
| --- | --- | --- |
| `GET` | `/unit-dashboards/me?period=` | `UnitDashboardDto` of the caller's own unit |
| `GET` | `/unit-dashboards/{unitId}?period=` | The same for a unit in scope; the drill-down from a branch to a department |
| `GET` | `/unit-dashboards/{unitId}/trend?period=` | `UnitDashboardTrendDto`: six months of the business rate and how the last one is made |
| `GET` | `/unit-dashboards/{unitId}/export?period=` | `.xlsx` with sheets `KPI`, `Cap duoi`, `Xu huong`, same figures as the two routes above |

`period` is a period code: `2027-01` (month), `2027-Q1`, `2027-H1` / `2027-H2`, `2027` (year), any case. Without it: the running quarter for a
`BRANCH`, the running month otherwise. `availablePeriods` lists every accepted code of the business year and the years around it.

## Authorization

`[HasPermission("evaluation", "read", "Dept")]`; the BLL then limits the unit with `AccessScope`, from the JWT `sub` only.

| Caller | `/me` | `/{unitId}` |
| --- | --- | --- |
| RM (`Own`) | `403 FORBIDDEN` | `403` for every unit |
| DM / PGD director (`Dept`) | own department | own subtree; the branch or a sibling department → `403` |
| BM (`Branch`) | own branch | the branch and everything below it; another branch → `403` |
| `All` | branch of the caller's department | every unit |

No token → `401`. Unknown unit or period code → `404 NOT_FOUND`.

## Rules of a unit

- **Target** = the unit's own `ACTIVE` target of the period (`department_id`, no employee). It is never replaced by the total of the people
  below, so a unit without its own number has `NO_TARGET`. A threshold or a balance without a number for the period falls back to the year.
- **Half year** is not a stored period (`periodId` null). A volume adds the two quarter targets and has no target when one is missing; the
  other KPIs take the target of the last quarter. Routes that need a `periodId`, such as the employee ledger, have no half year.
- **Actual** = the valid readings of the people while they belonged to the unit (`employee_department_history`), plus readings kept on a
  unit's own target because no person can be named (`unassignedActual`). One ledger row counts once: giving it to a person later leaves the
  total unchanged (TC-X08). Averages, ratios and distinct customers are recalculated from the rows of the unit, never from its children.
- **Balance** = the sum over the people of the unit on the closing day who hold the KPI. One missing person gives
  `UNCLASSIFIED` / `SOURCE_PARTIAL`, unless the target is reached already.
- **unattributedCount** = readings left out because the person's department on that day is unknown.
- **Service rating KPIs** (`SERVICE_RATING`, `AVG`) are read from `service_rating` by the same department history, never from the ledger.
- **A person's target** belongs to the unit they worked in at the start of the period (first unit overlapping it, else the current one), with or
  without a result, so a transfer moves no past target.
- **allocatedTarget** = sum of the children's own targets, volumes and balances only; **unallocatedTarget** = `target − allocatedTarget`.
- **sources**: the slowest unit decides `completeThrough`; `lateUnits` names the ones not covered through `requiredThrough`, and is empty until the period has a closed working day.
- **weight** = weight of the KPI in the whole reference profile. Units have no profile of their own, so `appsettings.json` ›
  `UnitProfileReference` names the profile, version, dates and basis for each level (P6Z-03); no scores of people are used. Without a
  reference `weight` is `null` and `priorityMissing` has `WEIGHT`. A KPI is taken out only when the unit's own target is not applicable.
- **isFocus** from `evaluation_period.focus_kpi_ids`; `null` (and `priorityMissing` `FOCUS`) when the period does not say, or when the two
  quarters of a half year disagree.
- **priorityKpiIds** = every KPI at risk, slow or not met in order: `50R + 30W + 20F`, adverse gap, code. The screen shows five.
- **KPI list** = KPIs with a target, a reading or a place in the reference profile. A KPI that is no longer `ACTIVE` is listed only for a
  period that is over.
- **overview** counts before any filter. Risk card = `atRiskKpiCount / evaluatedKpiCount`; once the period is over `atRiskKpiCount` counts
  `NOT_MET`. `childrenNeedingSupport` = children with at least one KPI at risk.
- **children**: `EMPLOYEE` rows for a department (active sales officers, plus anyone with a target or a reading there), `UNIT` rows for a
  branch. Most KPIs at risk first, then slow, then code. `cells` follow the order of `kpis`; a KPI the child was not given has `NO_TARGET`.
- **importedFile** = the latest Core Banking file with rows of the unit's people. `matchRate = matched / (matched + notMatched)`; rows not
  reconciled yet stay out of it. `overview.resultsToHandle` counts results (works), not file rows.
- **trend** ends with the running month, or with the last month of a period that is over. The rate is the one of the sales dashboard
  (volume KPIs with target and data, weights normalised, no cap). `hasProfileWeights` false: no reference for that month, equal weights. A
  month without unit targets has `businessRate` `null`. `closedBusinessRate` is the only value to compare with `expectedRate`. The parts'
  `contribution` adds up to the rate.

Not part of this API: waiting queues (they come from the endpoints of the pages they open, so the counts agree; the overdue count alone uses
`GET /works?status=OVERDUE&hideLongOverdue=true`, which leaves out works late by more than `dashboardOverdueMaxDays`), rankings and period
milestones (`EVALUATION_CONTRACT.md`, `BRANCH_EVALUATION_PERIODS_CONTRACT.md`).

## Example: DM, `GET /unit-dashboards/me`

Business date 18/01/2027, one KPI, one child and one period kept.

```json
{
  "unit": {"id": "5eed0000-0000-0000-0001-000000000008", "code": "CN-HN-PGD-CL", "name": "PGD Cổ Linh", "level": "DEPARTMENT", "branchName": "Chi nhánh Hà Nội", "salesStaffCount": 4},
  "period": {"periodId": "a18463af-6e84-eabb-8f0d-ca2aa3a5db5e", "code": "2027-01", "name": "Tháng 01/2027", "type": "MONTH", "startDate": "2027-01-01", "endDate": "2027-01-31", "isFinal": false, "isEnded": false},
  "availablePeriods": [{"periodId": "a18463af-6e84-eabb-8f0d-ca2aa3a5db5e", "code": "2027-01", "name": "Tháng 01/2027", "type": "MONTH", "startDate": "2027-01-01", "endDate": "2027-01-31", "isFinal": false, "isEnded": false}],
  "systemDate": "2027-01-18",
  "closedThrough": "2027-01-15",
  "workingDays": 20,
  "closedWorkingDays": 10,
  "remainingWorkingDays": 10,
  "expectedRate": 50.0,
  "sources": [{"source": "CORE_BANKING", "completeThrough": "2027-01-15", "requiredThrough": "2027-01-15", "lateUnits": []}, {"source": "SERVICE_RATING", "completeThrough": "2027-01-15", "requiredThrough": "2027-01-15", "lateUnits": []}],
  "overview": {"kpiCount": 27, "evaluatedKpiCount": 13, "metKpiCount": 0, "onTrackKpiCount": 2, "slowKpiCount": 0, "atRiskKpiCount": 11, "noDataKpiCount": 5, "noTargetKpiCount": 8, "unclassifiedKpiCount": 1, "notStartedKpiCount": 0, "childCount": 4, "childrenNeedingSupport": 4, "resultsToHandle": 0},
  "kpis": [{"kpiId": "5eed0000-0000-0000-0005-000000000108", "code": "KPI_TERM_DEP", "name": "Tiền gửi có kỳ hạn mở mới", "unit": "VND", "aggregationType": "SUM", "direction": "HIGHER_BETTER", "source": "CORE_BANKING", "target": 5580000000.0, "actual": 288000000.0, "achievementRate": 5.16, "gap": 5292000000.0, "closedActual": 288000000.0, "expected": 2790000000.0, "adherenceRate": 10.32, "paceGap": -2502000000.0, "status": "AT_RISK", "statusReason": null, "sourceCompleteThrough": "2027-01-15", "sampleCount": null, "isLowSample": false, "requiredDailyPace": 529200000.0, "currentDailyPace": 28800000.0, "paceIncreaseRate": 1737.5, "forecast": {"value": 576000000.0, "rate": 10.32, "shortfall": 5004000000.0, "isHigh": false, "reason": null}, "weight": 4.9, "isFocus": null, "priorityScore": null, "priorityMissing": ["FOCUS"], "pendingCount": 0, "allocatedTarget": 5580000000.0, "unallocatedTarget": 0.0, "unassignedActual": null, "unattributedCount": 0}],
  "priorityKpiIds": ["5eed0000-0000-0000-0005-000000000110"],
  "weightReference": {"profileCode": "EP-SALES", "profileVersion": 2, "basis": "P6Z-03"},
  "children": [{"id": "5eed0000-0000-0000-0007-00000000001e", "type": "EMPLOYEE", "code": "NV030", "name": "Cán bộ A", "unitName": "PGD Cổ Linh", "evaluatedKpiCount": 13, "atRiskKpiCount": 11, "slowKpiCount": 2, "topKpiId": "5eed0000-0000-0000-0005-000000000109", "cells": [{"kpiId": "5eed0000-0000-0000-0005-000000000108", "target": 1080000000.0, "actual": 0, "achievementRate": 0, "gap": 1080000000.0, "closedActual": 0, "expected": 540000000.0, "adherenceRate": 0, "gapRatio": 1, "status": "AT_RISK", "statusReason": null}]}],
  "importedFile": {"batchId": "92459829-3c03-347e-e3dc-d81de9d0dc9b", "fileName": "sales-2026-12-NV022.xlsx", "importedAt": "2026-12-30T08:00:00+00:00", "completeThrough": null, "rows": 231, "matchedRows": 231, "notMatchedRows": 0, "unreconciledRows": 0, "matchRate": 100}
}
```

## Example: BM, `GET /unit-dashboards/me`

Same shape; the period is the quarter and the children are units.

```json
{
  "unit": {"id": "5eed0000-0000-0000-0001-000000000001", "code": "CN-HN", "name": "Chi nhánh Hà Nội", "level": "BRANCH", "branchName": "Chi nhánh Hà Nội", "salesStaffCount": 28},
  "period": {"periodId": "8ad00258-9b61-89a9-309f-acf059537739", "code": "2027-Q1", "name": "Quý 1/2027", "type": "QUARTER", "startDate": "2027-01-01", "endDate": "2027-03-31", "isFinal": false, "isEnded": false},
  "closedThrough": "2027-01-15",
  "workingDays": 58,
  "closedWorkingDays": 10,
  "expectedRate": 17.24,
  "overview": {"kpiCount": 27, "evaluatedKpiCount": 13, "metKpiCount": 0, "onTrackKpiCount": 1, "slowKpiCount": 0, "atRiskKpiCount": 12, "noDataKpiCount": 5, "noTargetKpiCount": 8, "unclassifiedKpiCount": 1, "notStartedKpiCount": 0, "childCount": 4, "childrenNeedingSupport": 4, "resultsToHandle": 14},
  "children": [{"id": "5eed0000-0000-0000-0001-000000000009", "type": "UNIT", "code": "CN-HN-PGD-CB", "name": "PGD Cửa Bắc", "unitName": null, "evaluatedKpiCount": 13, "atRiskKpiCount": 12, "slowKpiCount": 1, "topKpiId": "5eed0000-0000-0000-0005-00000000011e", "cells": [{"kpiId": "5eed0000-0000-0000-0005-000000000108", "target": 19200000000.0, "actual": 580000000.0, "achievementRate": 3.02, "gap": 18620000000.0, "closedActual": 580000000.0, "expected": 3600000000.0, "adherenceRate": 16.11, "gapRatio": 0.8389, "status": "AT_RISK", "statusReason": null}]}]
}
```

## Example: trend

```json
{
  "points": [{"periodId": "5eed0000-0000-0000-000f-000000000006", "code": "2026-12", "startDate": "2026-12-01", "businessRate": null, "isCurrent": false, "isFinal": true, "hasProfileWeights": false}, {"periodId": "a18463af-6e84-eabb-8f0d-ca2aa3a5db5e", "code": "2027-01", "startDate": "2027-01-01", "businessRate": 16.25, "isCurrent": true, "isFinal": false, "hasProfileWeights": true}],
  "closedBusinessRate": 16.25,
  "expectedRate": 50.0,
  "parts": [{"kpiId": "5eed0000-0000-0000-0005-000000000106", "code": "KPI_CASA", "name": "CASA tăng ròng", "target": 9006000000.0, "actual": 1256000000.0, "achievementRate": 13.95, "weightShare": 8.42, "contribution": 1.17, "excludedReason": null}, {"kpiId": "5eed0000-0000-0000-0005-000000000122", "code": "KPI_CARD_ACTIVE", "name": "Tỷ lệ thẻ kích hoạt", "target": 85.0, "actual": null, "achievementRate": null, "weightShare": null, "contribution": null, "excludedReason": "NOT_VOLUME"}]
}
```

## Example: RM, `GET /unit-dashboards/me` → `403`

```json
{ "success": false, "message": "Bạn không có quyền thực hiện thao tác này.", "errorCode": "FORBIDDEN" }
```
