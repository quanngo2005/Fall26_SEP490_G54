# Business objectives

Status: backend implemented (no frontend client yet). Routes use the backend origin, no API prefix; all
responses use `ApiResponse<T>`. `GET /business-objectives` also feeds the objective dropdown of the campaign plan form
(`CAMPAIGN_CONTRACT.md`); it used to be an action of `CampaignController` and is now served by `BusinessObjectivesController`.

## Authorization

| Operation | Policy |
| --- | --- |
| `GET` endpoints | permission `objective:read`, scope `Dept` or wider |
| `POST`, `PUT`, `DELETE` | permission `objective:manage`, scope `All` |

Seeded grants (migration `AddObjectiveWeightAndKpiRequestApproval`): `objective:read` to BRANCH_MANAGER (`Branch`),
DEPT_MANAGER (`Dept`); `objective:manage` to BRANCH_MANAGER. SYSTEM_ADMIN holds the permissions explicitly (no role skips the permission check).
401 when unauthenticated, 403 when the permission is missing.

Read scope: an objective belongs to the branch (it has no department column), so every scope from `Dept` up reads **every**
objective, not only the ones with a target in the caller's department. This keeps the campaign dropdown showing a new
objective that has no target yet. The service rejects a caller whose effective `objective:read` is below `Dept` (or
missing) with 403, for the list and the detail alike.

## Endpoints

| Method | Route | Body | Success |
| --- | --- | --- | --- |
| GET | `/business-objectives` | query `keyword`, `status`, `branchId` | 200 `BusinessObjective[]` |
| GET | `/business-objectives/{id}` | — | 200 `BusinessObjectiveDetail` (403, 404) |
| POST | `/business-objectives` | `BusinessObjectiveSave` | 201 `BusinessObjective`, `Location` header |
| PUT | `/business-objectives/{id}` | `BusinessObjectiveSave` (full replacement) | 200 `BusinessObjective` (400, 404, 409) |
| DELETE | `/business-objectives/{id}` | — | 200 (404, 409 `BUSINESS_OBJECTIVE_IN_USE`) |

The list is not paged and is ordered by `code`. `keyword` matches code or name, case-insensitively (a part of the text is enough). Without `status` the list leaves out
`CANCELLED` objectives (the campaign dropdown rule). `status` is UPPER_SNAKE (`DRAFT | ACTIVE | CLOSED | CANCELLED`),
parsed with `EnumApiFormat.ParseEnum()`; an unknown value or an ordinal is 400 `VALIDATION_ERROR`.

`BusinessObjective`: `id`, `parentObjectiveId` (nullable), `code`, `name`, `description` (nullable), `startDate`,
`endDate` (`YYYY-MM-DD`), `status`, `updatedAt`, `branchId` (nullable — `null` means HQ shared), `branchCode` (nullable), `branchName` (nullable).

`BusinessObjectiveDetail`: `objective` (a `BusinessObjective`), `usage` (`kpiCount`, `targetCount`, `campaignCount`,
`childObjectiveCount`) and `kpis[]`
(`kpiDefinitionId`, `kpiCode`, `kpiName`, `unit`, the KPIs linked through `/business-objectives/{id}/kpis`).

`BusinessObjectiveSave`: `code` (optional on `POST`, auto-generated as `OBJ-{startDate.Year}-{NNN}` when omitted/blank; required on `PUT`), `name` (required), `description` (nullable), `startDate`, `endDate`
(required), `parentObjectiveId` (nullable), `branchId` (nullable — active `BRANCH` department id; inherits parent's `branchId` if omitted on child). The status is not client-supplied.

## Rules

- `name` is trimmed, required and limited to the length of its database column; `code` is trimmed and limited to its database column length (optional on `POST` — generated sequentially per `startDate` year as `OBJ-{YYYY}-{NNN}` when blank; required on `PUT`). The validation message states the real limits. A duplicate explicit `code` is 409 `CONFLICT` (also when two requests race: the unique index is caught).
- `endDate` must not be before `startDate` (400).
- `parentObjectiveId` must exist (404) and must not be the objective itself or one of its descendants (400).
- A new objective is created `ACTIVE`. There is no endpoint that changes the status (no use case asks for one).
- `PUT` is allowed only while the objective is `DRAFT` or `ACTIVE`; a `CLOSED` or `CANCELLED` objective is 409.
- `DELETE` removes the objective only when nothing references it: no linked KPI, target, campaign or child objective.
  Otherwise 409 `BUSINESS_OBJECTIVE_IN_USE`; a reference added between the check and the delete is caught as the same 409.
## Not covered

- Changes of an objective are written to `audit_logs` by the database change interceptor; there is no separate endpoint.
- Linking KPIs uses `POST /business-objectives/{objectiveId}/kpis` with `{ "kpiDefinitionId": "<guid>" }` and unlinking uses `DELETE /business-objectives/{objectiveId}/kpis/{kpiDefinitionId}`. Both require `objective:manage` scope `All`. Only ACTIVE KPIs can be linked. A duplicate, including a concurrent duplicate, returns 409. Unlinking a KPI used by an effective work-type mapping in a RUNNING campaign of this objective returns 409 `OBJECTIVE_KPI_IN_USE_BY_RUNNING_CAMPAIGN`; other KPI links can still be removed. Dates are evaluated in UTC+7.
- Updates do not check for concurrent edits (last write wins).
