# Work type detail

## Flow 1 contract

Read DTOs expose `updatedAt` as an ISO timestamp; `PUT` accepts optional `expectedUpdatedAt`. A stale supplied timestamp returns 409 `WORK_TYPE_STALE` after locking the work type. A KPI can occur in multiple non-overlapping effective intervals, identified by `(kpiDefinitionId, effectiveFrom)`. Expired intervals are retained; changes to current intervals preserve history and future intervals may be cancelled. Dates use Vietnam business time (UTC+7).

With no product code, administrators can edit multipliers. Assigning or changing a product code sets current and future product mappings to 1.0 from the change date (or their start date, whichever is later), preserving earlier history. Removing the code preserves the existing values. While the code is unchanged, direct multiplier changes are rejected. Existing deployed product values remain intact until a change is requested and approved.

`POST /work-types/{workTypeId}/multiplier-requests` requires `work-type:manage` at `All` and accepts `{ "kpiDefinitionId": "<guid>", "effectiveFrom": "YYYY-MM-DD", "proposedMultiplier": 1.25 }`; it returns 201 and the request. Multipliers range from 0.0001 to 10 with at most four decimal places. `GET` on this resource returns the work type's request history to a manager or approver. `GET /work-types/multiplier-requests?status=PENDING_APPROVAL` returns the approval queue to an approver. `POST /work-types/{workTypeId}/multiplier-requests/{requestId}/approve` has no body; `/reject` requires `{ "reason": "..." }`. Decisions require `work-type:approve` at `All` and return 200 and the request. Requests expose their IDs, product code, original effective interval and multiplier, proposed multiplier, `PENDING_APPROVAL | APPROVED | REJECTED | CANCELLED` status, reason, submitter and decision actor/timestamps. Errors: 400 invalid body, 403 permission, 404 resource mismatch and 409 duplicate pending request, stale state or conflicting configuration.

Mutations and decisions serialize on the work type row in PostgreSQL. Changing or removing a product code cancels pending requests in the same transaction. Approval compares the original code, interval and multiplier and applies the new value from the later of approval day and original start, splitting the interval where required. A work type with request history cannot be deleted; archive it instead. Recorded result snapshots do not change.

Status: backend implemented. Typed client: `frontend/src/app/core/work-type.service.ts`. Routes use the
backend origin, no API prefix; all responses use `ApiResponse<T>`.

Frontend screens using this contract:

- `/work-type-detail[/:id]`: read-only detail (uses `GET /work-types`, `GET /work-types/{id}`).
- `/work-types` (SCR-CFG-02, admin route guard): list, detail drawer, and create/edit forms
  (SCR-CFG-02-M1/M2), opened from the admin sidebar item `workTypes` (see `SIDEBAR_CONFIGURATION_CONTRACT.md`;
  `/work-types` is in the route allowlist). Uses `GET /work-types`, `GET /work-types/kpis` (KPI filter and
  result unit), `POST /work-types`, `PUT /work-types/{id}`, `PATCH /work-types/{id}/status`
  (activate / deactivate), `GET /job-positions`, `GET /job-positions/{id}/work-types`,
  `POST /job-positions/{id}/work-types`, `DELETE /job-positions/{id}/work-types/{workTypeId}`
  (job position tabs, badges, and assignment, see `JOB_POSITION_CONTRACT.md`), and
  `GET /works?workTypeId=&status=` (open / completed work counts, see `WORK_CONTRACT.md`).

## Authorization

| Endpoint | Permission |
|---|---|
| `GET /work-types`, `GET /work-types/{id}`, `GET /work-types/kpis` (also `GET /kpis`) | `[Authorize]` only (any authenticated account) |
| `GET /work-types/summary` | `organization:read`, scope `Dept` or higher |
| `POST /work-types`, `PUT /work-types/{id}`, `PATCH /work-types/{id}/status`, `DELETE /work-types/{id}`, `POST /work-types/{id}/positions/{jobPositionId}`, `DELETE /work-types/{id}/positions/{jobPositionId}` | `work-type:manage`, scope `All` |
| `GET /job-positions/{id}/work-types` | `organization:read`, scope `Dept` or higher |
| `POST /job-positions/{id}/work-types`, `DELETE /job-positions/{id}/work-types/{workTypeId}` | `organization:read` + `job-position:manage`, scope `Dept` or higher |

`work-type:manage` is granted to `SYSTEM_ADMIN` at `All` (migration `ConsolidateRoles`, GB-742); no other role holds it.

## Endpoints

### `GET /work-types`

Query: `keyword` (matches `code`, `name`, `description`, or `productCode` via PostgreSQL `ILike`),
`status` (`ACTIVE | INACTIVE | ARCHIVED`), `kpiDefinitionId` (`Guid?`), `jobPositionId` (`Guid?`,
matches active non-`DEV_ADMIN` positions), `unassignedOnly` (`bool?`, mutually exclusive with
`jobPositionId` — combining both returns `400 VALIDATION_ERROR`), `sortBy` (`code` [default] |
`name` | `openWorksCount` | `status`; unknown → `400 VALIDATION_ERROR`), `sortDir` (`asc` [default] |
`desc`; unknown → `400 VALIDATION_ERROR`), `page` (default 1), `pageSize` (default 20, clamped
1..100). `data`: `PagedResult<WorkTypeDetail>`.

### `GET /work-types/summary`

Requires `organization:read` (`Dept` or higher). Optional query: `status`
(`ACTIVE | INACTIVE | ARCHIVED`; unknown → `400 VALIDATION_ERROR`). Returns `ApiResponse<WorkTypeSummary>`:

```json
{
  "totalCount": 21,
  "activeCount": 21,
  "unassignedCount": 4,
  "filteredTotalCount": 21,
  "filteredUnassignedCount": 4
}
```

`unassignedCount` and `filteredUnassignedCount` count work types that have no active, non-`DEV_ADMIN`
job position mapped via `job_position_work_type`.

### `GET /work-types/kpis`

`data`: array of `{ id, code, name, unit }` (KPI options with their result unit).

### `GET /work-types/{id}`

404 `NOT_FOUND` for an unknown id. `data`: `WorkTypeDetail`.

```json
{
  "id": "5eed0000-0000-0000-000c-000000000002",
  "code": "HUY_DONG",
  "name": "Huy động tiền gửi",
  "description": null,
  "productCode": null,
  "workflowDefinitionId": "5eed0000-0000-0000-000d-000000000001",
  "workflowName": "Quy trình huy động",
  "status": "ACTIVE",
  "createdAt": "2026-01-01T00:00:00+00:00",
  "openWorksCount": 0,
  "positions": [
    {
      "id": "5eed0000-0000-0000-000a-000000000001",
      "code": "SALES",
      "title": "RM Khách hàng cá nhân"
    }
  ],
  "kpis": [
    {
      "kpiDefinitionId": "5eed0000-0000-0000-0005-000000000001",
      "kpiCode": "HDV",
      "kpiName": "Huy động vốn",
      "isRequired": true,
      "multiplier": 1.0,
      "effectiveFrom": "2026-01-01",
      "effectiveTo": null,
      "unit": "tỷ VND",
      "aggregationType": "SUM"
    }
  ]
}
```

`description`, `productCode` and `kpis[].effectiveTo` are nullable (`null` end date = no end, `null`
product code = not matched to any product). Date-only values are `YYYY-MM-DD`. The mapping state
shown in the UI (current / upcoming / expired) is derived from `effectiveFrom`/`effectiveTo` against
today's date in Vietnam (UTC+7); it is not a wire field. `kpis[].unit` and `kpis[].aggregationType`
(`SUM | RATIO | AVG | NO_AGGREGATION | BALANCE`) describe the KPI definition; the campaign plan form uses them to name the
target's unit and to warn when the product has no `SUM` KPI.

### `POST /work-types`

Creates a new work type with status `ACTIVE` and its KPI mappings. Requires `work-type:manage` (`All`).

Body (`CreateWorkTypeDto`):

```json
{
  "code": "HUY_DONG",
  "name": "Huy động tiền gửi",
  "description": null,
  "productCode": null,
  "kpis": [
    {
      "kpiDefinitionId": "5eed0000-0000-0000-0005-000000000001",
      "isRequired": true,
      "multiplier": 1.0,
      "effectiveFrom": "2026-01-01",
      "effectiveTo": null
    }
  ]
}
```

Field rules:

- `code`: required, trimmed, max 50 chars. Must be unique across all work types.
- `name`: required, trimmed, max 200 chars.
- `description`: optional, max 2000 chars; blank/whitespace is saved as `null`.
- `productCode`: optional, max 50 chars; trimmed, blank/whitespace is saved as `null`. Non-null values must be unique across all work types.
- `kpis`: list of KPI mappings (may be empty `[]`):
  - `kpiDefinitionId`: required GUID of an existing `ACTIVE` KPI definition; repeated KPI IDs are allowed for non-overlapping intervals.
  - `isRequired`: boolean.
  - `multiplier`: decimal in `(0, 10]` (range `0.0001`–`10`, default `1`).
  - `effectiveFrom`: required date (`YYYY-MM-DD`).
  - `effectiveTo`: optional nullable date (`YYYY-MM-DD`, `null` = no end date); when present, must be `>= effectiveFrom`.

Responses:

- `201 Created` with `Location` pointing to `GET /work-types/{id}` and `data`: `WorkTypeDetail`.
- `400 VALIDATION_ERROR`: invalid/missing fields, `multiplier` out of range, empty/inactive `kpiDefinitionId`, overlapping intervals for the same KPI, or `effectiveTo < effectiveFrom`.
- `403 FORBIDDEN`: caller lacks `work-type:manage` (`All`).
- `409 CONFLICT`: duplicate `code` or duplicate non-null `productCode`.

### `PUT /work-types/{id}`

Updates a work type and reconciles its KPI mappings, retaining expired history and unchanged IDs. Requires `work-type:manage` (`All`).

Body (`UpdateWorkTypeDto`): same shape and field rules as `POST /work-types`, plus optional `expectedUpdatedAt` from the latest detail response.

Responses:

- `200 OK` with `data`: updated `WorkTypeDetail`.
- `400 VALIDATION_ERROR`: same validation rules as `POST /work-types`, including overlapping intervals.
- `403 FORBIDDEN`: caller lacks `work-type:manage` (`All`).
- `404 NOT_FOUND`: unknown `id`.
- `409 CONFLICT`: duplicate `code`, duplicate non-null `productCode`, a stale `expectedUpdatedAt`, or a prohibited direct change to a product multiplier.

### `PATCH /work-types/{id}/status`

Body `{ "status": "ACTIVE" | "INACTIVE" | "ARCHIVED" }`. 200 `ApiResponse` (the client only checks
`success`). 403 without `work-type:manage`, 404 `NOT_FOUND` for unknown `id`, 400 `VALIDATION_ERROR` for a
blank or unknown value (see "Enum API format").

### Work-Type Position Assignments (`WorkTypeController`, for `SYSTEM_ADMIN`)

- `POST /work-types/{id}/positions/{jobPositionId}`: requires `work-type:manage` (`All`). Delegates to
  `IJobPositionService.AssignWorkTypeAsync` with the same validation/conflict rules. Returns `201 Created`
  with `ApiResponse<JobPositionDetailDto>` (`status: 201`), `400 VALIDATION_ERROR`, `403 FORBIDDEN`,
  `404 NOT_FOUND`, or `409 CONFLICT`.
- `DELETE /work-types/{id}/positions/{jobPositionId}`: requires `work-type:manage` (`All`). Delegates to
  `IJobPositionService.RemoveWorkTypeAsync`. Returns `200 OK` with `ApiResponse<JobPositionDetailDto>`,
  `403 FORBIDDEN`, or `404 NOT_FOUND`.

### Job Position Assignments (`JobPositionsController`)

See `JOB_POSITION_CONTRACT.md` for full payload shapes and role grants (`job-position:manage` is granted to
`BRANCH_MANAGER` and `DEPT_MANAGER`; `SYSTEM_ADMIN` does not hold it unless granted `FULL_ACCESS`).

- `GET /job-positions/{id}/work-types`: returns `200 OK` with `data`: `JobPositionWorkType[]` (only `ACTIVE`
  work types ordered by `code`); `404 NOT_FOUND` if the position `id` is unknown.
- `POST /job-positions/{id}/work-types`: body `{ "workTypeId": "<guid>" }`. Assigns an `ACTIVE` work type to
  the position. Returns `201 Created` with `data`: `JobPositionDetail`; `400 VALIDATION_ERROR` if `workTypeId`
  is empty, unknown, or not `ACTIVE`; `403 FORBIDDEN` without `job-position:manage`; `404 NOT_FOUND` if
  position `id` is unknown; `409 CONFLICT` if already assigned.
- `DELETE /job-positions/{id}/work-types/{workTypeId}`: removes the assignment link. Returns `200 OK` with
  `data`: `JobPositionDetail`; `403 FORBIDDEN` without `job-position:manage`; `404 NOT_FOUND` if position
  `id` is unknown or `workTypeId` is not assigned to that position.

### Product code (BR-48 Task Multiplier)

`productCode` (max 50 chars, trimmed, blank saved as `null`) identifies the product this work type
represents (e.g. a credit card tier). At most one ACTIVE/INACTIVE/ARCHIVED work type may hold a given
non-null `productCode`; a second `POST`/`PUT` with the same code returns 409 `CONFLICT` (checked
up front and on the unique-index violation, mirroring the duplicate `code` check).

`kpis[].multiplier` (`decimal(6,4)`, default `1.0`, must be `> 0` and `<= 10`) is the per-mapping
weight applied when a verified result is recorded for that KPI during the mapping's effective window
(`VerifiedResultRecorder`, see `SUBMISSION_VERIFICATION_KPI_RESULT_CONTRACT.md`). A value outside
`(0, 10]` is 400 `VALIDATION_ERROR`.

The transaction matcher (BR-09, not built yet) must require
`ImportedTransaction.product == WorkType.productCode`; a mismatch is Not Matched and does not
auto-approve.

## Enum API format

`status` ∈ `ACTIVE | INACTIVE | ARCHIVED` (UPPER_SNAKE string, the `RecordStatus` PostgreSQL names).

Responses are produced with `EnumApiFormat.ToEnumString()`. The `status` query filter and the
`PATCH /work-types/{id}/status` body are parsed with `EnumApiFormat.ParseEnum()` (case-insensitive); a
blank value on the PATCH, an unknown value, or an ordinal such as `1` is 400 `VALIDATION_ERROR`.
Ordinals (which used to start at 1) are no longer accepted. The client reads the string as-is, with no
adapter.

## Derived and not available values

The screens show these values without a separate per-row lookup where returned by `/work-types`:

- **Job positions (`positions`):** included on `GET /work-types` and `GET /work-types/{id}` as active,
  non-`DEV_ADMIN` positions mapped via `job_position_work_type`, ordered by `title`, then `code`.
- **Open works (`openWorksCount`):** included on `GET /work-types` and `GET /work-types/{id}`, counting
  works whose status is in `WorkStatusGroups.Open`.
- **Result unit:** the `unit` of the work type's first KPI in `GET /work-types/kpis`.
- **Transaction / CIF code:** "Required" when the work type has a `productCode` or a required KPI, otherwise
  "None". This is a display rule, not a backend field.
- **Completed works:** `totalCount` of `GET /works?workTypeId=&status=` when the drawer falls back to
  fetching usage separately (when `openWorksCount` is omitted).
- **Created by / last modified:** no endpoint or field. The list shows `createdAt` only (labelled "Created"),
  and the drawer history shows the creation time only.
- A "certified/ready" configuration status has no endpoint or field and is not rendered.
