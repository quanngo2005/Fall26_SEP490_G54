# Performance Evaluation — Calculate KPI Score

Status: backend implemented (`POST /performance-evaluations/{id}/calculate`). Frontend client: **planned, not implemented**.
Routes use the backend origin with no API prefix. Responses use `ApiResponse<T>`
(see `API_CONVENTIONS.md`). Enums are UPPER_SNAKE strings matching PostgreSQL names.

## Authorization

Requires permission `evaluation:calculate` with scope `Dept` or higher
(`[HasPermission("evaluation", "calculate", "Dept")]`). The permission `EVALUATION_CALCULATE` is created and granted by
migration `20261116130000_GrantEvaluationCalculate` (and the dev seed), like `EVALUATION_SUBMIT`:

| Role | Scope |
| --- | --- |
| `ADMIN`, `SYSTEM_ADMIN` | `All` |
| `DEPT_MANAGER` | `Department` |
| `BRANCH_MANAGER` | `Branch` |

Employees (`EMPLOYEE`), `HR_OFFICER` and `VERIFIER` get 403. Before that migration the permission did not exist, so only
the development `FULL_ACCESS` wildcard passed.

The BLL additionally restricts the target evaluation to the caller's granted scope, based on the
department of the evaluated employee:

| Granted scope | Employees the caller may calculate |
| --- | --- |
| `All` / `System` / full access | every employee |
| `Branch` | employees in the subtree of the nearest `BRANCH` ancestor-or-self of the caller's department (root-most ancestor when none) |
| `Department` / `Dept` | employees in the subtree of the caller's own department |

An employee outside that set returns 403 `FORBIDDEN`.

## Endpoint

### `POST /performance-evaluations/{id}/calculate`

Path: `id` — `performance_evaluation.id` (GUID). No request body.

Recalculation is allowed: calling the endpoint again refreshes the same contribution rows
(no duplicates) and never creates a second evaluation.

The same calculation also runs when the evaluation form is saved (`POST /evaluations/submit`, see
`EVALUATION_CONTRACT.md`): the form saves the evaluation and these KPI rows in one transaction, checking only
`evaluation:submit` over the employee's department, so the form, the save and this endpoint score the same data
identically. The permission check of this endpoint applies only to calls made through it.

### Processing

1. Load the evaluation, its period and the employee; check scope and state.
2. Read the `VALID` `actual_progress` rows recorded against the evaluated employee's own target assignments
   whose `progress_date` falls inside the evaluation period. Calculation never writes progress: rows are
   created when a result is verified (see the verification flow).
3. The evaluation profile must be approved (`approvedAt` set, status `ACTIVE` or `INACTIVE`) and effective for the
   **whole** period; otherwise the call is refused with 400 naming the period and the position. A version that starts
   inside the period applies from the next one.
4. Resolve the target of every `ACTIVE` KPI leaf of the profile's weight tree: an employee-level `ACTIVE` target of the
   evaluation period wins over a department-level target of the employee's own department; within a level the
   highest `version` wins. When the target changes inside the period every version is its own segment with its
   weight prorated by calendar days. Only a `SUM` target is prorated too; a rate, an average or a closing balance keeps its
   full threshold.
5. Aggregate the `VALID` actual progress per KPI by `aggregationType`: `SUM` = sum of values, `AVG` = average, `RATIO` =
   sum of values over sum of denominators, `BALANCE` = the closing balance snapshot. `actualValue` is the real amount,
   never multiplied. For a `SUM` KPI `weightedActualValue` is the sum of real amount × the product multiplier recorded with
   each `VALID` result (BR-48); an amount without a recorded multiplier counts at the approved base multiplier. Other
   aggregations are not multiplied.
6. Write one `performance_contribution` per KPI leaf with a target and data (target, actual and the leaf's weight among
   its siblings as `weight_snapshot`), linked to the KPI's latest progress row when there is one. A KPI that is N/A is
   recorded without a score. Group scores are not stored. Contributions linked to a risk event are left untouched.
7. Score through `IPerformanceScoreFormula` (KPI → group → total) and round every score to 4 decimals with banker's
   rounding (`MidpointRounding.ToEven`).
8. A root group that owns no active KPI is scored by the reviewer only; without that score it blocks the total. The form
   no longer collects it, so a profile with such a group cannot be finalised.

### KPI status

`scoreStatus` of a KPI says whether it has a score and why not. Missing data is never a 0.

| `scoreStatus` | When | Effect |
| --- | --- | --- |
| `SCORED` | target and actual are known, including an actual of 0 that was recorded | scored |
| `NOT_APPLICABLE` | the target is 0 (except `LOWER_BETTER`) | left out; its weight goes to the other KPIs of the group |
| `NO_SAMPLE` | the source reported but there is nothing to average or divide | left out, as above |
| `MISSING_TARGET` | no target and no baseline | the group and the total have no score |
| `MISSING_SOURCE` | nothing shows that the source reported, or a customer cannot be traced | the group and the total have no score |
| `PARTIAL` | part of the data is still incomplete | KPI and group show a provisional score, the total has none |

### Score formula

`percent` compares the actual with the target (`targetValue`, or the KPI's `baselineValue` when it has **no** target; a
target of 0 stays 0). For a `RATIO` KPI the actual is `actualValue / actualDenominator`, × 100 when the unit is `%`.

| Case | `achievementPercentRaw` |
| --- | --- |
| `SUM`, `HIGHER_BETTER`, `allowIncentive` | `weightedActualValue / (target × approved base multiplier) × 100` |
| other `HIGHER_BETTER` | `actual / target × 100` |
| `LOWER_BETTER` | 100 when `actual ≤ target`, otherwise `target / actual × 100`; target 0 is met only by an actual of 0 |
| `ON_TARGET` | `100 − |actual − target| / target × 100` |

- The raw percent keeps its sign: −50 is stored as −50.
- `achievementPercentCapped` (the applied percent) is the raw percent limited to 0 below and to `maxAchievementPercent`
  above. Without a maximum the cap is 100, or none when the KPI has `allowIncentive`.
- `componentScore` = `standardPoints` (default 100) × applied percent / 100.
- The profile is a tree: root nodes are groups, a group has KPI leaves and/or sub-groups (at most 3 levels), and the
  `weightPercent` of a node is relative to its siblings. An inactive KPI is not part of the profile.
- Group score = `Σ(score × weight) / Σ(weight)` over the parts that are not N/A. It is `null` when a part with a weight
  is missing its target or source, or when every part is N/A.
- Weighted score = `Σ(group score × weightPercent / 100)` over **all** root groups. The weight of a group never moves to
  another group: when a group with a weight has no score, the total is `null`.
- `totalScore` = weighted score − risk penalty, never below 0. Appeals never add or deduct points: an accepted one
  records a verified result and the score is recalculated.
- The risk penalty is the sum of the penalty of every risk event of the employee inside the period that was not
  dismissed, by severity (`EvaluationService.MapRiskPenalty`, shared with the risk workflow).

`blockers` lists every reason the total is `null`: `code` (`MISSING_TARGET`, `MISSING_SOURCE`, `PARTIAL`,
`GROUP_NOT_APPLICABLE`, `GROUP_NOT_SCORED`), `groupName`, `kpiCode`, `kpiName` (the last two null for a group).

With a total the evaluation becomes `CALCULATED` with `calculatedAt` set; without one it keeps
`totalScore = null`, `calculatedAt = null` and `status = DRAFT`. When a recalculation cannot determine a total, a previous
score is cleared and the status returns to `DRAFT`. Saving the form as a draft runs the same calculation; completing it
(`isDraft = false`) without a total is refused with 400 naming the blockers.

Limits: two calculations of the same existing evaluation at the same time can overwrite each other (the last one wins). A
unique index on (evaluation, anchoring progress row) stops two requests from inserting the same KPI row (409 `CONFLICT`).

### Success — 200

`data`: `PerformanceEvaluationDto`.

```json
{
  "success": true,
  "status": 200,
  "message": "Tính điểm KPI thành công.",
  "data": {
    "id": "7c0d3f0e-6f0a-4f6e-9d57-2a2b5b2f0a11",
    "employeeId": "5eed0000-0000-0000-0007-000000000004",
    "evaluationPeriodId": "5eed0000-0000-0000-000f-000000000003",
    "evaluationProfileId": "5eed0000-0000-0000-0002-000000000001",
    "totalScore": 12.4445,
    "status": "CALCULATED",
    "calculatedAt": "2026-10-21T04:10:00+00:00",
    "updatedAt": "2026-10-21T04:10:00+00:00",
    "groups": [
      {
        "evaluationProfileItemId": "5eed0000-0000-0000-0004-000000000001",
        "groupName": "Kinh doanh",
        "weightPercent": 70.0,
        "componentScore": 17.7778,
        "kpis": [
          {
            "contributionId": "3d1c52b8-2a7b-43f4-8a8f-0e7c2c6d9b02",
            "kpiDefinitionId": "5eed0000-0000-0000-0005-000000000001",
            "kpiCode": "HDV",
            "kpiName": "Huy động vốn",
            "unit": "tỷ VND",
            "targetAssignmentId": "5eed0000-0000-0000-0015-000000000008",
            "targetValue": 225.0,
            "targetVersion": 1,
            "actualValue": 40.0,
            "actualDenominator": null,
            "achievementPercentRaw": 17.7778,
            "achievementPercentCapped": 17.7778,
            "componentScore": 17.7778
          }
        ]
      }
    ]
  },
  "traceId": "request-trace-id"
}
```

Field rules: IDs are GUID strings; timestamps are ISO 8601 with offset; decimals have at most 4 places;
`groups` are the root groups of the profile tree in `displayOrder`; `evaluationProfileItemId` is the tree node and `kpis` lists the KPI leaves of the group and of its sub-groups; `kpis` are ordered by `kpiCode` (ordinal). A group without any KPI
data has an empty `kpis` array.

### Errors

Errors use the standard envelope; clients branch on `errorCode`.

| Situation | HTTP | errorCode |
| --- | --- | --- |
| Missing, expired or malformed token | 401 | `UNAUTHORIZED` |
| Missing `evaluation:calculate` permission, unknown/locked/inactive account, or employee outside the caller's scope | 403 | `FORBIDDEN` |
| Evaluation does not exist | 404 | `NOT_FOUND` |
| Evaluation status is `IN_REVIEW`, `APPROVED`, `DISPUTED` or `FINAL` | 409 | `PERFORMANCE_EVALUATION_INVALID_STATE` |
| Evaluation period status is `LOCKED` or `CLOSED` | 409 | `PERFORMANCE_EVALUATION_INVALID_STATE` |
| Another calculation of the same evaluation committed first (unique violation) | 409 | `CONFLICT` |
| Unexpected failure | 500 | `INTERNAL_ERROR` |

`PERFORMANCE_EVALUATION_INVALID_STATE` is defined in `backend/src/G54.BLL/Common/Constants/ErrorCodes.cs`.
