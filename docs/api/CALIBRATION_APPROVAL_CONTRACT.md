# Evaluation Ranking Calibration & Approval API Contract (GB-331)

This contract defines the API endpoints, permissions, request/response models, validation rules, and error envelopes for:
- **SCR-EVL-02: Department Ranking Calibration Workspace (UC104, UC105)**
- **SCR-EVL-03: Evaluation & Ranking Approval Workspace (UC106, UC107)**

Following [API_CONVENTIONS.md](API_CONVENTIONS.md):
- Resource root: `/evaluations`
- Envelope: `ApiResponse<T>` with standard error codes and trace identifiers
- Authentication: Bearer token (`[Authorize]`)

---

## 1. Endpoints Overview

| Method | Endpoint | Description | Role / Permission |
| --- | --- | --- | --- |
| `GET` | `/evaluations/calibration` | Get department calibration overview with ranked roster, Bell curve, and quota metrics | `evaluation:read` (Dept) |
| `POST` | `/evaluations/calibration/submit` | Save draft or submit calibrated rankings to Executive with Tier A quota check | `evaluation:calibrate` (Dept) |
| `GET` | `/evaluations/approvals` | Get branch-wide evaluation approval overview and department comparative ratios | `evaluation:read` (Branch) |
| `POST` | `/evaluations/approvals/{departmentId}/recalibrate` | Reject department calibration proposal and return for re-calibration | `evaluation:finalize` (Branch) |

---

## 2. Detailed Endpoint Specifications

### 2.1 `GET /evaluations/calibration`

Get department calibration overview for a specific evaluation period and optional job position.

#### Query Parameters
- `periodId` (`Guid`, required): Target evaluation period id.
- `departmentId` (`Guid`, optional): Target department id. Defaults to current user's department if null.
- `positionId` (`Guid`, optional): Optional job position filter.

#### Business Rules
- **BR-20 / Dynamic Ranking Policy (GB-910)**: Proposed tier, effective ranking score, coaching/warning flags, quota caps, and tie-breaker ordering are computed by the active `RankingPolicy` (or the frozen `ranking_policy_snapshot_json` on locked periods; see `docs/api/SYSTEM_PARAMETER_CONTRACT.md` §3). Each ranked employee row also exposes `proposedTierExplanation` (`string[] | null`) listing step-by-step trace messages explaining how `proposedTier` was derived.
- **BR-34 / P5A-03 / P5D-03**: the official `rank` is worked out last, over the tiers after caps and calibration:
  1. final tier (`calibratedTier`, or the published tier), best first
  2. `EffectiveScore` / `TotalScore` DESC, compared at 4 decimals
  3. the group order in `tieBreakers` of the `RankingPolicy`, completed by `BusinessScore`, `ServiceQualityScore`, `OperationsScore` DESC
  Employees equal on everything share a rank and the next one is skipped (1-2-2-4). `EmployeeCode` only orders the display; `EMPLOYEE_CODE_ASC` in a stored policy never decides a rank. Sorting a screen never changes `rank`.
- **Caps (P5Y-05)**: the strictest cap only lowers or keeps a tier, and no later rule lifts it back. `scoreTier` is the tier of the score alone, `tierCap` the strictest cap applied (`null` when none), `proposedTier` the system tier after both. The score is never changed by a cap.
- **Focus KPIs (P5Y-06)**: a KPI that is not applicable leaves the set; a missing target or source, or a set where nothing is applicable, leaves `proposedTier`, `calibratedTier` and `rank` `null` with the reason in `proposedTierExplanation`. A profile without any focus KPI has no requirement.
- **Leavers (P5D-01)**: the roster holds everyone still working on the last day of the period, even if they have left since. Someone who left earlier but has an unpublished evaluation is listed without rank or tier, with `rankExclusionReason`.
- **BR-37**: Department Tier A quota cap uses live system parameter `tierAQuotaPercent` (default 20%, minimum 1 for small teams; Bell Curve targets read `tierAQuotaPercent`, `tierBTargetPercent`, `tierCTargetPercent`, `tierDTargetPercent`).
- Bell Curve Gaussian distribution $\mu$ (mean) and $\sigma$ (standard deviation) calculated dynamically from scores.
- **Scores**: an evaluation that has a stored `totalScore` and is not `DRAFT` shows the stored score, with the group scores kept in its snapshot (`null` when none was kept, never the total in their place); a stored score is never recalculated. A `DRAFT` evaluation, or an employee without one, is scored by the shared score calculation (the same as `GET /evaluations/form` and `POST /performance-evaluations/{id}/calculate`), with the qualitative scores saved on the evaluation. An employee whose score cannot be determined (no evaluation profile, or a profile without any root group) has `null` scores, `rank`, `proposedTier` and `calibratedTier` (N/A, never a default score): such an employee is listed after the ranked ones, is not ranked, and does not count in `quota` or `bellCurve`. `qualitativeScore` is `null` when the employee has no qualitative group. Calibrating or submitting for an employee who has no evaluation yet creates the evaluation with the score of the shared score calculation and its KPI detail rows (no fixed default score); if the employee's position has no evaluation profile the request is rejected with 400 `VALIDATION_ERROR` before anything is saved.
- **BR-31**: an evaluation whose status is `DISPUTED` (Disputed_Pending, see `APPEAL_CONTRACT.md` 2.6) is hidden from this
  screen: it is not in `rankedRoster`, gets no `rank`, and does not count in `quota` or `bellCurve`. The response adds
  `disputedPendingCount` (int, default 0) so the client can show how many scores are held back.

#### 200 OK Response Example
```json
{
  "success": true,
  "data": {
    "department": {
      "id": "a1b2c3d4-0000-0000-0000-000000000001",
      "code": "D-SALES",
      "name": "Phòng Khách hàng Cá nhân",
      "managerName": "Lê Thị Thảo"
    },
    "period": {
      "id": "b2c3d4e5-0000-0000-0000-000000000002",
      "code": "Q3-2026",
      "name": "Kỳ đánh giá Quý 3/2026",
      "startDate": "2026-07-01",
      "endDate": "2026-09-30",
      "periodType": "QUARTER",
      "status": "OPEN"
    },
    "quota": {
      "totalEmployees": 20,
      "maxTierAQuota": 4,
      "proposedTierACount": 4,
      "calibratedTierACount": 4,
      "calibratedTierAPercent": 20.0,
      "calibratedTierBCount": 13,
      "calibratedTierBPercent": 65.0,
      "calibratedTierCCount": 2,
      "calibratedTierCPercent": 10.0,
      "calibratedTierDCount": 1,
      "calibratedTierDPercent": 5.0,
      "isCompliant": true,
      "complianceNote": "Đạt trần định mức phân bổ Tier A (≤ 20%)"
    },
    "bellCurve": {
      "meanScore": 84.5,
      "standardDeviation": 8.2,
      "points": [
        { "x": 0, "y": 0.01 },
        { "x": 50, "y": 2.15 },
        { "x": 85, "y": 4.82 },
        { "x": 100, "y": 1.20 }
      ],
      "targetTierAPercent": 20.0,
      "targetTierBPercent": 60.0,
      "targetTierCPercent": 15.0,
      "targetTierDPercent": 5.0
    },
    "rankedRoster": [
      {
        "employeeId": "e1f2a3b4-0000-0000-0000-000000000001",
        "employeeCode": "NV-0214",
        "fullName": "Nguyễn Thu Thảo",
        "jobPositionId": "j1k2l3m4-0000-0000-0000-000000000001",
        "jobPositionTitle": "Giao dịch viên (UB)",
        "departmentId": "a1b2c3d4-0000-0000-0000-000000000001",
        "departmentName": "Phòng Khách hàng Cá nhân",
        "businessScore": 96.0,
        "serviceQualityScore": 94.0,
        "operationsScore": 95.0,
        "qualitativeScore": 92.0,
        "totalScore": 95.0,
        "rank": 1,
        "proposedTier": "A1",
        "calibratedTier": "A1",
        "isAdjusted": false,
        "adjustmentReason": null,
        "coachingFlag": false,
        "disciplinaryFlag": null,
        "evaluationStatus": "CALCULATED",
        "evaluationId": "pe1-0000-0000-0000-000000000001",
        "calculatedAt": "2026-10-10T08:30:00Z"
      }
    ],
    "canSubmit": true,
    "overallStatus": "CALCULATED"
  },
  "error": null,
  "traceId": "0HMS12345678"
}
```

---

### 2.2 `POST /evaluations/calibration/submit`

Save draft or submit department calibration proposal to Executive.

#### Request Body (`SubmitCalibrationRequestDto`)
```json
{
  "departmentId": "a1b2c3d4-0000-0000-0000-000000000001",
  "periodId": "b2c3d4e5-0000-0000-0000-000000000002",
  "adjustments": [
    {
      "employeeId": "e1f2a3b4-0000-0000-0000-000000000001",
      "calibratedTier": "A1",
      "reason": null,
      "coachingFlag": false
    },
    {
      "employeeId": "e1f2a3b4-0000-0000-0000-000000000002",
      "calibratedTier": "B",
      "reason": "Điều chỉnh do vi phạm tác phong giao dịch",
      "coachingFlag": true
    }
  ],
  "notes": "Đã hoàn thành rà soát hiệu chuẩn Quý 3/2026",
  "isDraft": false
}
```

#### Validation & Business Rules
- If `isDraft == false`:
  - Tier A count (A1, A2, A3) cannot exceed `maxTierAQuota`.
  - Throws `BusinessRuleException` with 400 Bad Request and errorCode `"TIER_A_QUOTA_EXCEEDED"` if quota exceeded (BR-37).
  - Reason is required when `calibratedTier != proposedTier`.
  - Evaluations status transitioned to `IN_REVIEW`.
- **BR-31**: adjustments for an employee whose evaluation is `DISPUTED` are ignored (not counted in `totalAdjusted`,
  `tierACount` or the quota base) and the evaluation keeps `DISPUTED`.
- `notes` may not contain `<!--` or `-->` (400 `VALIDATION_ERROR`, nothing is saved): the column that stores it also holds system markers.
- If `isDraft == true`:
  - Saves adjustments without transitioning status to `IN_REVIEW`.
- When the save loses a race with another request (the evaluation of an employee created twice, or a row changed or
  removed meanwhile) the response is 409 `CONFLICT` and nothing is saved; reload the roster and try again.

#### 200 OK Response
```json
{
  "success": true,
  "data": {
    "departmentId": "a1b2c3d4-0000-0000-0000-000000000001",
    "periodId": "b2c3d4e5-0000-0000-0000-000000000002",
    "status": "IN_REVIEW",
    "totalAdjusted": 2,
    "tierACount": 4,
    "isQuotaCompliant": true,
    "submittedAt": "2026-10-11T09:30:00Z",
    "message": "Đã lưu và trình duyệt bảng hiệu chuẩn thứ hạng phòng ban lên Ban Giám đốc thành công."
  },
  "error": null,
  "traceId": "0HMS12345678"
}
```

---

### 2.3 `GET /evaluations/approvals`

Executive overview of evaluation submissions across departments with Tier A comparative analytics.

#### Query Parameters
- `periodId` (`Guid`, required): Evaluation period id.

#### BR-31
`DISPUTED` evaluations are excluded from every figure of the response (`totalEmployees`, `totalEvaluated`, per-department
counts, `averageScore`, tier counts) and `canFinalize` is `false` while any exists. `disputedPendingCount` (int, default 0)
returns how many there are.

`canFinalize` is also `false` while any evaluation of the period is still `DRAFT` or `CALCULATED` (never sent for
review), whichever department it belongs to: the same condition `POST /evaluations/approvals/publish` refuses with 409
`PERFORMANCE_EVALUATION_INVALID_STATE`.

#### 200 OK Response
```json
{
  "success": true,
  "data": {
    "period": {
      "id": "b2c3d4e5-0000-0000-0000-000000000002",
      "code": "Q3-2026",
      "name": "Kỳ đánh giá Quý 3/2026",
      "startDate": "2026-07-01",
      "endDate": "2026-09-30",
      "periodType": "QUARTER",
      "status": "OPEN"
    },
    "totalEmployees": 92,
    "totalEvaluated": 92,
    "totalTierACount": 18,
    "branchTierAPercent": 19.5,
    "branchCapPercent": 20.0,
    "isBranchCapCompliant": true,
    "canFinalize": true,
    "departments": [
      {
        "departmentId": "a1b2c3d4-0000-0000-0000-000000000001",
        "departmentCode": "D-CS",
        "departmentName": "P. Dịch vụ Khách hàng",
        "managerName": "Lê Thị Thảo",
        "totalEmployees": 20,
        "evaluatedEmployees": 20,
        "status": "IN_REVIEW",
        "averageScore": 86.2,
        "tierACount": 4,
        "tierAPercent": 20.0,
        "tierBCount": 13,
        "tierCCount": 2,
        "tierDCount": 1,
        "isQuotaCompliant": true,
        "reviewerComment": null,
        "submittedAt": "2026-10-11T09:30:00Z"
      }
    ]
  },
  "error": null,
  "traceId": "0HMS12345678"
}
```

---

### 2.4 `POST /evaluations/approvals/{departmentId}/recalibrate`

Reject department proposal and request re-calibration (UC106 Alt).

#### Route Parameter
- `departmentId` (`Guid`, required): Department to reject.

#### Request Body (`RejectCalibrationRequestDto`)
```json
{
  "periodId": "b2c3d4e5-0000-0000-0000-000000000002",
  "reason": "Tỷ lệ Tier A vượt ngân sách và chưa giải trình thỏa đáng trường hợp đồng điểm."
}
```

#### Behavior
- `reason` may not contain `<!--` or `-->` (400 `VALIDATION_ERROR`, nothing is changed).
- Reverts department evaluations from `IN_REVIEW` back to `CALCULATED`. `DISPUTED` evaluations (BR-31) are left unchanged.
- Records rejection feedback in evaluations.

#### 200 OK Response
```json
{
  "success": true,
  "data": {
    "departmentId": "a1b2c3d4-0000-0000-0000-000000000001",
    "periodId": "b2c3d4e5-0000-0000-0000-000000000002",
    "status": "REVISION_REQUIRED",
    "message": "Đã trả hồ sơ hiệu chuẩn về Trưởng phòng để yêu cầu hiệu chuẩn lại kèm ý kiến chỉ đạo."
  },
  "error": null,
  "traceId": "0HMS12345678"
}
```

---

### 2.4a `GET /evaluations/pre-close-check`

Pre-close operational checklist before finalizing/locking an evaluation period (SCR-EVL-03-M1). Not documented
before this change; added here alongside the carry-over `isBlocking` field below.

#### Query Parameters
- `periodId` (`Guid`, required).

#### 200 OK Response (`PreCloseCheckOverviewDto`)
```json
{
  "success": true,
  "data": {
    "periodId": "b2c3d4e5-0000-0000-0000-000000000002",
    "periodCode": "2026-M10",
    "periodName": "Tháng 10/2026",
    "startDate": "2026-10-01",
    "endDate": "2026-10-31",
    "preCloseDeadline": "2026-11-12T17:00:00Z",
    "canPublish": false,
    "totalUnresolvedCount": 2,
    "items": [
      {
        "code": "IN_REVIEW_SUBMISSIONS",
        "title": "Kết quả In Review (chưa khớp giao dịch import)",
        "remainingCount": 3,
        "isPassed": false,
        "targetScreenCode": "SCR-REV-03",
        "targetRoute": "/results/verify",
        "isBlocking": false
      },
      {
        "code": "OPEN_DISPUTES",
        "title": "Dispute / kháng nghị còn mở",
        "remainingCount": 1,
        "isPassed": false,
        "targetScreenCode": "SCR-APL-03",
        "targetRoute": "/appeals/resolution",
        "isBlocking": true
      }
    ]
  },
  "error": null,
  "traceId": "0HMS12345678"
}
```

`IN_REVIEW_SUBMISSIONS` (and the other per-employee items) count every active employee of the units in the caller's `evaluation:read` scope, teams under a department included; `UNAPPROVED_DEPARTMENTS` counts department-level units only.

`isBlocking` (bool, default `true`) is new: `IN_REVIEW_SUBMISSIONS` is the only non-blocking item (a submission still
`SUBMITTED`/`UNDER_REVIEW` when the period locks is carried over to the next period instead of blocking the lock,
see 2.5 below); every other item keeps `isBlocking = true`. `canPublish` is computed from blocking items only:
`items.Where(i => i.IsBlocking).All(i => i.IsPassed)`. `totalUnresolvedCount` still counts every failing item
regardless of `isBlocking`, for display purposes.

---

### 2.5 `POST /evaluations/approvals/finalize` — removed (5D)

**Removed.** The system locks each period at its `autoLockAt` (P5Z-01, see `EVALUATION_LIFECYCLE_CONTRACT.md`); a BM
locks earlier with `POST /evaluation-periods/{id}/lock` (section 5.1 there). The section below is kept for history only.

Executive digital sign-off and hard-lock of evaluation period (UC106, UC107, BR-29).

#### Request Body (`FinalizeEvaluationPeriodRequestDto`)
```json
{
  "periodId": "b2c3d4e5-0000-0000-0000-000000000002",
  "signatureToken": "DIGITAL_PIN_OR_TOKEN",
  "approvalComments": "Phê duyệt chính thức kết quả đánh giá và xếp hạng toàn chi nhánh."
}
```

#### Behavior
- **Already locked**: rejected with 409 `CONFLICT` ("Kỳ đánh giá đã được khóa trước đó."), nothing is changed.
- **BR-31**: rejected with 409 `EVALUATION_DISPUTE_PENDING` (nothing is changed) while any evaluation of the period is
  `DISPUTED`.
- **Not ready**: rejected with 409 `PERFORMANCE_EVALUATION_INVALID_STATE` (nothing is changed) while any evaluation of the period is still `DRAFT` or `CALCULATED`, i.e. was never sent for review; the message gives how many. Only `IN_REVIEW`, `APPROVED` and `FINAL` evaluations can be locked.
- `approvalComments` may not contain `<!--` or `-->` (400 `VALIDATION_ERROR`, nothing is changed).
- Sets `evaluation_period.status = LOCKED`.
- Sets every evaluation in the period that is not yet `FINAL` to `status = FINAL`, `approved_at = NOW()`; an evaluation already `FINAL` keeps its `approved_at`.
- Immutable lock prevents subsequent modifications.
- **Carry-over**: a `result_submission` still `SUBMITTED` or `UNDER_REVIEW` for this period (see
  `EVALUATION_PERIOD_CONTRACT.md` for the exact period-membership rule, including carry-over chaining) is moved to
  the next `evaluation_period` of the same `period_type` whose `start_date` is after this period's `end_date` and
  whose status is `OPEN` (an `IN_REVIEW` period no longer takes results and is skipped; nearest by `start_date`; gap between periods is fine) by setting its
  `carried_over_to_period_id`. This is **not a blocking condition**: when no such next period exists yet, the lock
  still proceeds and the pending results are left as-is (`pendingWithoutTargetPeriod` reports how many). A late
  transaction import for a carried-over result's work still posts into the new period instead of 409
  `PERIOD_LOCKED` (see `WORK_TRANSACTION_CONTRACT.md`).
- After the lock and carry-over are saved, each distinct submitter of a carried-over result is sent a
  `RESULT_CARRIED_OVER` notification (`related_type = EVALUATION_PERIOD`, `related_id` = the next period's id). A
  notification failure is only logged; it never rolls back the lock. (Notifying each submitter's department manager
  as well was in-scope per the original plan, but dropped: resolving "the department manager" of an arbitrary
  department is currently only a private heuristic inside `DepartmentService`, not a reusable BLL call — submitters
  only are notified.)

#### 200 OK Response
```json
{
  "success": true,
  "data": {
    "periodId": "b2c3d4e5-0000-0000-0000-000000000002",
    "periodStatus": "LOCKED",
    "finalizedAt": "2026-10-11T10:00:00Z",
    "totalEvaluationsFinalized": 92,
    "message": "Kỳ đánh giá đã được phê chuẩn chính thức và khóa dữ liệu (Hard-Lock) thành công.",
    "carriedOverResults": 3,
    "carriedOverToPeriodId": "c3d4e5f6-0000-0000-0000-000000000003",
    "pendingWithoutTargetPeriod": 0
  },
  "error": null,
  "traceId": "0HMS12345678"
}
```
`carriedOverResults` (int, default 0), `carriedOverToPeriodId` (uuid, nullable) and `pendingWithoutTargetPeriod`
(int, default 0) are new fields; `carriedOverToPeriodId` is `null` when nothing was carried over.
