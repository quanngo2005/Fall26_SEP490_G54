# Evaluation lifecycle: stale scores, calibration limits, publishing, automatic period lock

Status: **contract agreed, implementation in progress (KPI-CALC phase 5D)**. Decisions: P5D-05, P5D-06, P5A-01 to P5A-06,
P5Z-01, P5Z-05. Envelope, enums and errors follow `API_CONVENTIONS.md`. This file wins over older text in
`CALIBRATION_APPROVAL`, `RANKING_BOARD`, `EVALUATION_FINAL_FLOW`, `PERIOD_LOCK` and `APPEAL` contracts until those are updated.
New response fields are optional or nullable; a missing value is `null`, never `0` or tier `B`.

## 1. Flow

`DRAFT -> CALCULATED` (DM calculates) `-> SUBMITTED` (DM sends) `-> FINAL` (BM approves the department) `-> published` (BM publishes the
branch) `-> period LOCKED` (system on the configured day, or a BM earlier, section 5.1). Approval and publishing both keep status `FINAL`; `isPublished` tells
them apart. BM can return an approved department (`POST /evaluations/approvals/{departmentId}/recalibrate`) until it is published.

## 2. Changed endpoints

| Endpoint | Change |
| --- | --- |
| `POST /evaluations/approvals/finalize` | **Removed.** A BM locks by hand with `POST /evaluation-periods/{id}/lock` (section 5.1) |
| `POST /evaluations/calibration/submit`, `/ranking-board/draft`, `/ranking-board/send-to-director`, `/approvals/save-adjustments` | Same calibration limits (section 3) on all four |
| `POST /evaluations/ranking-board/bulk-calculate` | Scores `DRAFT` rows and recalculates `CALCULATED` rows that are stale |
| `POST /evaluations/approvals/{departmentId}/approve` | Requires every condition of section 4 for the department |
| `POST /evaluations/approvals/publish` | Requires every condition of section 4 for every department of the caller's scope, all approved |
| `GET /evaluations/approvals`, `GET /evaluations/pre-close-check` | Add `autoLockAt` and `blockers` |
| Any write to a period past `autoLockAt` or already locked | 409 `PERIOD_LOCKED`, nothing saved |

## 3. Calibration (P5A-02)

The score and the system tier (`proposedTier` / `systemTier`) never change. A calibrated tier is refused when it is more than **one step**
from the system tier, is above `tierCap`, or the employee has no system tier. A reason is required when the calibrated tier differs, except
in a draft. Refusal: 422 `CALIBRATION_NOT_ALLOWED`; the whole request is rejected and the message names each employee and cause.
A calibration made on another system tier (the score was recalculated) no longer applies: the row shows the system tier with
`isCalibrationOutdated: true` until it is saved again. A published row cannot be calibrated: 409
`PERFORMANCE_EVALUATION_INVALID_STATE`. Every change is kept in `performance_evaluation_history`.

New fields on calibration rows and ranking-board staff rows: `isCalibrationOutdated` (bool), `isStale` (bool), `isPublished` (bool),
`isUnpublishedAtLock` (bool). Already there: `rank` (int or null), `scoreTier`, `tierCap`, `rankExclusionReason`, `focusPendingReason`.

## 4. What blocks approval and publishing (P5D-06)

`blockers`: `EvaluationBlockerDto[]`

```json
{ "employeeId": "guid", "employeeCode": "NV001", "fullName": "...", "departmentId": "guid", "departmentName": "...",
  "code": "STALE", "message": "Điểm đã cũ vì dữ liệu nguồn thay đổi sau lần tính gần nhất" }
```

| `code` | Meaning |
| --- | --- |
| `NOT_EVALUATED` | In the evaluation, no evaluation yet |
| `MISSING_DATA` | No official total: a target, a source or a profile is missing (`message` names it) |
| `STALE` | The inputs of the score changed after it was calculated |
| `DISPUTED` | An appeal is open |
| `OPEN_RISK_EVENT` | A risk event of the period is still `OPEN` |
| `PENDING_TIER` | Scored, but the system tier cannot be determined yet |
| `CALIBRATION_OUTDATED` | See section 3 |
| `NOT_SUBMITTED` | The DM has not sent it |
| `NOT_APPROVED` | Publishing only: the BM has not approved the department |

A department manager without an evaluation (their position has no profile) is never ranked: they block neither the approval nor the publication, and `totalDmEmployees` / `rankedDmCount` of the overview do not count them.

More tier A staff in the branch than `tierAQuotaPercent` allows is only a warning: the overview returns it in `publishWarnings` (texts), never in `publishBlockers`, and `canPublish` ignores it (decision of 23/12/2026).

An employee excluded by P5D-01 does not block. One department or branch never blocks another. Errors: 409 `EVALUATION_DISPUTE_PENDING` when
a dispute is among the blockers, else 409 `EVALUATION_STALE` when a stale score is, else 409 `PERFORMANCE_EVALUATION_INVALID_STATE`.
The message lists the employees; the client reloads `blockers` for the detail. Nothing is saved for anyone.
On `GET /evaluations/approvals`, `blockers` covers the same departments as the publication (every one that owns an evaluation in the
caller's `evaluation:finalize` scope, the branch itself included), so `canPublish` is never `true` while a blocker would refuse it. A
caller without that scope still gets the blockers of the branch and always `canPublish: false`.
Publishing notifies only the employees whose result it published; publishing again with nothing new notifies nobody.

The published numbers, tier, rank, head count, department and position are frozen at publishing and read from the snapshot by every
screen and export. Later changes of staff, profile or configuration do not alter them (P5A-06).

## 5. Automatic lock (P5Z-01, P5Z-05)

`autoLockAt` (ISO 8601 with offset) = period end date + `preCloseDeadlineDays` at `preCloseDeadlineHour`, Vietnam time. Period 2027-01 with
12 days and 17:00 locks at `2027-02-12T17:00:00+07:00`. The whole period locks on time whatever is unresolved. Only a published
result is official. Any other, approved (`FINAL`) or not, keeps its status and score, shows no tier and no rank, and carries
`isUnpublishedAtLock: true` (N19, N28). Nobody gets 0 or tier B by default. A locked result saved before 5D (no snapshot kind) stays official. The actor (`lock.lockedBy`) is `SYSTEM`. `preCloseDeadline` stays as an alias of `autoLockAt`. On `GET /evaluations/approvals`,
`canClosePeriod` is always `false` and `closeBlockers` is empty; both are removed once the client stops reading them.

### 5.1 Lock by hand (decision of 25/12/2026, changes P5Z-01)

`POST /evaluation-periods/{id}/lock`, no body, `evaluation:finalize` at `Branch`. A BM may lock a month, quarter, half-year or year before
`autoLockAt`; a period nobody locks is still locked by the system. Both use the same lock (snapshots, `lock` block, results carried over).
The period is shared by every branch, so any BM may lock it for all of them, but only when every branch is done. This replaces the `All`
scope CP-D01 asked for: the lock leaves nothing unfinished outside the caller's scope.

200: `data` = `{ "periodId": "guid", "status": "LOCKED", "lockedAt": "2027-02-10T09:00:00+07:00", "lockedBy": "NV001" }`. `lockedBy` is the
employee code, also stored in the `lock` block. Refusals, in this order, with nothing saved:

| Status | `errorCode` | When |
| --- | --- | --- |
| 403 | `FORBIDDEN` | No `evaluation:finalize` |
| 404 | `NOT_FOUND` | No such period |
| 409 | `PERIOD_LOCKED` | Already locked or past `autoLockAt`, or another lock won the race |
| 409 | `EVALUATION_PERIOD_INVALID_STATE` | A day or week period; the period has not ended; a child period is not locked (`message` lists them) |
| 409 | `EVALUATION_DISPUTE_PENDING`, `EVALUATION_STALE`, `PERFORMANCE_EVALUATION_INVALID_STATE` | A blocker of section 4, or an approved result not published, in the caller's scope (`message` lists the employees) |
| 409 | `PERFORMANCE_EVALUATION_INVALID_STATE` | The same in another branch (`message` names the units only) |
| 409 | `EVALUATION_PERIOD_INVALID_STATE` | An employee can still appeal: `appealWindowDays` from when the numbers were published (`message` gives the end) |

## 6. Appeals after the lock (P5A-06)

An open appeal can still be decided by whoever holds it (DM, QA or BM), so none stays open for ever; accepting one syncs nothing. The decision is stored as an exception: `isPostLockException: true` on the appeal list and detail. The
locked score, tier, rank, risk event and KPI data stay as they are. A new appeal on a locked period is 409 `PERIOD_LOCKED`.

## 7. Personal page

`GET /evaluations/personal` adds `isPublished`, `isUnpublishedAtLock` and `autoLockAt`. `rankingPosition` / `rankingTotalEmployees` count the
whole department board, not one job title.

## 8. Permissions (P5A-01)

`SYSTEM_ADMIN` loses `evaluation:submit`, `:calibrate`, `:calculate` and `:finalize` (403). Reading and configuration stay. The seed change belongs to 5E.
