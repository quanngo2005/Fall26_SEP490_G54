# Evaluation Final Flow (DM -> BM -> FINAL)

> **Phase 5D (2026-12-22):** the system locks a period on its deadline; `POST /evaluations/approvals/finalize` is removed. Where this file differs from `EVALUATION_LIFECYCLE_CONTRACT.md`, that contract applies (roles, publishing, locking, appeals after the lock).

Status: implemented (2026-11-20). Extends `EVALUATION_CONTRACT.md` (form, my-evaluation) and
`RANKING_BOARD_CONTRACT.md` (ranking screen). Enums are UPPER_SNAKE strings matching PostgreSQL names.

The employee check/confirm step is removed. The DM presses "Hoàn tất" after the period's ranking lock day, and the
evaluation is then sent to the branch manager (BM).

Actors: DM = Department Manager (Trưởng phòng), BM = Branch Manager (Giám đốc chi nhánh), Employee = nhân viên.

## Status model: `performance_evaluation_status`

| Value | Set by | Meaning |
| --- | --- | --- |
| `DRAFT` | DM save (initial) | Draft, being edited by DM |
| `DISPUTED` | Employee appeal | Score frozen until the appeal is resolved; blocks save and send |
| `CALCULATED` | DM "Hoàn tất" (on or after lock day), or BM returns to check | Score locked by DM; the employee is notified (`EVALUATION_CALCULATED`) |
| `SUBMITTED` | BM-side "Gửi Giám đốc chi nhánh" on the ranking board | Sent to BM for approval |
| `FINAL` | BM approval of the calibration (`approvals/{departmentId}/approve`) | Last record; the final tier is real and shown in reports |

Removed: `EMPLOYEE_CHECK`, `EMPLOYEE_CONFIRMED`, `IN_REVIEW`, `APPROVED`. `PerformanceEvaluationStatus` in
`PostgresEnums.cs`, the DB enum (migration `20261120020000_RemoveEmployeeCheckEvaluationStatuses`), and
`frontend/src/app/core/evaluation.models.ts` must match this list exactly.
`IN_REVIEW` of `work_transaction` and `PeriodStatus` is a different enum and is not changed.

## Transitions

| From | To | Actor | Endpoint | Condition |
| --- | --- | --- | --- | --- |
| `DRAFT` | `CALCULATED` | DM | `POST /evaluations/submit` (`isDraft = false`) or `POST /evaluations/ranking-board/bulk-calculate` | `rankingLockDay` reached (`IsRankingLocked`); form has a total score. Skips `DISPUTED`/`SUBMITTED`/`FINAL` in bulk |
| `CALCULATED` | `SUBMITTED` | DM | `POST /evaluations/ranking-board/send-to-director` | Batch for subordinate employees (excluding DM). Blocked by `sendBlockers` |
| `SUBMITTED` | `FINAL` | BM | `POST /evaluations/approvals/{departmentId}/approve`, `POST /evaluations/approvals/publish` | BM approves (`FINAL`), then publishes the branch in one step without locking the period. A published result can no longer be edited or re-published (see `EVALUATION_LIFECYCLE_CONTRACT.md`) |
| any | unchanged (period `LOCKED`) | System | none, on `autoLockAt` | Only published results are official; the others carry `isUnpublishedAtLock` |
| `SUBMITTED` | `CALCULATED` | BM | `POST /evaluations/approvals/{departmentId}/recalibrate` | BM asks for re-check; reason required |
| any | `DISPUTED` | Employee | `POST /submissions/{id}/appeals` or `POST /evaluations/{id}/appeals` | Blocks DM submit/send, BM approve/publish/finalize; restored on withdraw or decision |

- `DRAFT` and `CALCULATED`: the form can be saved through `POST /evaluations/submit` with `isDraft = true`
  (a `CALCULATED` record stays `CALCULATED`).
- `POST /evaluations/submit` on `DISPUTED`, `SUBMITTED` or `FINAL` returns 409 `PERFORMANCE_EVALUATION_INVALID_STATE`
  (for `DISPUTED`: 409 `EVALUATION_DISPUTE_PENDING`).
- Saving a draft is never blocked by the lock day. Only completing (`isDraft = false`) is.

## Lock day

The lock day is `rankingLockDay` of the period (same source as the ranking board `rankingLockDate`).
`POST /evaluations/submit` with `isDraft = false` before the lock day returns 409 `PERIOD_NOT_LOCKED_YET`.
The form returns `canComplete = true` only when the caller can edit and the lock day has passed. The FE shows a
notice (`evaluationForm.completeLockedNotice`) while `canEdit` is true and `canComplete` is false.

## Send to BM gate (`sendBlockers`)

`POST /evaluations/ranking-board/send-to-director` is allowed only when `sendBlockers` is empty.
`sendBlockers` (Vietnamese text) contains:

1. Employees with an open dispute (`DISPUTED`): "Còn N nhân viên đang khiếu nại (Disputed)."
2. Employees not yet `CALCULATED`: "Còn N nhân viên chưa hoàn tất đánh giá (chưa ở trạng thái Calculated)."
3. Employees whose tier was changed from system recommendation without an individual adjustment reason.
4. When BM has configured branch-wide percentage ratios (`GET/PUT /evaluations/approvals/ratio-config`) and the department's `A1`, `A2`, or `A3` percentage exceeds `Target% + DeviationTolerancePercent`, a non-empty `departmentDeviationReason` (meeting `MinReasonLength`) is required.

The time gate of the old flow (lock day + `AppealRejectedHours`) is removed.

## Appeal

- `canAppeal` is true when the remaining appeal days are > 0 and the status is `CALCULATED`, `SUBMITTED` or `FINAL`.
- Filing the appeal does not change the appeal-day calculation.

## Automatic calculation

No background job moves an evaluation's status. Only the period lock is automatic.

## Endpoints in this flow

| Endpoint | Permission | Scope | Actor |
| --- | --- | --- | --- |
| `POST /evaluations/submit` (`isDraft = false`) | `evaluation:submit` | `Dept` | Department Manager |
| `POST /evaluations/ranking-board/send-to-director` | `evaluation:calibrate` | `Dept` | Department Manager (sends the ranking) |
| `POST /evaluations/approvals/{departmentId}/approve` | `evaluation:finalize` | `Branch` | Branch Manager |
| `POST /evaluations/approvals/{departmentId}/recalibrate` | `evaluation:finalize` | `Branch` | Branch Manager |

`evaluation:finalize` at `Branch` is held by `BRANCH_MANAGER`. `DEPT_MANAGER` receives 403 on the approve,
recalibrate endpoints.

Removed endpoints (not present in the controller): `POST /evaluations/send-to-employee`,
`POST /evaluations/personal/confirm`, `POST /evaluations/personal/acknowledge`, `POST /evaluations/lock-score`.
The BLL methods `SubmitEvaluationToBranchAsync` and `ReturnEvaluationToCalculatedAsync` (`EvaluationService.cs`) have no
controller route; they are not reachable over HTTP and are left unchanged (out of scope, see the report).

## Notifications

| Event | Recipient | Type |
| --- | --- | --- |
| `DRAFT` -> `CALCULATED` | Employee (`IMPORTANT`) | `EVALUATION_CALCULATED`, `relatedType = EVALUATION_PERIOD` |

See `NOTIFICATION_CONTRACT.md` for the other evaluation notifications.
