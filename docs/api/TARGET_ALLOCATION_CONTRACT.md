# Target Allocation API Contract

Branch Manager allocates yearly KPI targets: Branch-Year (Excel import) -> Department-Year -> Department-Quarter -> auto Month/Week/Day.
Permission: `target:manage` (SYSTEM_ADMIN = All, DEPT_MANAGER = Department). All responses use the `ApiResponse` envelope.

> **Removed 15/12/2026** (no screen called them after the old target overview was deleted): `PUT …/{branchYearId}/quarter-split`
> and `…/quarter-split/adjust`, `GET`/`PUT …/{branchYearId}/kpis/{kpiId}/allocation` and `…/allocation/adjust`,
> `GET`/`PUT …/{deptYearId}/employee-allocation`, `GET …/{deptYearId}/employee-allocations`, `GET …/{branchYearId}/progress`,
> `PUT …/{branchYearId}/departments`, `PUT …/{deptYearId}/quarters`, `POST …/{deptYearId}/confirm`, `GET …/tree`, and
> `POST /target-suggestions/{year}`. The BM edits through the year plan and its versions, the DM through the employee
> plan (re-split, transfer, adjust, change requests). Sections below that describe them are history.

## Phase 1: year target import

`POST /target-assignments/import` (the old 2-column `col A = KPI name / col B = value` parser) is **replaced** by
the stateless preview/commit flow below (same shape as the Employee import, docs/api/DATA_IMPORT_CONTRACT.md:
nothing is stored between the two calls; commit re-uploads the file and re-validates it), which reads the real `KPI Năm-Quý` sheet (header on row 4, `Mã KPI`/`Năm {year}`
columns, Q1-Q4 ratios). See `docs/design/BRANCH_YEAR_KPI_IMPORT_DESIGN.md` for the full rule set (V1-V14).

| Method | Path | Body | Success |
|---|---|---|---|
| `GET` | `/target-assignments/import/template?branchId&year` | none | 200, `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` |
| `POST` | `/target-assignments/import/preview?branchId&year` | multipart `file` (.xlsx, max 10 MB, max 500 data rows) | 200 |
| `POST` | `/target-assignments/import/commit?branchId&year` | multipart `file` (the same file as the preview), optional `removeKpisNotInFile` (`true` / `false`, default `false`) | 201 |
| `GET` | `/target-assignments/setup?branchId&year` | none | 200 (phase 1 returns the step-1 state) |

### File layout (year = the query parameter)

Sheet named `KPI Năm-Quý *` (first sheet if none matches). Header row is found by scanning rows 1-10 for a cell
`Mã KPI`; columns are matched by header text, not fixed letters: `Mã KPI`, `Tên KPI`, `Đơn vị`, `Chiều`, `Trọng số`,
`Năm {year-1}`, `Năm {year}`, `Q1`..`Q4`, `Tổng hợp`. Row 2 holds quarter ratios above `Q1`..`Q4`. An optional
`Mã chi nhánh` cell (`G2`) is checked against `branchId` when present. A data row is one whose `Mã KPI` matches
`^KPI_[A-Z0-9_]+$`; group/total/note rows are skipped. Formula cells use the file's cached value only (never
recalculated); a needed cell with no cache is a row error (`TARGET_IMPORT_FORMULA_NOT_CALCULATED`).

The downloaded template is read too: its `Chỉ tiêu` column is the one under the `Năm {year}` band of the row above. A `%`
KPI takes 0-100; a cell shown as a percent (98%) is read as 98. A row with a code and no number is `NOT_ASSIGNED`:
neither valid nor invalid, never written. A file with a `Mã KPI` header but no column for the year (the template of another
year) is 400 `TARGET_IMPORT_YEAR_COLUMN_MISSING`; `IMPORT_TEMPLATE_INVALID` is for a file with no `Mã KPI` header.
The template of a later year is refused with the same `TARGET_IMPORT_YEAR_COLUMN_MISSING`: it shows this year only as history. A year
number written `-` needs all of Q1-Q4, else the row is an error (`TARGET_IMPORT_INVALID_VALUE`). A year with no period yet can be previewed; committing needs the period (404).

A target of a KPI in `%` is 0 to 100 and one in `điểm/5` is 0 to 5, in the file and when typed (`year-plan/cells`, version cells, `employee-plan/cells`, adjustments: 400 above).

### `POST /import/preview?branchId&year`

Request: multipart `file`. Response `data`:

```json
{
  "fileName": "KPI_Chi_nhanh_2026.xlsx",
  "branchId": "guid",
  "year": 2026,
  "summary": { "total": 28, "valid": 27, "invalid": 1, "create": 10, "update": 15, "unchanged": 2, "notAssigned": 0, "overwritten": 12 },
  "quarterRatios": { "q1": 0.22, "q2": 0.24, "q3": 0.25, "q4": 0.29 },
  "kpisNotInFile": [ { "kpiCode": "KPI_X", "kpiName": "...", "hasTypedNumbers": false } ],
  "rows": [
    {
      "rowNumber": 6,
      "kpiCode": "KPI_NFI",
      "kpiName": "Thu nhập thuần từ dịch vụ (NFI)",
      "unit": "VND",
      "value": 6000000000,
      "previousYearValue": 6000000000,
      "delta": 0,
      "deltaPercent": 0,
      "action": "CREATE",
      "errors": [ { "column": "Năm 2026", "code": "TARGET_IMPORT_INVALID_VALUE", "message": "..." } ],
      "warnings": [ { "column": "Trọng số", "code": "TARGET_IMPORT_PREV_YEAR_MISMATCH", "message": "..." } ]
    }
  ]
}
```

`action` is one of `CREATE`, `UPDATE`, `UNCHANGED`, `NOT_ASSIGNED`, `INVALID`. A row with any entry in `errors` always has
`action = INVALID` and is excluded from commit (R8).

`summary.overwritten` (23/12/2026) counts the KPIs whose number in the plan is replaced by a different one; `update` also counts
the KPIs of the plan that had no number yet.

`kpisNotInFile` lists the KPIs of the plan the file gives no number for: absent, or a `NOT_ASSIGNED` row. A KPI whose row has
an error is in the file. `hasTypedNumbers` (bool, 22/12/2026) is true when removing the KPI would lose what people entered: a
typed branch number, quarter or month, or any department number (a proposed one too). A branch number that is only proposed or
imported gives false.

### `POST /import/commit?branchId&year`

Request: multipart `file`, the same workbook the preview used, and the optional form field `removeKpisNotInFile`. The file is read and validated again against the current
DB state, so commit writes exactly what it checked; the AuditLog entry and the Branch-Year rows are written in one
transaction. 0 valid rows -> 422 `TARGET_IMPORT_NO_VALID_ROWS`, nothing written. Response `data`: `TargetImportResultDto`
(`branchId`, `year`, `targets: TargetNodeDto[]`) plus `committed`, `skipped`, and `needsReview` (true when any
DRAFT child row was marked `NEEDS_REVIEW: re-imported`, G6). 201 on success.

What a commit does to the numbers already in the DRAFT plan (22/12/2026):

- Every valid number of the file becomes the branch number with source `IMPORTED`, also when it equals the stored one
  (still counted `UNCHANGED`). It is then an assigned number, see "Assigned numbers" under "Year plan".
- A KPI of `kpisNotInFile` whose branch number is `SUGGESTED` loses that number (the KPI stays, not entered). A typed or
  imported number stays.
- When a branch number changes or is cleared, the `SUGGESTED` department year numbers under it are cleared with their quarters and
  months, the same way as `value: null` in `PUT /year-plan/cells`: the department keeps the KPI. Typed ones stay.
- `removeKpisNotInFile=true` takes every KPI of `kpisNotInFile` out of the plan with everything below it, whatever its
  source, like `remove` in `PUT /year-plan/kpis`. A KPI whose row has an error is never removed or cleared.

### `GET /import/template?branchId&year`

Workbook `Mau-nhap-chi-tieu-{year}.xlsx` with two sheets (21/12/2026; it replaces the sheet with the department numbers):

- `Nhập chỉ tiêu`, the sheet that is read. Every ACTIVE KPI is listed; only `Mã KPI` and the `Chỉ tiêu` under the
  `Năm {year}` band can be typed (filled only with the branch numbers that were imported, never with a proposed or typed one). Name, unit, formula,
  target / actual / % reached of the two years before, the change against last year's actual and a check are formulas
  looking the code up in the second sheet. A KPI left without a number is not given to the branch. Codes removed from
  the list are shown beside it.
- `Từ điển KPI`, read only: every ACTIVE, INACTIVE or ARCHIVED KPI with its formula (`kpi_definition.formula`, a text by
  aggregation type when empty), how it is shared between departments, direction, definition and the past numbers.

Money is typed in `triệu VND`. Percent KPIs are in percentage points (98 for 98%). Excel must have saved the file: the
look-ups have no value before that (`TARGET_IMPORT_FORMULA_NOT_CALCULATED`).

### `GET /setup?branchId&year`

Phase 1 response: `{ "hasBranchYear": bool, "importedAt": "ISO or null", "rowCount": int, "step": "IMPORT" }`.
Phase 2 extends the same route with the wizard state and completion counts (G19), see below. Both phases are implemented
by `TargetSetupService`; `step` and the counts are always returned.

## Phase 2: Quarter split, department allocation and publish (SCR-STRAT-04, 04-D1)

All routes require permission `target:manage` and department scope check via `DepartmentAccessGuard`. All responses use the `ApiResponse` envelope.

| Method | Path | Body | Success |
|---|---|---|---|
| `POST` | `/target-assignments/{branchYearId}/publish` | none | 200 |

### `GET /target-assignments/setup?branchId&year` (updated)

Phase 2 extends the response with wizard state and per-KPI status:

```json
{
  "branchYearId": "guid or null (anchor for the quarter-split / allocation / publish routes)",
  "hasBranchYear": true,
  "importedAt": "2026-11-03T08:30:12Z",
  "rowCount": 28,
  "step": "ALLOCATE",
  "status": "DRAFT",
  "quarters": {
    "done": 26,
    "total": 28
  },
  "allocation": {
    "done": 24,
    "total": 28
  },
  "canPublish": false,
  "blockers": [
    { "kpiId": "guid", "kpiCode": "KPI_X", "kpiName": "..." }
  ]
}
```

`step` is one of: `IMPORT` (no branch-year), `QUARTER` (branch-year exists, quarters incomplete), `ALLOCATE` (quarters done, allocation incomplete), `PUBLISH` (all ready), `PUBLISHED` (already published).

`quarters` and `allocation` count every SUM, AVG and RATIO KPI (D4, see "Year plan"): AVG/RATIO quarters equal the year value, and an AVG/RATIO KPI is allocated when every staffed department has its own number (no total to match; done when no department is staffed). NO_AGGREGATION KPIs keep one branch-wide value. A KPI picked in the year plan without a branch number is a blocker. The per-KPI allocation endpoints below still accept SUM KPIs only.

### `GET /{branchYearId}/quarter-split`

Response `data`:

```json
{
  "branchYearId": "guid",
  "year": 2026,
  "status": "DRAFT",
  "importedAt": "2026-11-03T08:30:12Z",
  "fileRatios": { "q1": 0.22, "q2": 0.24, "q3": 0.25, "q4": 0.29 },
  "quarters": [
    { "periodId": "guid", "quarter": 1, "locked": false }
  ],
  "rows": [
    {
      "kpiId": "guid",
      "kpiCode": "KPI_NFI",
      "kpiName": "Thu nhập thuần từ dịch vụ (NFI)",
      "unit": "VND",
      "groupCode": "TAI_CHINH",
      "groupName": "Tài chính & thu nhập",
      "aggregationType": "SUM",
      "isRatio": false,
      "yearValue": 6000000000,
      "q1": 1320000000,
      "q2": 1440000000,
      "q3": 1500000000,
      "q4": null,
      "previousYearValue": 5400000000,
      "previousYear": { "q1": 1100000000, "q2": 1200000000, "q3": 1300000000, "q4": 1400000000 },
      "previousYearActual": { "q1": 1050000000, "q2": 1180000000, "q3": 1290000000, "q4": 1410000000 },
      "sum": 4260000000,
      "diff": 1740000000,
      "matched": false
    }
  ]
}
```

- Rows are ordered by `groupCode`, then `kpiCode`.
- `q1`..`q4` are `null` when that quarter has not been split yet (all four `null` = "chưa chia"); `sum` treats `null` as 0.
- `aggregationType` is the KPI's wire value (`SUM`, `AVG`, `RATIO`, `NO_AGGREGATION`).
- `isRatio: true` for every non-`SUM` KPI (`AVG`, `RATIO`, `NO_AGGREGATION`): the value applies to each quarter
  unchanged, so `q1`..`q4` = `yearValue`, `sum` = `yearValue`, `diff` = 0, `matched` = true, and the row is read-only.
- Non-`SUM` KPIs need no split: `GET /setup` counts their quarters as done, and quarter save, allocation save and
  publish create or reset their branch-quarter rows to the year value.
- `previousYearValue`: last year's branch-year target for this KPI (ACTIVE), or `null` when there is none.
- `previousYear`: last year's branch-quarter targets, or `null` when last year had no quarter split.
- `previousYearActual`: last year's branch ACTUAL results per quarter (sum of VALID `ActualProgress.value` for this
  branch's KPI, grouped by quarter), or `null` when the KPI is not `SUM`-aggregated (ratio/read-only rows never get
  a suggestion from actuals), there is no previous year, or all four quarters are 0/absent.

### `PUT /{branchYearId}/quarter-split`

Request body: `{ "rows": [{ "kpiId": "guid", "q1": 1500000, "q2": 1500000, "q3": 1500000, "q4": 1500000 }] }` (`SUM` KPIs; rows for other KPIs are ignored and their quarters are auto-filled with the year value).

Response: same as GET. Validation:
- Quarters already finished (EndDate < today) or LOCKED/CLOSED are read-only (409 `PERIOD_LOCKED`).
- Σ quarters must equal year exactly (422 `TARGET_QUARTER_SUM_MISMATCH`).
- Branch-year must be DRAFT (409 `TARGET_INVALID_STATE`).

### `GET /{branchYearId}/kpis/{kpiId}/allocation`

Response `data`:

```json
{
  "kpiId": "guid",
  "kpiName": "Tiền gửi - giới thiệu",
  "unit": "triệu VND",
  "workType": "TELLER",
  "branch": {
    "year": 1500000000,
    "q1": 330000000,
    "q2": 360000000,
    "q3": 375000000,
    "q4": 435000000
  },
  "departments": [
    {
      "departmentId": "guid",
      "departmentName": "Phòng Giao dịch",
      "headcount": 14,
      "year": 1200000000,
      "q1": 264000000,
      "q2": 288000000,
      "q3": 300000000,
      "q4": 348000000,
      "previousYear": 1100000000,
      "previousYearActual": 1050000000,
      "matched": true
    }
  ],
  "totals": {
    "year": 1480000000,
    "q1": 325600000,
    "q2": 355200000,
    "q3": 370000000,
    "q4": 429200000
  },
  "remaining": {
    "year": 20000000,
    "q1": 4400000,
    "q2": 4800000,
    "q3": 5000000,
    "q4": 5800000
  },
  "hiddenDepartments": [
    { "departmentId": "guid", "departmentName": "Phòng KHCN", "reason": "no_headcount" }
  ]
}
```

`headcount` counts active eligible employees assigned directly to the department or to its descendant teams.
An employee is eligible when their job position is linked to the KPI, including managers with that link. For positions
with zero KPI links, eligibility falls back to a work-type mapping effective at the start of the target year.
These rules also apply to suggestions. `hiddenDepartments` lists departments with zero eligible employees.
Tier 2 allocation rows represent departments.

Department row fields:
- `previousYear`: the department's last year `ACTIVE` target for this KPI, or `null` when it had none.
- `previousYearActual`: the department's last year ACTUAL result for this KPI — sum of VALID `ActualProgress.value`
  over every descendant assignment (quarter/team/employee splits) under the department's previous-year row — so the
  frontend can suggest a split by last year's actual results instead of its target. `null` when the department had
  no previous-year row or no VALID actuals.
- `deptYearId`: the department-year row's own id, or `null` when this department has no dept-year row yet (tier 2
  not yet saved/published for it). This is the Phase 3 anchor for `GET/PUT .../employee-allocation` and
  `POST .../publish-employees` — the frontend reaches tier-3 data for a department/KPI from this row directly,
  without a second lookup (W2/W8).

### `GET /{branchYearId}/allocations`

Bulk per-KPI allocation grid for the matrix view: one call returns every allocatable KPI of the branch-year instead
of one `GET /{branchYearId}/kpis/{kpiId}/allocation` call per KPI.

Response `data`: a JSON array of the same per-KPI object documented above for `GET /{branchYearId}/kpis/{kpiId}/allocation`
(each entry is exactly the per-KPI `GET` response shape), ordered the same way as quarter-split rows (KPI group code,
then KPI code):

```json
[
  { "kpiId": "guid", "kpiName": "Tiền gửi - giới thiệu", "unit": "triệu VND", "workType": "TELLER", "branch": { ... }, "departments": [ ... ], "totals": { ... }, "remaining": { ... }, "hiddenDepartments": [ ... ] }
]
```

A KPI is included only when it is allocatable and its quarter split is ready:
- `RATIO` and `NO_AGGREGATION` KPIs are branch-wide and never appear (same rule as the per-KPI `PUT` rejection).
- A KPI whose branch quarters are not yet fully split, or do not sum/match the year value (same check as
  `TARGET_QUARTERS_NOT_READY` on the per-KPI `PUT`), is silently omitted from the array rather than erroring — it
  simply appears once its quarter split (`PUT /{branchYearId}/quarter-split`) is saved.

Errors: 404 `NOT_FOUND` for an unknown/invalid `branchYearId`; 403 `FORBIDDEN` when the caller lacks department
access — same as the per-KPI `GET`.

### `PUT /{branchYearId}/kpis/{kpiId}/allocation`

Request body: `{ "departments": [{ "departmentId": "guid", "year": 1200000, "q1": 264000, "q2": 288000, "q3": 300000, "q4": 348000 }] }`.

Response: same as GET. Validation:
- All non-ratio KPIs for this branch-year must have quarters matched (409 `TARGET_QUARTERS_NOT_READY`).
- Departments in the request must be eligible (headcount > 0 for this KPI, 422 `TARGET_DEPARTMENT_NOT_ELIGIBLE`).
- Year sums must equal branch year exactly (422 `TARGET_ALLOCATION_SUM_MISMATCH` with `details`).
- Each department's quarters must equal its year exactly (422 `TARGET_DEPT_QUARTER_SUM_MISMATCH` with `details`).
  For `AVG` KPIs each department quarter must equal the department year instead (same error code).
- `RATIO` and `NO_AGGREGATION` KPIs are one branch-wide value and cannot be allocated (400 `VALIDATION_ERROR`).
  `AVG` KPIs are allocated: department years add up to the branch year.
- Branch-year must be DRAFT (409 `TARGET_INVALID_STATE`).

The 422 responses use the `ApiResponse` envelope with one human-readable entry per mismatch in `errors` (for example
`"Quý 1: tổng các phòng = 200, chỉ tiêu chi nhánh = 250."`); the error code identifies the kind of mismatch.

### `POST /{branchYearId}/publish`

No body. Response `data`:

```json
{
  "publishedAt": "2026-11-03T12:30:00Z",
  "branchYearCount": 1,
  "quarterCount": 4,
  "departmentYearCount": 8,
  "departmentQuarterCount": 32
}
```

Validation:
- All non-ratio KPIs must have quarters matched and allocations matched (every assigned department has a complete
  allocation, its quarters equal its year, and the department quarters add up to each branch quarter).
- A department with no number, or 0 on a SUM KPI where more is better, is not assigned that KPI (on a lower-is-better KPI such as risk events 0 is a real target): it is not required, and its 0 rows
  (year and quarters) are deleted at publish instead of being published.
- 409 `TARGET_INVALID_STATE` if already published.
- 422 `TARGET_PUBLISH_BLOCKED` if any KPI is incomplete, with `details` listing the blockers.

Sets branch-year, branch-quarters, department-years and department-quarters to `ACTIVE`, `ApprovedAt = now`, in one transaction. Writes an AuditLog. **Does not generate month/day rows** (out of scope). Triggers `validate_target_children_sum` (DB trigger) on commit.

## Year plan (BM: year numbers first, quarters second)

Replaces the import → quarter split → allocation order of Phase 2 for the BM screen (D1, 02/12/2026). Same rows as
Phase 2 (branch-year, branch-quarter, dept-year `ORG`, dept-quarter `PERIOD`, all `DRAFT`), so `POST
/{branchYearId}/publish` and `GET /setup` are unchanged in shape. Permission `target:manage`, branch access via
`DepartmentAccessGuard`, `ApiResponse` envelope.

| Method | Path | Body | Success |
|---|---|---|---|
| `GET` | `/target-assignments/year-plans?branchId` | none | 200 (plan list, below) |
| `GET` | `/target-assignments/year-plan?branchId&year` | none | 200; `&withKpis={guid}` (repeatable) also lists KPIs that are not in the plan, without numbers, with their history and the departments that can work on them |
| `POST` | `/target-assignments/year-plan` | `{ "branchId", "year", "kpiIds": [guid] }` | 201 |
| `DELETE` | `/target-assignments/year-plan?branchId&year` | none | 204; 409 `TARGET_INVALID_STATE` once any row is published or has actuals. Removes every row under the branch-year rows (any depth) and soft-deletes the saved versions in one transaction |
| `PUT` | `/target-assignments/year-plan/kpis` | `{ "branchId", "year", "add": [guid], "remove": [guid] }` | 200 |
| `PUT` | `/target-assignments/year-plan/departments` | `{ "branchId", "year", "add": [{ "kpiId", "departmentId" }], "remove": [{ "kpiId", "departmentId" }] }` | 200 |
| `PUT` | `/target-assignments/year-plan/cells` | `{ "branchId", "year", "cells": [{ "kpiId", "departmentId": guid or null, "value": number or null, "source": "USER" or "SUGGESTED" or "IMPORTED" or null }] }` | 200 |
| `PUT` | `/target-assignments/year-plan/quarters` | `{ "branchId", "year", "rows": [{ "kpiId", "departmentId": guid or null, "quarters": [4 × number or null], "sources": [4 × source or null] or null }] }` | 200 |
| `GET` | `/target-assignments/year-plan/drafts?branchId&year` | none | 200 `[{ "id", "name", "updatedAt", "updatedByName" }]` |
| `GET` | `/target-assignments/year-plan/drafts/{id}` | none | 200 `{ "id", "branchId", "year", "name", "payload", "updatedAt", "updatedByName" }` |
| `POST` | `/target-assignments/year-plan/drafts` | `{ "branchId", "year", "name": string or null, "payload": JSON object string or null }` | 201 |
| `PUT` | `/target-assignments/year-plan/drafts/{id}` | `{ "name": string or null, "payload": string or null }` (null keeps the field) | 200 |
| `DELETE` | `/target-assignments/year-plan/drafts/{id}` | none | 204 (soft delete) |

Saved versions (drafts): the payload is a JSON object of at most 2 MB (400 otherwise), the name at most 120
characters. Creating one, or replacing its payload, needs `year >= 2000` (400), an `OPEN` year period (409
`TARGET_PERIOD_NOT_OPEN`) and a branch plan not yet published (409 `TARGET_INVALID_STATE`); a branch keeps at most 50
versions per year (409 `TARGET_INVALID_STATE`).

`GET /year-plans` lists every year of the branch that has KPI rows or a saved version, newest first:

```json
[{ "year": 2027, "status": "DRAFT | ACTIVE | CLOSED", "kpiCount": 26, "yearDone": 26, "quarterDone": 0,
   "versionCount": 3, "updatedAt": "2026-12-07T03:30:08Z or null" }]
```

`yearDone` counts KPIs whose branch year number is set; `quarterDone` those whose 4 branch quarters are set (an AVG /
RATIO / NO_AGGREGATION KPI counts once its year is set, and every KPI once published). A year with only saved versions is `DRAFT` with `kpiCount 0`.

`GET /target-assignments/plan-completion?departmentId&year&quarter` (`target:manage`, `DepartmentAccessGuard`; 403 outside the
caller's scope, 404 for an id that is neither a branch nor a department) says how far a published year is met. The
same route serves the branch (BM list) and a department (DM list):

```json
{ "year": 2026, "quarter": null, "startedMonths": 12, "kpiCount": 26, "met": 14, "near": 11, "low": 0, "noData": 1,
  "groups": [{ "name": "Kinh doanh", "kpiCount": 20, "percent": 98.3,
               "lowest": { "code": "KPI_EBANK_ACTIVE", "name": "Kích hoạt eBanking", "percent": 95.6 } }],
  "trend": { "kpiCount": 15, "actual": [9.9, 18.4], "plan": [22, 46, 71, 100] } }
```

- `quarter` is optional: 1-4 measures that quarter alone, without it the whole year (400 outside 1-4). A SUM KPI is
  compared with its own quarter target (`noData` when the year is not split into quarters); any other KPI with the year
  target, unless the quarter has its own.
- `startedMonths` (0-12) counts the months of the year that have started, whatever the quarter: a quarter whose first
  month has not started has no results yet.
- Only `ACTIVE` / `CLOSED` year rows count; a draft or missing year answers 200 with `kpiCount: 0`.
- A KPI's percent is actual / target, capped at 100. LOWER_BETTER is 100 at or under the target, else target / actual.
  `met` is 100, `near` from 90, `low` below; `noData` has no actual, or no target it can be measured against.
- `groups[].percent` is the mean of its KPIs with a result (null when none); `lowest` is null once every one is met.
- `trend` averages the running total of SUM, HIGHER_BETTER KPIs: `actual` per started month of the
  period, `plan` at the 4 quarter ends of a year (empty without quarter targets) or at the 3 month ends of a quarter
  (empty without month targets).
- Actuals here and in the plan `history` / `progress`: a RATIO KPI is the sum of its values over the sum of its
  denominators, in percentage points (98, not 0.98) when its unit is `%`, like its target.

The other routes except `DELETE` return the full plan (`data`) below.

```json
{
  "branchId": "guid", "branchCode": "CN-HN", "year": 2027, "hasYearPeriod": true,
  "status": "NONE | DRAFT | ACTIVE", "historyYears": [2025, 2026],
  "departments": [{ "id": "guid", "code": "CN-HN-KD", "name": "Phòng Kinh doanh" }],
  "kpis": [{
    "kpiId": "guid", "code": "DU_NO", "name": "Dư nợ", "unit": "VND", "aggregationType": "SUM",
    "direction": "HIGHER_BETTER", "groupCode": "KD", "groupName": "Kinh doanh", "branchYearId": "guid", "status": "DRAFT",
    "year": { "value": 2681855000000, "source": "SUGGESTED" },
    "quarters": [{ "value": 250000000000, "source": null }, "… 4 items"],
    "history": [{ "year": 2026, "target": 1200000000000, "actual": 2438050000000, "actualQuarters": [228000000000, null, null, null], "targetQuarters": [250000000000, 300000000000, 300000000000, 350000000000] }],
    "departments": [{
      "departmentId": "guid", "eligible": true, "headcount": 9, "deptYearId": "guid or null",
      "year": { "value": 2027267000000, "source": "USER" }, "quarters": ["4 × { value, source }"], "history": ["as above"]
    }]
  }],
  "catalog": [{ "kpiId": "guid", "code": "CSAT", "name": "…", "unit": "điểm", "aggregationType": "AVG", "groupName": "…", "hadPreviousYearTarget": false }]
}
```

Rules:
- A value of `null` means "not entered". A KPI picked for the year with no branch number is stored as `target_value 0`,
  `value_source = 'EMPTY'` and returned as `null`; it blocks publishing (`GET /setup` blocker).
- `value_source` (`USER`/`SUGGESTED`/`IMPORTED`) is kept per DRAFT row so the screen can colour suggested and imported
  numbers and clear the suggested ones after a reload. Import commit sets `IMPORTED`.
- **Assigned numbers** (22/12/2026): a branch year number with source `IMPORTED` came from the Excel file. It can be typed over
  (it becomes `USER`), cleared, and its KPI removed like any other. The screen never suggests over it, and while the plan has
  one it does not suggest the branch numbers that are missing.
- D4: SUM, AVG and RATIO KPIs take a number per department; NO_AGGREGATION stays one branch value (a department cell
  for it is 400). Only SUM KPIs must have department years equal to the branch year and department quarters adding
  up to the branch quarters. AVG/RATIO department quarters are stored equal to the department year (written with
  the year). An AVG/RATIO KPI no department is staffed for keeps its branch number and does not block publishing.
- Department cells need a department of the branch (422 `TARGET_DEPARTMENT_NOT_IN_BRANCH`) with staff for the KPI
  (headcount > 0 through evaluation profiles / work types at 01/01 of the year, 422 `TARGET_DEPARTMENT_NOT_ELIGIBLE`).
  `value: null` clears the number and its quarters; the department keeps the KPI.
- A department has a KPI when `deptYearId` is not null. `PUT /year-plan/departments` gives KPIs of the plan to departments
  (`add`: a row with `value_source = 'EMPTY'`; a pair already given is left as it is) or takes them back (`remove`: the
  row with everything below it). Same department checks as the cells; 404 for a KPI outside the plan, 409 once published,
  400 for a NO_AGGREGATION KPI. Writing a number for a department gives it the KPI too. Publishing is blocked while a KPI
  some department can work on has no department, or a department has a KPI without a number.
- Quarters are only for SUM KPIs (400 otherwise). A department row needs its department year first (409
  `TARGET_QUARTERS_NOT_READY`). The branch quarters of a KPI split by department are recomputed as the department
  totals; a KPI with no department takes its branch quarters directly (`departmentId: null`, 400 when it has departments).
- All writes need the year period `OPEN` (409 `TARGET_PERIOD_NOT_OPEN`, also when the year period does not exist yet:
  create it first with `POST /evaluation-periods/years`) and the KPI row `DRAFT` (409 `TARGET_INVALID_STATE`); a locked
  quarter returns 409 `PERIOD_LOCKED`. `POST` returns 409 `TARGET_INVALID_STATE` when the year already has targets or saved versions (an empty start keeps one
  version, so it is not created twice) and
  422 `TARGET_IMPORT_KPI_INACTIVE` for an unknown or inactive KPI.
- `history` covers the two years before `year`: targets (branch-year / dept-year rows, not superseded) and VALID actuals
  by quarter (a team counts for its department; SUM KPIs add up; NO_AGGREGATION KPIs take the latest month; AVG and RATIO divide by their observation counts, the year from the year totals; other KPIs average). CSAT and the 1-star rate read the ratings, see `SERVICE_RATING_IMPORT_CONTRACT.md` (also for `progress`, the employee plan, the period screen and `/my-targets`).

### A `BALANCE` KPI (outstanding loans, 28/12/2026)

A balance is shared out like a SUM KPI, so everything said about SUM KPIs here and below also holds for it: departments add
up to the branch, employees to the department, and every quarter has a number of its own. Only the way over time differs:

- The year is the balance at its end, so it is the number of quarter 4; a quarter is the balance of its last month. Quarters
  and months are never added up. Quarters 1-3 and the first two months are free.
- `PUT .../cells`: a new year number fills quarter 4 as long as that quarter is empty or still equal to the old year.
  Another number typed in quarter 4 stays; the KPI is then not done and the plan cannot be published (422) until both are
  the same. The employee plan works the same way.
- `PUT .../months`: the last month must equal the quarter (400).
- Publishing writes the months a quarter does not have yet on a straight line from the quarter before (for quarter 1: the last
  balance of the year before, flat when there is none).
- `history` and `progress` read the confirmed balance (`kpi_balance_snapshot`) of the last day of each month, in the running
  month the one of yesterday; a quarter and the year have the last one read.
- A version (`PUT .../cells`) sets a quarter and moves its open months along; quarter 4 or month 12 also sets the year, and a
  new year sets quarter 4. The other quarters stay.
- `POST /employee-plan/changes` with `MONTH`: what moves between employees stays where it went, so the later months, their
  quarters and the year take the same difference. With `SECONDARY` the quarters after it get as much too.
- Transfer: someone who leaves hands over the whole balance, also that of the running month (it is the one at the end of the
  month). Each month moves by its own number; the last month of a quarter also moves the quarter, December the year.
- A month without a row is on the straight line between the quarters around it.

## Year plan: months, progress and versions (BM, 13/12/2026)

Extends "Year plan" above. Periods go **YEAR -> QUARTER -> MONTH** (the HALF_YEAR level was removed by migration
`RemoveHalfYearPeriodLevel`; `POST /evaluation-periods/years` now creates 1 year, 4 quarters and 12 months).

| Method | Path | Body | Success |
|---|---|---|---|
| `PUT` | `/target-assignments/year-plan/months` | `{ "branchId", "year", "rows": [{ "kpiId", "departmentId": guid or null, "quarter": 1-4, "months": [3 × number or null] }] }` | 200 (plan) |

- Months are only for SUM KPIs (400 otherwise) of a DRAFT plan (409 `TARGET_INVALID_STATE`). The quarter row must exist
  (409 `TARGET_QUARTERS_NOT_READY`); a month of a period that is not `OPEN` is 409 `PERIOD_LOCKED`; values >= 0 (400).
- Same rule as quarters: a KPI split by department takes department months; its branch months are the department totals
  (400 when `departmentId` is null and the KPI has departments). All 3 `null` clears the months of that quarter.
- Changing or clearing a quarter (`PUT .../quarters`, `PUT .../cells`) deletes the DRAFT months under it.

`GET /target-assignments/year-plan` (and every write returning the plan) adds:

```json
{
  "periods": [{ "id": "guid", "code": "2026-12", "type": "YEAR | QUARTER | MONTH", "index": 12,
                "startDate": "2026-12-01", "endDate": "2026-12-31", "status": "OPEN | IN_REVIEW | LOCKED | CLOSED",
                "state": "ENDED | CURRENT | UPCOMING", "locked": false }],
  "versions": [{ "id": "guid", "number": 1, "name": "Ban hành 2026", "status": "APPLIED", "reasonType": null, "reason": null,
                 "appliedAt": "2026-01-05T02:00:00Z", "appliedByName": "…" }],
  "kpis": [{ "…": "as before",
    "months": ["12 × { value, source }"],
    "progress": { "year": 2026, "target": 1200, "actual": 1160, "actualQuarters": ["4"], "targetQuarters": ["4"],
                  "actualMonths": ["12"], "targetMonths": ["12"] },
    "history": [{ "…": "as before", "actualMonths": ["12 × number or null"], "targetMonths": ["12 × number or null"] }],
    "departments": [{ "…": "as before", "months": ["12"], "progress": { "…": "same shape" } }] }]
}
```

- `periods`: the year, its 4 quarters and its 12 months. `locked` = status `LOCKED` or `CLOSED` (BR-29); `state` compares
  the dates with today (business time).
- `months`: month targets under each quarter row (empty values when none). AVG/RATIO months equal the quarter.
- `progress`: this year's targets and VALID actuals by quarter and month, same rules as `history` (a team counts for its
  department; SUM adds up; AVG and RATIO divide by their observation counts, the year from the year totals; other KPIs average). `history` keeps the 2 previous years, now also by month.
- `versions`: the published versions of the year, newest first (empty while the plan is a draft).

`GET /target-assignments/year-plans` items add `"versions": [ … same version items … ]`.

**Year plan: employees** (`GET /target-assignments/year-plan/employees?branchId&year`, same permission and branch access as
the plan; 404 for an unknown branch, 403 for another one). The people behind a published year, for the BM's progress view:

```json
{ "year": 2026,
  "rows": [{ "kpiId": "guid", "departmentId": "guid", "employeeId": "guid", "employeeName": "…",
             "target": 5120000000, "targetQuarters": ["4 × number or null"], "targetMonths": ["12 × number or null"],
             "actualMonths": ["12 × number or null"], "secondary": { "year": 40, "quarters": ["4 × number"] } }] }
```

- One row per employee and KPI; SUM KPIs with an `ACTIVE` branch year only (averages and ratios cannot be shared out).
  `rows` is empty for a draft plan or a year without a period.
- `target…`: the employee's own sent (`ACTIVE`, `PRIMARY`) numbers; `target` is null for an employee with actuals and no
  target. Rows under a team count for the team's department.
- `actualMonths`: VALID actuals recorded for the employee, by month, null when there is none.
- `secondary`: what the DM gave on top and already sent (`target_kind = SECONDARY`), null without one. There is one actual per
  employee and KPI: it fills the target first, only what is over it counts for the secondary target.

**Publish** (`POST /{branchYearId}/publish`) now also, in the same transaction:
1. creates the missing MONTH periods of the year (`{year}-01` … `{year}-12`, `OPEN`, under their quarter);
2. writes ACTIVE month rows under every quarter row (branch and department). A SUM quarter takes the DRAFT months the BM
   entered when all 3 are set and add up to the quarter; otherwise it is split by **"tỷ trọng cùng kỳ năm ngoái"**: the
   VALID actuals of the same months last year for that department (the branch for a KPI without departments), largest
   remainder on the KPI step (money units 10,000,000, others 1). Branch months of a KPI split by department are the
   department totals. AVG/RATIO/NO_AGGREGATION months equal the quarter;
3. stores **version #1** (`target_plan_version`, status `APPLIED`, name `Ban hành {year}`) with one line per branch and
   department target of the year, its quarters and months.

422 `TARGET_PUBLISH_BLOCKED` is also returned when a SUM quarter has neither valid DRAFT months nor last-year actuals for
those months; the message lists the KPI, department and quarter so the BM enters the months by hand.

## Year plan: new version, edit, impact, apply (BM, 13/12/2026)

A published year plan changes only through a new **version** (`target_plan_version`). The BM copies the version in
effect, edits its numbers period by period, previews the impact and applies it. `target_assignment` keeps holding the
version in effect; nothing is written there until the version is applied. Permission `target:manage`, branch access via
`DepartmentAccessGuard`, `ApiResponse` envelope.

| Method | Path | Body | Success |
|---|---|---|---|
| `POST` | `/target-assignments/year-plan/versions` | `{ "branchId", "year", "name" }` | 201 (version) |
| `GET` | `/target-assignments/year-plan/versions/{id}` | none | 200 (version) |
| `PUT` | `/target-assignments/year-plan/versions/{id}/cells` | `{ "cells": [{ "kpiId", "departmentId": guid or null, "periodType": "YEAR \| QUARTER \| MONTH", "index": 1-12, "value": number or null }] }` | 200 (version) |
| `PUT` | `/target-assignments/year-plan/versions/{id}/kpis` | `{ "add": [{ "kpiId", "departmentId": guid or null }], "remove": [same] }` | 200 (version), see "Add a KPI or a department" |
| `DELETE` | `/target-assignments/year-plan/versions/{id}` | none | 204: deletes a DRAFT, or cancels a `PENDING_DM` version (nothing of it was written; the confirmed splits go with it and the waiting departments' managers are notified); 409 `TARGET_INVALID_STATE` otherwise |
| `GET` | `/target-assignments/year-plan/versions/{id}/impact` | none | 200 (impact) |
| `PUT` | `/target-assignments/year-plan/versions/{id}/document` | multipart `file` | 200 (version): the file of the issued document of a DRAFT, in place of the one it had (409 otherwise) |
| `DELETE` | `/target-assignments/year-plan/versions/{id}/document` | none | 200 (version): takes the file off a DRAFT |
| `GET` | `/target-assignments/year-plan/versions/{id}/document` | none | 200 (the file, inline for a PDF or an image); 403 for a department the version was not sent to; 404 without a file |
| `POST` | `/target-assignments/year-plan/versions/{id}/apply` | `{ "reasonType", "reason", "documentNumber": "… or null", "documentDate": "yyyy-MM-dd or null" }` | 200 (version) |

`POST` needs the year plan published (`ACTIVE`) and no other `DRAFT` / `PENDING_DM` version of the year (409
`TARGET_INVALID_STATE`); `name` is required, at most 120 characters (400). It copies the branch and department targets in
effect (year, quarters, months). A year published before versions were kept first gets an `APPLIED` version #1
("Phát hành ban đầu") from its current targets, so the new one is #2.

Version (`data`):

```json
{
  "id": "guid", "number": 2, "name": "Giảm T12", "status": "DRAFT | PENDING_DM | APPLIED | SUPERSEDED",
  "kind": "BRANCH | DEPARTMENTS | PERIODS or null", "reasons": ["DOCUMENT", "CORRECTION"],
  "reasonType": null, "reason": null,
  "document": { "number": "1287/QĐ", "date": "2026-11-18", "fileName": "QD-1287.pdf", "fileSize": 253952 },
  "branchId": "guid", "year": 2026,
  "periods": ["as in the year plan"],
  "kpis": [{
    "kpiId": "guid", "code": "KPI_ACC_OPEN", "name": "…", "unit": "TK", "aggregationType": "SUM",
    "branch": { "departmentId": null, "year": { "value": 1190, "applied": 1200, "editable": true },
                "quarters": ["4 × same"], "months": ["12 × same, null where the quarter has no months"] },
    "departments": [{ "departmentId": "guid", "…": "same shape" }]
  }],
  "departments": [{ "departmentId": "guid", "name": "…", "changed": true, "hasEmployeeTargets": true,
                    "status": "UNCHANGED | WAITING_DM | CONFIRMED" }]
}
```

- `kind` says what the numbers change against the plan in effect (null without a change), `reasons` which `reasonType` it
  allows (since 26/12/2026):
  - `BRANCH`: the year of the branch for a SUM KPI, or any branch level of another KPI. `DOCUMENT` or `CORRECTION`.
  - `DEPARTMENTS`: numbers move between departments, the branch keeps its own. `STAFFING`, `MARKET`, `CORRECTION`, `OTHER`.
  - `PERIODS`: numbers move between periods of the year. Same reasons as `DEPARTMENTS`.
- `document` is optional in every part and null when nothing was given. The file follows the evidence rules (PDF, Office,
  PNG, JPG, 25 MB, checked by content) and is deleted with the version.
- `applied` is the value in effect; `editable` is false for a period that is `LOCKED`/`CLOSED` or has ended.
- `branchYearId` (a branch-year row of the plan) is there for `POST /{branchYearId}/departments/{departmentId}/remind`.
- `PUT .../cells` (DRAFT only, else 409 `TARGET_INVALID_STATE`) recalculates totals so they always equal the locked
  periods plus the edited ones:
  - SUM KPI: a year or quarter value is the locked part plus a share for its open months (or open quarters when the
    quarter has no months), split by their current values, largest remainder on the KPI step; a month is set as is.
    Quarters and the year are then the sums of their months / quarters. A value below the locked part, a closed
    period (409 `PERIOD_LOCKED`) or a negative value (400) is refused.
  - The branch of a SUM KPI split by department is the department total (400 when edited directly).
  - AVG / RATIO / NO_AGGREGATION: the value is set on the period and its open sub-periods.
  - Not `editable` and refused (400): a SUM of 0 whose quarters are stored as trees of their own (the 2027 sample).
- `impact` lists every changed line (`departments`: KPI, department or branch, period, old, new) and, for departments
  whose employees already hold targets, an estimate per employee (`employees`: old, new split in proportion,
  actual so far, % old / new, `belowActual` when the new target is under what was already achieved; who keeps the same
  number after rounding is left out).
  An average or ratio is estimated the way it is suggested to the manager (see "re-split a BM version").
- An impact or revision line with `isNew: true` has nothing in effect (`oldValue` is 0): the KPI, the department or the
  quarter comes with the version.
- `apply` needs a `reasonType` allowed for the `kind` and a `reason` (400); `documentNumber` has 50 characters at most and
  `documentDate` is not after today (400). The version becomes `PENDING_DM`: nothing is written yet, the managers of
  **every** changed department get a `TARGET_REVISED` notification and the version takes effect once each of them
  confirms, also a department that only has a new month, a new average / ratio, or no employee targets yet (since
  26/12/2026). Only a change of numbers no department holds is written at once: the changed `ACTIVE` branch rows get
  the new values in place (`ChangeReason`, an `ADJUST` change-log entry each), the version becomes `APPLIED` and the
  previous one `SUPERSEDED`.

### Add a KPI or a department (BM, 28/12/2026)

`PUT .../versions/{id}/kpis` changes who has which KPI in a DRAFT (409 `TARGET_INVALID_STATE` otherwise). What it gives is
a primary target; the plan in effect stays as it is until the version is applied.

- `add` with `departmentId: null` gives an active KPI to the branch, with a department gives it to that department (and to
  the branch when it does not have it). 422 `TARGET_IMPORT_KPI_INACTIVE`, `TARGET_DEPARTMENT_NOT_IN_BRANCH`,
  `TARGET_DEPARTMENT_NOT_ELIGIBLE` (nobody there works on the KPI); 400 for a KPI that is not shared out by department or
  has a target of 0 all year.
- `remove` takes out what the version gave (`departmentId: null`: the KPI with all its departments). A KPI or department
  that is in effect cannot be taken out during the year (409 `TARGET_INVALID_STATE`).
- In the version such a row has `applied: null` everywhere and `value: null` until a number is given. `PUT .../cells`
  accepts `value: null` for its year or quarters, to empty them.
- SUM / BALANCE: it may start in any open quarter. Quarters before the first one stay empty, from the first one on every
  quarter needs a number, and the year is what they make. Months are shared out by the server. `apply` answers 400 with the
  department and the quarter that is missing.
- The branch of a shared KPI is the sum of its departments, so the version is of the kind `BRANCH` (`DOCUMENT` or
  `CORRECTION`).
- The manager's revision lists it with `isNew: true` and the employees who work on the KPI, `current` 0, `suggested` shared
  out evenly. Nobody is listed for a department that has not given targets to its employees yet.

## Phase 3: Tier 3 employee allocation (department -> employee)

Target Allocation v3 (`docs/plans/TARGET_ALLOCATION_V3_DECISIONS.md`) adds a third tier: once a department's own
tier (tier 2, the Phase 2 allocation above) is **Published** (its department-year row is `ACTIVE`), the Branch
Manager / Department Manager splits that department's KPI target across its active employees, including employees in
descendant teams. Employees who meet the same job-position or work-type eligibility rule used for tier 2 headcount are
editable; the remaining active employees are locked with reason `not_responsible_position`. Tier 3 suggestions use
the same employee pool.

Unlike the branch-year anchor (which covers several KPI rows for one branch+year), a department-year row
(`deptYearId`) already pins **department + KPI + year** — there is exactly one department-year row per KPI per
department — so these routes take no separate `kpiId` segment.

All routes require permission `target:manage` and department scope check via `DepartmentAccessGuard`. All responses
use the `ApiResponse` envelope.

| Method | Path | Body | Success |
|---|---|---|---|
| `POST` | `/target-assignments/{deptYearId}/publish-employees` | none | 200 |

### `GET /{deptYearId}/employee-allocation`

Response `data`:

```json
{
  "deptYearId": "guid",
  "kpiId": "guid",
  "kpiName": "Tiền gửi - giới thiệu",
  "unit": "triệu VND",
  "departmentId": "guid",
  "departmentName": "Phòng Giao dịch",
  "status": "ACTIVE",
  "department": { "year": 400000000, "q1": 100000000, "q2": 100000000, "q3": 100000000, "q4": 100000000, "previousYear": 360000000 },
  "employees": [
    {
      "employeeId": "guid",
      "employeeName": "Nguyễn Văn A",
      "jobPositionName": "Teller",
      "year": 100000000,
      "q1": 25000000,
      "q2": 25000000,
      "q3": 25000000,
      "q4": 25000000,
      "previousYear": 90000000,
      "previousYearActual": 92000000,
      "matched": true
    }
  ],
  "totals": { "year": 400000000, "q1": 100000000, "q2": 100000000, "q3": 100000000, "q4": 100000000 },
  "remaining": { "year": 0, "q1": 0, "q2": 0, "q3": 0, "q4": 0 },
  "lockedEmployees": [ { "employeeId": "guid", "employeeName": "Trần Thị B", "reason": "not_responsible_position" } ]
}
```

- `department`: the department's own target for this KPI (read-only ceiling for the grid; same shape as `branch` in
  the Phase 2 department-allocation response).
- `employees`: only employees eligible for this KPI (position-based); `previousYear`/`previousYearActual` mirror the
  Phase 2 department row fields one tier down (last year's `ACTIVE` employee-year row and the sum of its VALID
  descendant actuals).
- `lockedEmployees`: ineligible employees of the department, always `reason: "not_responsible_position"`.
- `status` is the department-year row's own status (`DRAFT` before tier 2 is published, `ACTIVE` after). Viewing is
  always allowed; only `PUT`/`publish-employees` require `ACTIVE` (409 `TARGET_TIER_NOT_PUBLISHED`).

### `GET /{deptYearId}/employee-allocations`

Bulk variant: every KPI's employee-allocation grid for the department that owns `deptYearId`, same per-KPI object as
above, ordered like quarter-split/department-allocation rows (KPI group code, then KPI code).

### `PUT /{deptYearId}/employee-allocation`

Request body: `{ "employees": [{ "employeeId": "guid", "year": 100000000, "q1": 25000000, "q2": 25000000, "q3": 25000000, "q4": 25000000 }] }`.
The request is the full set for this KPI: employees omitted that currently have a `DRAFT` row are removed.

Validation:
- Department tier (tier 2) must already be `ACTIVE` (409 `TARGET_TIER_NOT_PUBLISHED`).
- If any employee-year row for this KPI is already `ACTIVE` (tier 3 already published for it), the whole request is
  rejected (409 `TARGET_INVALID_STATE`) rather than edited in place — editing a published tier is only done through
  mid-term adjustment (D12/D13, deferred in this increment).
- Every employee in the request must be eligible (hold a responsible position for the KPI; 422
  `TARGET_EMPLOYEE_NOT_ELIGIBLE`).
- Employee years must sum to the department year exactly (422 `TARGET_EMPLOYEE_ALLOCATION_SUM_MISMATCH`).
- Each employee's quarters must equal their year exactly — sum for additive (CUMULATIVE/SUM) KPIs, each quarter
  equal to the year otherwise (422 `TARGET_EMPLOYEE_QUARTER_SUM_MISMATCH` with `details`).
- Locked/past quarters are read-only (409 `PERIOD_LOCKED`), same rule as Phase 2.

### `POST /{deptYearId}/publish-employees`

Publishes employee allocations for **every** KPI of the department that owns `deptYearId` at once (mirrors the
branch-wide Phase 2 `publish`), not just the one KPI the anchor row belongs to. No body. Response `data`:

```json
{ "publishedAt": "2026-11-18T12:00:00Z", "departmentId": "guid", "year": 2027, "employeeYearCount": 12, "employeeQuarterCount": 48 }
```

Validation:
- Department tier (tier 2) must already be `ACTIVE` (409 `TARGET_TIER_NOT_PUBLISHED`).
- For every KPI whose department-year row is `ACTIVE` and has at least one eligible employee: the assigned employees
  (an employee-year row, not 0 on a SUM KPI where more is better) must add up to the department year and their quarters must match their
  year; at least one employee must be assigned unless the department number is 0 — otherwise 422 `TARGET_EMPLOYEE_PUBLISH_BLOCKED` with one human-readable entry per incomplete KPI in
  `errors`. A KPI with zero eligible employees in this department is skipped (nothing to publish, not a blocker).

An eligible employee with no row, or 0 on a SUM KPI where more is better, is not assigned the KPI: no target is published for them and
their 0 rows are deleted. Sets every covered employee-year and employee-quarter row to `ACTIVE`, `ApprovedAt = now`, in one transaction, and
writes an `AuditLog` entry (`EntityName = "EmployeeTargetPublish"`, `EntityId = "{departmentId}:{year}"`).

## Employee plan (DM: year per employee, quarters per employee, publish)

Replaces the strict per-KPI `PUT /{deptYearId}/employee-allocation` for the DM screen (SCR-STRAT-05 redesign,
08/12/2026). Works on the same tier-3 rows (employee-year `ORG` with `employee_id`, employee-quarter `PERIOD`, all
`DRAFT` until publish), so `POST /{deptYearId}/publish-employees` and `PUT /{deptYearId}/employee-allocation/adjust`
are unchanged and still enforce the exact sums. Drafts are **flexible**: employee totals may be short or over the
department number while saving; only publishing blocks. Permission `target:manage` (Dept), department access via
`DepartmentAccessGuard`, `ApiResponse` envelope. `departmentId` is a department (`level_type = DEPARTMENT`, 404 otherwise).

| Method | Path | Body | Success |
|---|---|---|---|
| `GET` | `/target-assignments/employee-plans?departmentId` | none | 200 (year list, below) |
| `GET` | `/target-assignments/employee-plan?departmentId&year` | none | 200 (plan, below) |
| `PUT` | `/target-assignments/employee-plan/cells` | `{ "departmentId", "year", "cells": [{ "kpiId", "employeeId", "value": number or null, "source": "USER" or "SUGGESTED" or null }] }` | 200 (plan) |
| `PUT` | `/target-assignments/employee-plan/quarters` | `{ "departmentId", "year", "rows": [{ "kpiId", "employeeId", "quarters": [4 × number or null], "sources": [4 × source or null] or null }] }` | 200 (plan) |
| `DELETE` | `/target-assignments/employee-plan?departmentId&year` | none | 204 |
| `GET` | `/target-assignments/employee-plan/drafts?departmentId&year` | none | 200 `[{ "id", "name", "updatedAt", "updatedByName" }]` |
| `GET` | `/target-assignments/employee-plan/drafts/{draftId}` | none | 200 `{ "id", "departmentId", "year", "name", "payload", "updatedAt", "updatedByName" }` |
| `POST` | `/target-assignments/employee-plan/drafts` | `{ "departmentId", "year", "name": string or null, "payload": JSON object string }` | 201 |
| `PUT` | `/target-assignments/employee-plan/drafts/{draftId}` | `{ "name": string or null, "payload": string or null }` | 200 |
| `DELETE` | `/target-assignments/employee-plan/drafts/{draftId}` | none | 204 |

`GET /employee-plans` lists every year where the department has a department-year row (any status but `SUPERSEDED`)
or a saved version, newest first:

```json
[{ "year": 2027, "departmentStatus": "NONE | DRAFT | ACTIVE | CLOSED", "status": "NONE | DRAFT | SENT",
   "anchorDeptYearId": "guid or null", "kpiCount": 8, "yearDone": 5, "quarterDone": 2, "versionCount": 3,
   "departmentChanged": false, "updatedAt": "2026-12-08T03:30:08Z or null" }]
```

- `departmentStatus` is the tier-2 status (BM): `ACTIVE` once every department-year row of the year is published.
- `status` is the DM side: `SENT` once any employee-year row is `ACTIVE` (or acks exist after a BM change reopened
  rows as `DRAFT`), `DRAFT` when any employee row or saved version exists, else `NONE`.
- `yearDone` counts KPIs whose eligible employees all have a year number and (SUM) add up to the department year;
  `quarterDone` those whose employees also have 4 quarters matching their year (SUM: adding up to it; others: equal
  to it, or any level once sent: it may have changed from a later quarter), the rule `publish-employees` checks. Employee quarters adding up to the department quarters is shown as a
  warning only.
- `departmentChanged`: some KPI's department-year row was re-versioned by the BM (mid-term adjustment) and its SUM
  employee total no longer equals it.

`GET /employee-plan` (and every write) returns:

```json
{
  "departmentId": "guid", "departmentCode": "CN-HN-KD", "departmentName": "Phòng Kinh doanh", "year": 2027,
  "departmentStatus": "ACTIVE", "status": "DRAFT", "anchorDeptYearId": "guid or null", "historyYears": [2025, 2026],
  "employees": [{ "id": "guid", "code": "NV001", "name": "…", "jobPositionName": "Sales", "ackStatus": "PENDING | CONFIRMED | RECONFIRM or null" }],
  "kpis": [{
    "kpiId": "guid", "code": "DU_NO", "name": "Dư nợ", "unit": "VND", "aggregationType": "SUM", "direction": "HIGHER_BETTER",
    "groupCode": "KD", "groupName": "Kinh doanh", "deptYearId": "guid", "departmentStatus": "ACTIVE", "status": "NONE | DRAFT | ACTIVE",
    "department": { "year": 400000000, "quarters": [4 × number], "previousValue": 380000000 or null, "changedAt": "… or null" },
    "history": [{ "year": 2026, "target": 1, "actual": 1, "actualQuarters": [4], "targetQuarters": [4] }, "… one per history year"],
    "employees": [{ "employeeId": "guid", "year": { "value": 100000000, "source": "USER" }, "quarters": [4 × { "value", "source" }],
                    "history": ["as above, for the employee"] }]
  }]
}
```

- `kpis` holds the department-year rows of the year (not superseded), ordered by KPI group then code; `employees` of a
  KPI are the eligible employees only (same rule as `GET /{deptYearId}/employee-allocation`); the plan-level
  `employees` is the union, ordered by employee code.
- `department.quarters` are the department quarter rows (AVG/RATIO: each equals the year). `previousValue` /
  `changedAt` are the value of the previous version and the time of the BM's mid-term change, when the row has one.
- `history` covers the two years before `year` (`historyYears`): the department's / employee's target (year and
  quarters, not superseded) and VALID actuals by quarter (SUM adds up; AVG and RATIO divide by their observation counts, the year from the year totals; other KPIs average).
- A `null` value means "not entered" (no row).

Writes (`cells`, `quarters`, `DELETE`):
- The department-year row must be `ACTIVE` (409 `TARGET_TIER_NOT_PUBLISHED`), the year period `OPEN` (409
  `TARGET_PERIOD_NOT_OPEN`), and the KPI must have no `ACTIVE` employee row (409 `TARGET_INVALID_STATE`: after
  publishing, change numbers through `PUT /{deptYearId}/employee-allocation/adjust` with a reason; a KPI nobody had when the
  year was sent is given for the first time the same way, to any eligible employees). Unknown KPI for the
  department/year → 404. Employee not eligible → 422 `TARGET_EMPLOYEE_NOT_ELIGIBLE`. Negative value → 400.
- `cells`: `value: null` deletes the employee-year row and its quarters. AVG/RATIO quarters are stored equal to the year.
  No sum check: totals may differ from the department number.
- `quarters`: SUM KPIs only (400 otherwise); the employee needs a year number first (409 `TARGET_QUARTERS_NOT_READY`);
  a non-open quarter cannot take a value (409 `PERIOD_LOCKED`); `null` deletes that quarter row. No sum check.
- `DELETE`: removes the department's `DRAFT` employee rows of the year and its saved versions; the department numbers
  from the BM stay. 409 `TARGET_INVALID_STATE` once any employee row of the year is `ACTIVE` (sent).
- Saved versions: `payload` is a JSON object (≤ 2 MB, 400 otherwise), `name` ≤ 120 characters; a draft of a
  department the caller cannot see is 403/404.

### Employee plan: primary and secondary targets (DM, 13/12/2026)

Targets have a kind (`target_assignment.target_kind`, migration `AddTargetKind`): `PRIMARY` (default, the part that
adds up to the BM's number) or `SECONDARY` (a DM stretch target on top). The children-sum trigger only adds up the
children of the parent's kind, and the model's query filter returns primary rows only, so every existing read
(progress, scoring, rollups, contributions) keeps working on primary targets.

| Method | Path | Body | Success |
|---|---|---|---|
| `PUT` | `/target-assignments/employee-plan/secondary` | `{ "departmentId", "year", "rows": [{ "kpiId", "employeeId", "year": number or null, "quarters": [4 × number] or null }] }` | 200 (plan) |

- SUM KPIs only (400), eligible employees (422), same editable rule as the cells (409 once sent), one row per KPI and
  employee (400); values >= 0 and 4 quarters adding up to the year when given (400), nothing in a closed quarter (409
  `PERIOD_LOCKED`). Without quarters the year is split over the open quarters like the employee's primary quarters
  (evenly when none), in steps of the KPI unit, largest remainder. A primary target is not required. `year: null` or
  `0` removes it. No cap on the total.
- `GET /employee-plan` cells add `"secondary": { "year", "quarters": [4] } or null`, and `"responsible"`: false for someone
  who left or no longer works on the KPI and still holds a sent number, which stays as it is. A draft of such a person is not
  listed, and `publish-employees` drops it.
- `PUT .../cells` and `.../quarters` keep any draft total (numbers can be moved between employees one cell at a time);
  `publish-employees` blocks a SUM KPI whose primary total is not the department number, and an excess is reported as
  "chuyển sang chỉ tiêu phụ".
- An average / ratio KPI with an employee whose level is easier than the department's (lower for `HIGHER_BETTER`, higher
  for `LOWER_BETTER`) blocks `publish-employees` (422): the year is sent at the department's level, then the DM asks the
  BM through "adjust targets". `yearDone` of the KPI is false until then.
- `publish-employees` also publishes the DRAFT secondary rows (422 when their quarters do not add up to their year);
  `DELETE /employee-plan` removes them.

### Employee plan: re-split a BM version (DM, 13/12/2026)

When the BM applies a version, it is `PENDING_DM` and one `target_plan_version_department` row per changed department is
`WAITING`. Nothing changes in `target_assignment` until **every** one of them confirmed: the department rows must keep
adding up to the branch.

| Method | Path | Body / query | Success |
|---|---|---|---|
| `GET` | `/target-assignments/employee-plan/revision` | `?departmentId=&year=` | 200, `data` null when no version waits for the department |
| `PUT` | `/target-assignments/employee-plan/revision` | `{ "departmentId", "versionId", "rows": [{ "kpiId", "employeeId", "values": [n per changed quarter] }] }` | 200 (revision) |

- Revision: `versionId`, `number`, `name`, `reasonType`, `reason`, `document` (as in the version), `status` (`WAITING` / `CONFIRMED`, `APPLIED` after the last
  confirmation), `confirmedAt`, `departmentCount`, `confirmedCount`, `changes` (the department's changed numbers, every
  KPI and period, each with the KPI `unit`, `kpiName`, `groupName` and `isNew`), `kpis`: the KPIs with changed quarters, each with `groupName`, `isNew`, `aggregationType`,
  `direction`, `oldYear` and `newYear` of the department, `quarters` (`periodId`, `code`, `index`, `oldValue`, `newValue`)
  and `employees` (ACTIVE year rows at any depth under teams; a KPI nobody holds is not listed and its department number is
  written as it is: `year` and `newYear` (the year an average / ratio gets with the version; for a SUM or BALANCE KPI it
  follows from the values given, so `newYear` = `year`), `current`,
  `achieved` (VALID actuals, added up or averaged; null for an average / ratio without one), `suggested`, `confirmed` or
  null), every list in the order of `quarters`.
- `suggested`: for a SUM KPI the new number split in proportion to the targets in effect (KPI unit step, largest
  remainder). For an average / ratio an employee follows the department's level, unless they already have to reach more
  (and that is still not easier than the department) or were let off with less by the BM.
- Confirm: every employee of every listed KPI, one value >= 0 per changed quarter (400). The values of a SUM KPI add up to
  the new number; those of an average / ratio are not easier than the department's new level, except for an employee who
  keeps the easier one approved before;
  a new number below the employee's ended or locked months of the quarter 400 (the suggestion keeps them and shares
  only the open part); unknown KPI / employee, duplicates or missing `rows` / `values` 400; not waiting 409; a changed period of the version
  that ended or was locked while waiting 409 `PERIOD_LOCKED` (nothing is written; the BM cancels the version with
  `DELETE …/versions/{id}` and makes a new one);
  another department or version 404. Confirming again replaces the split while the version waits. Confirmations of a
  version run one at a time (row lock on the version), so the last one always sees the others.
- The last confirmation writes, in one transaction, the branch and department numbers, the employees' changed quarters
  and their years (sum of quarters, quarter 4 of a BALANCE; a quarter split into months moves the difference over its open months in
  proportion to their numbers), team rows added up again (a missing team or employee quarter row is added on the
  next free version), with change log; the version becomes `APPLIED`, the previous one `SUPERSEDED`;
  changed employees go to `RECONFIRM` and are notified. Every confirmation also notifies the managers of the branch. For an
  average / ratio the open months take the quarter's level and the year follows the department's year. A department
  whose employees, or their targets in a changed quarter, changed since it confirmed goes back to `WAITING` (its manager
  is told) and the version keeps waiting.
- `GET /employee-plans` summaries add `revision`: `{ versionId, number, name, reasonType, reason, status }` or null.
- Version detail `departments[].status`: `WAITING_DM` / `CONFIRMED` from these rows.

### Employee plan: transfer targets (DM, sent years, 14/12/2026, reasons 25/12/2026)

The DM moves one employee's targets to one or more colleagues, month by month from `fromMonth`; ended or locked months
stay. The reason decides what the running month keeps:

| `reasonType` | Who | Running month | Later months | KPIs |
|---|---|---|---|---|
| `LEAVING` | HR status `PENDING_RESIGNATION`, `TERMINATED` or `INACTIVE` | keeps what was achieved (never more than the target), the rest moves; a BALANCE moves whole | move whole | every SUM and BALANCE KPI a colleague can take (400 otherwise) |
| `DEPARTMENT_CHANGE` | an ACTIVE employee HR moves to another department within the year, also after that day | not touched while it is worked here; from the day of the change on, moves whole | the months from the day of the change move whole | like `LEAVING` |
| `REASSIGN` | everyone else (and `PENDING_RESIGNATION`) | not touched | what the DM types, 0 to the target | the ones picked |

For every KPI and month the receivers' parts must add up to what moves, so what they receive stays a **primary** target,
the department totals never change and no BM approval is needed: the managers of the branch are notified. Only SUM and
BALANCE KPIs move (average / ratio are listed, not moved). Whoever gives a KPI away does not keep a secondary target of it: the DM
picks `MOVE` (to the receivers) or `DROP`, by quarter from the quarter of `fromMonth`; a quarter that has started keeps
what it already brought over the primary target. Permission `target:manage` (Dept), `DepartmentAccessGuard`.

**Department change (26/12/2026).** HR is never held up by targets: the change is scheduled for the first day of the next
month (`EMPLOYEE_CONTRACT.md`), both managers are notified, and the old one hands over the months from that day on, before
or after it. A department's people are those who work in it on some day of what is left of the plan year
(`employee_department_history`), so the old department keeps the person until that day, the new one can give targets as
soon as the change is scheduled (from `joinedMonth`), and next year's plan lists everyone where they will work. The person
then has a target of the same KPI under both departments; their own target is the two together everywhere (my targets,
dashboards, evaluation, scores), and of an average or ratio, which is not handed over, the level given last: the new
department gives its own under "adjust targets", and until then the old one stays. Results stay with the department they worked in that day, also in the branch's plan.

| Method | Path | Body / query | Success |
|---|---|---|---|
| `GET` | `/target-assignments/employee-plan/transfer` | `?departmentId=&year=&fromEmployeeId=&fromMonth=&reasonType=` (last three optional) | 200 (transfer) |
| `PUT` | `/target-assignments/employee-plan/transfer` | `{ "departmentId", "year", "fromEmployeeId", "fromMonth", "reasonType", "reason", "secondaryMode": "MOVE" \| "DROP" \| null, "kpis": [{ "kpiId", "moves": [n per month], "receivers": [{ "employeeId", "values": [n per month] }], "secondary": [{ "employeeId", "values": [n per quarter] }] }] }` | 200 (transfer after the move) |
| `GET` | `/target-assignments/employee-plan/transfers` | `?departmentId=&year=` | 200 (saved transfers, latest first, at most 100) |

- Transfer: `departmentId`, `year`, `fromMonth` (the first month from the one asked for that can move), `employees`
  (`id`, `code`, `name`, `active` false for someone who has left or is about to, `holds` when they hold targets of the
  year: only those hand over, `joinedMonth` 1-12 when hired or come from another department within the year, `reasons`
  HR's record allows, the usual one first, `movesTo` / `movesOn` the department they go to and the day, or null),
  `fromEmployeeId`, `reasonType` (the one asked for when the employee allows it, else their first), `openMonths` /
  `months` (`index` 1-12, `code` `M12`, `state` `CURRENT` / `UPCOMING`; the ones that can move for this reason, `months`
  from `fromMonth`; empty when none is left), `quarters` (`index`, `code`), `kpis` (empty without `fromEmployeeId`):
  `kpiId`, `code`, `name`, `unit`, `groupName`, `aggregationType`, `direction`, `current`, `achieved`, `keeps`, `transfer` (per month;
  `REASSIGN` keeps all until the DM types), `receivers` (`employeeId`, `current` per month: ACTIVE colleagues responsible
  for the KPI with a sent year, or without any number of the KPI yet, such as someone new), `secondary` (the employee's
  per quarter, null when none), `secondaryMoves` (what leaves it), `secondaryReceivers` (theirs per quarter) and `people`
  (everyone with the KPI in the department and the receivers, with the numbers of "adjust targets" below).
- Save: `reasonType` and `reason` (<= 500) required, at least one KPI, no duplicate KPI or receiver, `secondaryMode`
  MOVE / DROP, null only when no secondary target leaves (400); unknown KPI, or a leaver holding no target of the
  department, 404; a reason HR's record does not allow 409 `TARGET_INVALID_STATE`; `moves` required for `REASSIGN` (400) and
  not over the target, for the others what the DM saw: no longer what moves (achieved or targets changed since) 409
  `TARGET_INVALID_STATE`; year not sent 409 `TARGET_INVALID_STATE`; `fromMonth` ended, locked, running for `REASSIGN` or before the day of a
  `DEPARTMENT_CHANGE` 409 `PERIOD_LOCKED`; an average / ratio KPI, a receiver not responsible for the KPI, a value < 0, a missing value, a number for
  someone new before `joinedMonth`, or a month (or secondary quarter) not adding up to what moves 400. Writes the month
  rows (a quarter without months gets them, split evenly) and their quarters, years and team rows in one transaction, with
  change log (basis `TRANSFER`, period `M1`..`M12`, `Qn*` for secondary), audit; changed employees go to `RECONFIRM` and are
  notified after the commit. A receiver without the KPI gets an ACTIVE year, the quarters from the first month that moves
  and their months (earlier quarters stay without a target), and a `PENDING` acknowledgement when they had none. A secondary
  year left at 0 is removed; a receiver without one gets an ACTIVE secondary year with 4 quarters.
- History entry: `at`, `by` (name), `fromEmployeeId`, `reasonType` (null before 25/12/2026), `reason`, `cells`: `kpiCode`,
  `kpiName`, `unit`, `employeeId`, `employeeCode`, `employeeName`, `period`, `from`, `to`.

### Employee plan: adjust targets (DM, sent years, 25/12/2026)

Replaces `PUT /target-assignments/employee-plan/period`. The department's own numbers never change; what the DM may
decide takes effect at once and the managers of the branch are told, the rest becomes a request the BM answers:

| `kind` | `period` | What changes | Who decides |
|---|---|---|---|
| `MONTH` | `M1`..`M12`, open | a SUM or `BALANCE` KPI's numbers move between employees within the month; the total stays (a balance stays moved to the end of the year) | DM for a month that has not started, **BM** for the running month |
| `RATIO` | the first open quarter | an employee's level of an average / ratio KPI, from that quarter on (year, open quarters and months), also the first one of someone who joined during the year; a `BALANCE` KPI is refused, it changes by `MONTH` | **BM** when it gets easier and is easier than the department's level, or is given that way to someone new, else DM |
| `SECONDARY` | `Q1`..`Q4`, open | more secondary target of a SUM KPI (only added, never less) | **BM** (before the year is sent the DM gives it alone, `PUT …/secondary`) |

| Method | Path | Body / query | Success |
|---|---|---|---|
| `GET` | `/target-assignments/employee-plan/adjustment` | `?departmentId=&year=` | 200 (adjustment) |
| `POST` | `/target-assignments/employee-plan/changes` | `{ "departmentId", "year", "kind", "period", "reasonType", "reason", "cells": [{ "kpiId", "employeeId", "from", "to" }] }` | 200 `{ "applied": [codes], "requested": [codes] }` |
| `GET` | `/target-assignments/employee-plan/requests` | `?departmentId=` | 200 (requests of every year, latest first, at most 300) |
| `DELETE` | `/target-assignments/employee-plan/requests/{id}` | none | 204 (withdrawn) |

- Adjustment: `months` (12) and `quarters` (4): `index`, `code`, `state` (`ENDED` / `CURRENT` / `UPCOMING`), `open`;
  `employees`: `id`, `code`, `name`, `active`, `joinedMonth`; `kpis`: `kpiId`, `code`, `name`, `unit`, `groupName`, `aggregationType`,
  `direction`, the department's `year` and `quarters`, `waiting` (periods with an unanswered request) and `people`:
  `employeeId`, `year`, `quarters` 4, `months` 12 (targets, null without one), `actuals` 12 and `quarterActuals` 4 (null
  until the period starts), `yearActual` (the year so far), `secondary` 4; for a `BALANCE` the last balance read in the period. People are those who hold the KPI and those who can take it.
- `reasonType`: `MONTH` `REASSIGN` / `CUSTOMERS` / `CORRECTION` / `OTHER`; `RATIO` `HANDOVER` / `REASSIGN` / `CORRECTION` /
  `OTHER`; `SECONDARY` `NEW_CUSTOMERS` / `NEW_STAFF` / `AHEAD` / `OTHER`. `reason` (<= 500) is required.
- One request per KPI. 400: wrong kind, period or reason, no cell or no changed one, a duplicate, a value < 0 (or over
  100 for a KPI in percent), a KPI of the other sort, less secondary target, a number before `joinedMonth`. 404 unknown
  KPI. 409 `PERIOD_LOCKED` when the period ended or is locked; 409 `TARGET_INVALID_STATE` when the year is not sent,
  `from` is no longer the number in effect, the KPI already has a pending request for the period, or someone who has left
  or is about to would take more. 422 `TARGET_EMPLOYEE_ALLOCATION_SUM_MISMATCH` when a month does not keep its total, 422
  `TARGET_EMPLOYEE_NOT_ELIGIBLE` for an employee not responsible for the KPI.
- What takes effect is written in place on the `ACTIVE` month row (missing months are created, split evenly) and added to
  the employee's quarter and year and the team's year, quarter and month, so `trg_validate_target_children_sum` holds;
  someone without the KPI gets its rows as in a transfer; of an average / ratio only from the month they joined (`from` is 0).
  Change log `ADJUST` (basis `REALLOCATE`, period `M1`..`M12`, `YEAR` for a ratio, `Qn` for the first level of someone who
  had none, `Qn*` for secondary), audit; changed employees go to `RECONFIRM` and are notified.

### Change requests (BM, 25/12/2026)

Table `target_change_request` with one `target_change_request_line` per employee who held the KPI when it was sent
(migration `AddTargetChangeRequests`); nothing changes in `target_assignment` until the BM approves. A unique index allows
one `PENDING` request per department, KPI and period. A pending request whose period ended or was locked is `EXPIRED`
(worked out when read, not stored). Permission `target:manage`; the service only lets someone who manages the **branch**
read or answer them (403 for a DM), and never the one who sent it (403).

| Method | Path | Body / query | Success |
|---|---|---|---|
| `GET` | `/target-assignments/change-requests` | `?branchId=` | 200 (requests, latest first, at most 300) |
| `GET` | `/target-assignments/change-requests/{id}` | none | 200 `{ "request", "adjustment" }` (the adjustment above with this KPI only) |
| `POST` | `/target-assignments/change-requests/{id}/approve` | `{ "note": text or null }` | 200 (request) |
| `POST` | `/target-assignments/change-requests/{id}/reject` | `{ "note": text }` | 200 (request) |

- Request: `id`, `departmentId`, `departmentName`, `year`, `kind`, `period`, `kpiId`, `kpiCode`, `kpiName`, `unit`,
  `direction`, `status` (`PENDING` / `APPROVED` / `REJECTED` / `WITHDRAWN` / `EXPIRED`), `reasonType`, `reason`,
  `requestedBy`, `requestedAt`, `decidedBy`, `decidedAt`, `decisionNote`, `lines` (`employeeId`, `employeeCode`,
  `employeeName`, `from`, `to`).
- `note` is required to reject (400), <= 500. 404 unknown request. 409 `PERIOD_LOCKED` when expired, 409
  `TARGET_INVALID_STATE` when already answered (also by someone else at the same moment) or, on approve, when a number of
  the request changed since it was sent: the BM rejects it and the DM sends it again.
- Approving writes the numbers as above in one transaction, with the BM as the actor. The BMs of the branch get
  `TARGET_CHANGE_REQUESTED`, the DM who asked gets `TARGET_CHANGE_DECIDED`.

### Period detail (DM, sent years)

Once a year is sent (employee rows `ACTIVE`), the DM drills into it from the year list: year → quarter → month. Read
only; numbers are changed through "adjust targets". Permission `target:manage` (Dept), `DepartmentAccessGuard`,
`ApiResponse` envelope.

| Method | Path | Body | Success |
|---|---|---|---|
| `GET` | `/target-assignments/employee-plan/period?departmentId&year&period` | none | 200 (period detail) |

`period` is `YEAR`, `Q1`..`Q4` or `M1`..`M12` (400 otherwise). Response `data`:

```json
{
  "departmentId": "guid", "departmentName": "…", "year": 2026, "today": "2026-12-08",
  "closedDays": 48, "workingDays": 66, "closedThrough": "2026-12-07",
  "period": { "code": "Q4", "name": "Quý 4/2026", "startDate": "2026-10-01", "endDate": "2026-12-31", "state": "ENDED | CURRENT | UPCOMING" },
  "children": [{ "code": "M10", "name": "Tháng 10/2026", "startDate": "…", "endDate": "…", "state": "ENDED" }],
  "editable": true, "lockedReason": "null or text",
  "employees": [{ "id": "guid", "code": "NV002", "name": "…", "jobPositionName": "…", "teamName": "Team 1" }],
  "kpis": [{
    "kpiId": "guid", "code": "KPI_ACC_OPEN", "name": "…", "unit": "TK", "aggregationType": "SUM", "direction": "HIGHER_BETTER",
    "groupName": "Kinh doanh",
    "target": 190, "actual": 150, "closedActual": 148, "expected": 160, "departmentTarget": 190,
    "status": "SLOW", "statusReason": null,
    "children": [{ "code": "M10", "target": 60, "actual": 58 }],
    "series": [{ "label": "T10", "target": 60, "actual": 58 }],
    "employees": [{ "employeeId": "guid", "target": 20, "actual": 15, "closedActual": 15, "expected": 17,
                    "status": "SLOW", "statusReason": null, "derived": false,
                    "series": [{ "label": "T10", "target": 6, "actual": 5 }] }]
  }]
}
```

- `state`: `ENDED` once `endDate` is before today, `CURRENT` while today is inside the period, `UPCOMING` before it.
- `editable`: the period has not ended, the year is sent and the period is `OPEN`; `lockedReason` says why not.
- Targets come from the employee rows of the period (year, quarter under the year, month under the quarter, at any depth
  below the department, e.g. under a team). A quarter without month rows shows months split evenly (`derived: true`).
- `actual` is the sum (SUM), total value / observation count (AVG), numerator / denominator (RATIO, x100 for `%`) or average (other KPIs) of the employee's VALID actual progress dated in the period up to
  today; `null` when nothing was recorded, except a confirmed source, where a volume is a real 0. A `BALANCE` is the snapshot of
  the last closed day, added up over the employees. `closedActual`, `expected`, `status` and `statusReason` (Phase 6) are the shared
  calculation of `KpiProgressEvaluator`, so they equal `GET /my-targets/{year}/progress` and the sales dashboard: both numbers are at the
  last closed working day (`closedThrough`, `closedDays` of `workingDays`), and `expected` is `null` when it is unknown or the KPI has no
  pace. The KPI row is judged against the department's own target, or the employees' total when it has none; a department balance with a
  missing employee is `UNCLASSIFIED` / `SOURCE_PARTIAL` unless already met. `series` is by month for a year or quarter and by week (days 1-7, 8-14, …) for a month.

## Mid-term adjustment (Target Allocation v3, D12/D13)

Once a tier is published (`ACTIVE`), the **only** way to change its values is this flow — the regular
`PUT .../quarter-split`, `PUT .../kpis/{kpiId}/allocation` and `PUT .../employee-allocation` all reject an edit of
an already-`ACTIVE` row (409 `TARGET_INVALID_STATE`). Writes go through the existing versioning columns on
`target_assignment` (R4): the old row is marked `SUPERSEDED` (`EffectiveTo = today`) and a new `ACTIVE` row is
inserted at `Version + 1` with `PreviousVersionId` pointing at it and `ChangeReason` set from the request. Every
changed leaf value gets one `TargetChangeLog` entry (`action: ADJUST`). All routes require permission
`target:manage` and department scope via `DepartmentAccessGuard`.

| Method | Path | Body | Success |
|---|---|---|---|
| `PUT` | `/target-assignments/{deptYearId}/employee-allocation/adjust` | `{ "employees": [{ "employeeId", "year", "q1", "q2", "q3", "q4" }], "changeReason" }` | 200 |
| `POST` | `/target-assignments/{branchYearId}/departments/{departmentId}/remind` | none | 200 |

`changeReason` is required (400 `VALIDATION_ERROR` if blank). The branch and its departments change through a version ("Year
plan: new version, edit, impact, apply"), not here.

`PUT …/employee-allocation/adjust` (the DM's "send again") since 25/12/2026: numbers that only move between employees in the
running quarter, and an average / ratio level that gets easier than the department's, are 409 `TARGET_INVALID_STATE` (they go
through "adjust targets"); an average / ratio KPI is compared person by person, not summed. Since 26/12/2026 someone who is
no longer responsible for the KPI (left, other work) stays in the request with the numbers they have: only a changed number
of theirs is 422 `TARGET_EMPLOYEE_NOT_ELIGIBLE`. The months of a quarter follow it: ended or locked ones stay, the open ones
share the difference in proportion to their numbers (409 `PERIOD_LOCKED` when they cannot), and an average / ratio takes the
new level. The branch managers get a `TARGET_REVISED` notification (`NORMAL`) per KPI sent again.

### `PUT /{deptYearId}/employee-allocation/adjust` (DM, tier 3)

DM redistributes one department-year KPI row's employee allocation. The request is the **full** employee set
already assigned this KPI (same all-or-nothing rule as tier 2's adjust). Same sum/eligibility validation as `PUT
.../employee-allocation` (422 `TARGET_EMPLOYEE_ALLOCATION_SUM_MISMATCH` / `TARGET_EMPLOYEE_QUARTER_SUM_MISMATCH` /
`TARGET_EMPLOYEE_NOT_ELIGIBLE`) and locked-quarter rule; requires tier 3 to already have been published at some
point for this KPI (409 `TARGET_INVALID_STATE` if no employee-year row exists at all yet, besides superseded
history — use the regular `PUT` first). A row left `DRAFT` by a tier-2 adjustment that reopened this department as
mismatched (see above) counts the same as `ACTIVE` here. **D12**: every
employee whose year or quarter values actually change has their `EmployeeTargetAck` flipped — `CONFIRMED` or
`PENDING` → `RECONFIRM`, `confirmedAt` cleared — and gets a best-effort `TARGET_REVISED` notification telling them
to reconfirm. Response: same shape as `GET .../employee-allocation`.

### `POST /{branchYearId}/departments/{departmentId}/remind` (BM, W8)

One-off reminder to the department's manager to rebalance and (re)publish tier 3; no body, no state change besides
the notification. `departmentId` must be a direct child department of `branchYearId`'s branch (422 `VALIDATION_ERROR`
otherwise, reusing `TARGET_DEPARTMENT_NOT_IN_BRANCH`'s rule). Response `data`:
`{ "sentAt": "...", "recipientEmployeeId": "guid or null", "sent": true|false }` — `sent: false` (no error) when the
department has no resolvable manager.

## Progress rollup (W1/W2/W8)

Read-only per-department x KPI overview: target vs. achieved (reconciled actuals only) and how far tier 3 has
gotten for each department. Reuses the branch-year anchor like quarter-split/allocation.

| Method | Path | Body | Success |
|---|---|---|---|

Response `data`:

```json
{
  "branchYearId": "guid",
  "year": 2027,
  "kpis": [
    {
      "kpiId": "guid", "kpiCode": "KPI_NFI", "kpiName": "...", "unit": "VND",
      "departments": [
        {
          "departmentId": "guid", "departmentName": "Phòng Giao dịch", "deptYearId": "guid",
          "target": 1200000000, "achieved": 780000000, "achievedPercent": 65.0,
          "allocatedToEmployeesPercent": 100.0, "employeesTotal": 14, "employeesConfirmed": 9
        }
      ]
    }
  ]
}
```

- Only allocatable (`SUM`) KPIs appear, same rule as the Phase 2 allocation routes; a department with no dept-year
  row for that KPI is omitted from its `departments` array.
- `achieved`: sum of VALID (reconciled) `ActualProgress` over the department-year row's whole descendant tree
  (dept-quarter + employee-year + employee-quarter), dated within the year period — never counts a result still
  `IN_REVIEW`.
- `allocatedToEmployeesPercent`: Σ employee-year targets under this department/KPI ÷ the department year target
  x 100; `0` when tier 3 has not been allocated at all yet.
- `employeesConfirmed`: employees assigned this KPI in this department whose own `(employee, year)`
  `EmployeeTargetAck` is `CONFIRMED`. The ack is per employee-year (covers every KPI together), not per KPI, so
  this reflects each employee's overall-year confirmation, not a per-KPI one.

## Ceiling/floor warning (D9, removed 15/12/2026)

Removed with the suggestion engine (see below). The `targetSuggestionCeilingPercent` system parameter is no longer read.

## Deferred (not in this increment)

The following Target Allocation v3 decisions are **not yet implemented** and are tracked as follow-up work (see
`docs/BE_STATUS.md`): jointly-optimized tier 2/3 quarter rounding (the "Open
issues" note below still applies — each unit's quarters are rounded independently, not as a matrix, so the
cross-unit quarter sum can still need a manual nudge after a suggestion).

## Phase 2.1+ (deprecated, unchanged): departments, quarters, confirm

These endpoints are **deprecated** but kept for backward compatibility. Use Phase 2 endpoints instead.

| Method | Path | Body | Success |
|---|---|---|---|

## Rules

- R1: department year targets add up to at least the branch year target (else 422 `TARGET_DEPARTMENT_SUM_BELOW`).
- R2: a department's quarters add up to at least its year target (else 422 `TARGET_QUARTER_SUM_BELOW`).
- R3: allocation creates `DRAFT` rows; `confirm` sets them `ACTIVE` and creates month/week/day rows.
- R4: changing an `ACTIVE` row marks it `SUPERSEDED` and inserts `Version + 1` with `changeReason`.
- R5: the split is weighted by working days (Mon-Fri); the last part takes the rounding remainder. If no WEEK periods exist, days hang directly under the month. **Out of scope for the year-target import**; untouched by phase 1.
- R6: the period must be `OPEN` (else 409 `TARGET_PERIOD_NOT_OPEN`).
- R7: each department must be a direct child of the branch (else 422 `TARGET_DEPARTMENT_NOT_IN_BRANCH`).
- **R8 (revised, D9): the year-target import is partial, not all-or-nothing.** Preview classifies every row; commit
  writes only the rows without errors and reports `committed`/`skipped` counts (MSG32 "Đã nhập x/y dòng, z dòng lỗi").
  A file-level problem (wrong template, missing `Mã KPI`/`Năm {year}` header, wrong branch) still rejects the whole
  file before any row is read. Commit with zero valid rows returns 422 `TARGET_IMPORT_NO_VALID_ROWS`. The Employee/
  Organization import is unaffected and stays all-or-nothing.
- R9 (G6): importing over a branch-year target that is still `DRAFT` replaces it in place and marks any DRAFT
  quarter/department child `NEEDS_REVIEW: re-imported` (`needsReview: true` in the commit response, no migration in
  phase 1). Importing over an `ACTIVE` branch-year target is blocked: 409 `TARGET_INVALID_STATE` ("revise targets via
  allocation", D5).

## Behaviour fixed by the database rules (found while testing against Postgres)

- `confirm` needs exact sums, not "at least": the DB trigger `validate_target_children_sum` requires ACTIVE children of an ACTIVE SUM-KPI parent to add up exactly. `PUT` still accepts a sum at or above the parent (R1/R2), but `confirm` returns 422 `TARGET_INVALID_STATE` unless the quarters equal the department year target (and, once every department is confirmed, the departments equal the branch year target).
- The branch-year row turns `ACTIVE` only after every department-year row under it is `ACTIVE`.
- `PUT .../departments` and `PUT .../quarters` replace the full set: the sum check uses only the items in the request, so send every department or quarter each time.
- Changing an `ACTIVE` row needs `changeReason`, otherwise 400.
- DAY periods sit directly under MONTH in the database, and ACTIVE children must sum to the parent, so only months and days are stored (daily rows hang off the month row). Week totals are derived from the day rows by date, and no WEEK target rows are written.
- Generated month and day rows take the next free version for their period (unique index on KPI, department, period, version), so a re-confirm produces version 2, 3 and so on.
- A quarter or year target that already exists for the same department and KPI outside this allocation (for example the seeded 2026-Q4 targets) returns 409 `TARGET_INVALID_STATE`.

## Error codes

**Year target import (Phase 1)**: `TARGET_IMPORT_KPI_NOT_FOUND`, `TARGET_IMPORT_KPI_INACTIVE`, `TARGET_IMPORT_INVALID_VALUE`,
`TARGET_IMPORT_UNIT_MISMATCH`, `TARGET_IMPORT_YEAR_COLUMN_MISSING`, `TARGET_IMPORT_BRANCH_MISMATCH`,
`TARGET_IMPORT_FORMULA_NOT_CALCULATED`, `TARGET_IMPORT_PREV_YEAR_MISMATCH` (warning), `TARGET_IMPORT_NO_VALID_ROWS`,
plus the generic `DATA_IMPORT_DUPLICATE_CODE`, `DATA_IMPORT_REQUIRED`.

**Quarter split & allocation (Phase 2)**: `TARGET_QUARTER_SUM_MISMATCH`, `TARGET_ALLOCATION_SUM_MISMATCH` (MSG14),
`TARGET_DEPT_QUARTER_SUM_MISMATCH` (BR-24), `TARGET_QUARTERS_NOT_READY`, `TARGET_DEPARTMENT_NOT_ELIGIBLE`,
`TARGET_PUBLISH_BLOCKED`, plus reused `PERIOD_LOCKED`, `TARGET_INVALID_STATE`.

**Employee allocation (Phase 3)**: `TARGET_TIER_NOT_PUBLISHED`, `TARGET_EMPLOYEE_NOT_ELIGIBLE`,
`TARGET_EMPLOYEE_ALLOCATION_SUM_MISMATCH`, `TARGET_EMPLOYEE_QUARTER_SUM_MISMATCH`, `TARGET_EMPLOYEE_PUBLISH_BLOCKED`,
plus reused `PERIOD_LOCKED`.

**Mid-term adjustment**: reuses the Phase 2/3 sum/eligibility codes above (`TARGET_QUARTER_SUM_MISMATCH`,
`TARGET_ALLOCATION_SUM_MISMATCH`, `TARGET_DEPT_QUARTER_SUM_MISMATCH`, `TARGET_EMPLOYEE_ALLOCATION_SUM_MISMATCH`,
`TARGET_EMPLOYEE_QUARTER_SUM_MISMATCH`, `TARGET_EMPLOYEE_NOT_ELIGIBLE`) plus `TARGET_INVALID_STATE` (409, not yet
published / already superseded), `PERIOD_LOCKED`, generic `VALIDATION_ERROR` (missing `changeReason`, or a
department/employee added or removed from the full set), and `TARGET_DEPARTMENT_NOT_IN_BRANCH` (remind).

**Deprecated (Phase 2.1+)**: `TARGET_DEPARTMENT_SUM_BELOW`, `TARGET_QUARTER_SUM_BELOW`, `TARGET_PERIOD_NOT_OPEN`.
`TARGET_DEPARTMENT_NOT_IN_BRANCH` is reused by the `remind` endpoint above (no longer deprecated-only).

`PERIOD_LOCKED` (409, BR-29): read-only when the period has status `LOCKED`/`CLOSED` or `EndDate < today`. See `PERIOD_LOCK_CONTRACT.md`.

`TARGET_IMPORT_INVALID` (old 2-column parser's file-level error) is retired along with that parser.

## Sequence

```mermaid
sequenceDiagram
    autonumber
    actor BM as Branch Manager
    participant API as TargetAssignmentController
    participant SVC as ITargetImportService
    participant DB as PostgreSQL
    BM->>API: POST /import/preview?branchId&year (Excel)
    API->>SVC: PreviewAsync
    SVC->>SVC: read sheet, validate V1-V14, classify
    SVC-->>BM: 200 preview (rows, summary, quarterRatios)
    BM->>API: POST /import/commit?branchId&year (same Excel)
    API->>SVC: CommitAsync (re-read and re-validate the file)
    SVC->>DB: BEGIN, upsert Branch-Year (DRAFT), AuditLog, COMMIT
    SVC-->>BM: 201 { targets, committed, skipped, needsReview }
    BM->>API: PUT /{branchYearId}/departments
    SVC->>SVC: R7, R1
    SVC->>DB: Upsert Dept-Year (DRAFT)
    BM->>API: PUT /{deptYearId}/quarters
    SVC->>SVC: R2
    SVC->>DB: Upsert Dept-Quarter (DRAFT)
    BM->>API: POST /{deptYearId}/confirm
    SVC->>DB: BEGIN, set ACTIVE, split month/week/day, COMMIT
    BM->>API: GET /tree?compareYear=2025
    SVC-->>BM: nodes with target, allocated, actual, last year
```

## Suggestion engine (removed 15/12/2026)

`POST /target-suggestions/{year}` and its D9 ceiling/floor warning are removed: only the old target overview
(`/target-overview`, removed with it) called them. The year plan and the employee plan compute their own suggestions;
the rounding helpers stay in `SuggestionMath` (`StepFor`: 10 triệu for money in the KPI unit, 1 for counts).

## Employee side: "my-targets" (Target Allocation v3, BR-36)

Once tier 3 (employee allocation) is published, the employee sees their own targets, confirms them, leaves
feedback with an optional proposed value, and tracks quarter progress. Permission: `[Authorize]` only — the
caller's employeeId is always derived server-side from the authenticated account (same pattern as
`target-assignments/mine`), so no `target:manage` permission is needed to see or confirm one's own data. The DM
reply action is the one exception: it requires `target:manage` at `Department` scope (reuses the Phase 2/3
department-access rule), scoped to the replying DM's own department.

| Method | Path | Body | Success |
|---|---|---|---|
| `GET` | `/my-targets/{year}` | none | 200 |
| `POST` | `/my-targets/{year}/confirm` | none | 200 |
| `POST` | `/my-targets/{year}/feedback` | `{ "kpiId", "reason", "proposedYear"?, "proposedQ1".."proposedQ4"? }` | 201 |
| `POST` | `/my-targets/feedback/{feedbackId}/reply` | `{ "reply" }` | 200 |
| `GET` | `/my-targets/{year}/progress?period=` | none | 200 |
| `GET` | `/my-targets/feedback?departmentId=` | none | 200 |
| `GET` | `/my-targets/{year}/change-log?employeeId=&kpiId=` | none | 200 |
| `GET` | `/my-targets/{year}/my-feedback?kpiId=` | none | 200 |
| `GET` | `/my-targets/{year}/kpis/{kpiId}/contributions` | none | 200 |

### `GET /my-targets/{year}`

Response `data`:

```json
{
  "year": 2027,
  "employeeId": "guid",
  "employeeName": "Hoàng Thu Hà",
  "departmentId": "guid",
  "departmentName": "Phòng Giao dịch",
  "ackStatus": "PENDING",
  "confirmedAt": null,
  "kpis": [
    {
      "kpiId": "guid",
      "kpiCode": "KPI_ACC_OPEN",
      "kpiName": "Số tài khoản mở mới",
      "unit": "TK",
      "aggregationType": "SUM",
      "year": 120,
      "q1": 25, "q2": 25, "q3": 25, "q4": 45,
      "previousYearTarget": 100,
      "previousYearActual": 95,
      "previousYearQuarters": [20, 25, 24, 26],
      "changed": true,
      "changedOldValue": 100,
      "changedNewValue": 120,
      "hasFeedback": false,
      "feedbackAnswered": false,
      "secondary": { "year": 8, "quarters": [0, 2, 3, 3] }
    }
  ]
}
```

- `ackStatus` is one of `PENDING` (tier-3 just published, not yet confirmed), `CONFIRMED`, `RECONFIRM` (a
  mid-term adjustment changed a KPI after the employee had confirmed, D12/D13). No `EmployeeTargetAck` row yet
  reads as `PENDING` with `confirmedAt: null`.
- `changed`/`changedOldValue`/`changedNewValue` come from the structured `TargetChangeLog` (D10): the latest
  `ADJUST`/`MANUAL` entry for that employee + year + KPI's `YEAR` period, if any. What an employee proposed
  (`FEEDBACK`) changes no target and is not counted.
- `year` and `q1..q4` are the primary target; `secondary` is what the manager gave on top (null when none). A quarter is null
  when the KPI was given later in the year.
- `previousYearTarget`/`previousYearActual` mirror the Phase 2/3 fields one tier down: last year's `ACTIVE`
  employee-year row and the employee's VALID `ActualProgress` for that KPI over last year's dates, aggregated as `achieved` below.
- `hasFeedback` is true when the employee sent feedback on this KPI, `feedbackAnswered` when the latest one has a reply.

### `POST /my-targets/{year}/confirm`

No body. Creates the `EmployeeTargetAck` row (status `CONFIRMED`) if none exists yet, or flips `PENDING`/
`RECONFIRM` to `CONFIRMED`. 409 `TARGET_ACK_INVALID_STATE` if already `CONFIRMED`. Response `data`:
`{ "year": 2027, "ackStatus": "CONFIRMED", "confirmedAt": "2027-01-10T09:00:00Z" }`.

### `POST /my-targets/{year}/feedback`

Request: `kpiId` must be one of the caller's own year-target KPIs for that year (404 `NOT_FOUND` otherwise).
`reason` is required, ≤ 500 characters (400 `MAX_LENGTH_EXCEEDED`, MSG08-style). `proposedYear`/`proposedQ1..4`
are optional; when the KPI is `SUM`-aggregated and a proposed year is given, Σ proposed quarters must equal it
exactly (quarter 4 for a `BALANCE`; 422 `TARGET_FEEDBACK_PROPOSED_SUM_MISMATCH`); the year alone may be proposed. Writes one `TargetAssignmentFeedback` row (reusing the
existing `COMMENT` type, extended with the `proposed*` columns) and one `TargetChangeLog` entry
(`action: FEEDBACK`), and tells the managers of the employee's department (`TARGET_FEEDBACK_SENT`). 201 with the created
`TargetFeedbackDto`:

```json
{
  "id": "guid", "year": 2027, "kpiId": "guid", "kpiCode": "KPI_NEW_CUST", "kpiName": "Khách hàng mới", "unit": "KH",
  "aggregationType": "SUM", "employeeId": "guid", "employeeCode": "NV032", "employeeName": "Phạm Thu Hương",
  "reason": "…", "currentYear": 102, "currentQuarters": [22, 26, 26, 28],
  "proposedYear": 92, "proposedQuarters": [12, 26, 26, 28],
  "reply": null, "repliedByName": null, "repliedAt": null, "createdAt": "2027-01-18T02:20:00Z"
}
```

`current*` are the primary targets in effect now, so a proposal that was followed shows no difference any more.

### `POST /my-targets/feedback/{feedbackId}/reply`

DM-only (`target:manage` at `Department` scope, checked against the feedback owner's department). `reply` is
required, ≤ 500 characters. Sets `reply`, `repliedBy` (the employee behind the account), `repliedAt` on the feedback row,
writes a `TargetChangeLog` entry (`action: REPLY`) and tells the employee (`TARGET_FEEDBACK_REPLIED`). 404 `NOT_FOUND` for an unknown feedback id; 403 `FORBIDDEN` when the
DM is out of department scope.

### `GET /my-targets/{year}/progress?period=`

`period` is `YEAR` (default), `Q1`, `Q2`, `Q3` or `Q4`. For each of the caller's KPIs: `achieved` sums only VALID
`ActualProgress` (the auto-reconciled pipeline) over the period's dates — it never counts a `WorkTransaction`
still `IN_REVIEW`. `inReviewCount` is that still-pending count, reported separately so the UI can show it without
inflating the achieved bar. SUM adds the values; AVG is total value / observation count; RATIO is numerator / denominator (x100 when
the unit is `%`), both rounded to 2 decimals; NO_AGGREGATION is the latest reading; BALANCE is the closing balance. `achieved` and `achievedPercent` are
the latest total and are `null` when there is no data (never `0`).

Phase 6 (23/12/2026, replaces the D16 pace marks): `paceStatus` and `statusReason` are those of the sales dashboard
(`MY_DASHBOARD_SALES_CONTRACT.md`, `KpiRiskClassifier`), taken at the last closed working day: `MET`, `ON_TRACK`, `SLOW`, `AT_RISK`,
`NOT_MET`, `NOT_STARTED`, `NO_TARGET`, `NO_DATA`, `UNCLASSIFIED`. For a `SUM` KPI the expected value is the sum of the employee's month
targets that are over plus the closed share of the current month; a needed month without a target makes it unknown (`NO_PLAN`).
`expectedPacePercent` = expected value / target × 100 for `SUM`, else `null`. `adherenceRate` = closed Actual / expected value × 100, or the
growth adherence of a balance, whose opening plan is the target of the month before the period; the target of a balance is the one of
the viewed period, or the year target when that period has none (thresholds follow the same rule). A volume without a target for the
period answers `target` 0 and `NO_TARGET`.
`sourceCompleteThrough` and the reasons `SOURCE_UNKNOWN` / `SOURCE_LATE` follow "Source completeness" of the same contract.
Response `data`:

```json
{
  "year": 2027,
  "period": "2027-Q1",
  "kpis": [
    {
      "kpiId": "guid", "kpiCode": "KPI_ACC_OPEN", "kpiName": "Số tài khoản mở mới", "unit": "TK",
      "progress": {
        "target": 25, "achieved": 18, "inReviewCount": 3,
        "achievedPercent": 72, "expectedPacePercent": 65, "paceStatus": "ON_TRACK",
        "adherenceRate": 110.77, "statusReason": null, "sourceCompleteThrough": "2027-01-15"
      }
    }
  ]
}
```

### `GET /my-targets/feedback?departmentId=` (DM, 28/12/2026)

DM-only (`target:manage` at `Department` scope, checked against `departmentId`). Every feedback of the employees of the
department and of its teams, all years, newest first, as `TargetFeedbackDto` (above).

### `GET /{year}/change-log?employeeId=&kpiId=` (W11 drawer)

Allowed for the employee themselves, or their DM (`target:manage` at `Department` scope against the employee's
department; 403 `FORBIDDEN` otherwise). Returns the employee's `TargetChangeLog` rows for `year`, newest first;
`kpiId` narrows it to one KPI. Response `data`: array of
`{ "id", "occurredAt", "action", "tier", "kpiId", "kpiName", "unit", "period", "oldValue", "newValue", "basis" }`
(`action` is one of `SUGGEST`/`MANUAL`/`PUBLISH`/`ADJUST`/`FEEDBACK`/`REPLY`).

### `GET /{year}/my-feedback?kpiId=` (employee, E5)

The caller's own feedback history (with any DM reply), newest first; `kpiId` narrows it to one KPI. Same shape as
`GET .../feedback` above, scoped to the caller instead of a department (no `target:manage` needed, same as the
other `my-targets` routes).

### `GET /{year}/kpis/{kpiId}/contributions` (employee, E5)

The reconciled (or still-pending) transactions behind the caller's own result for one KPI/year. 404 `NOT_FOUND`
if the caller has no target for that KPI/year. Response `data`: array of
`{ "id", "transactionDate", "transactionCode", "cifCode", "referEmployeeCode", "amount", "status" }`. `status` is
`AUTO_RECONCILED` (matched to an imported transaction), `NOT_MATCHED`, or `IN_REVIEW` (still pending); `amount` is
the KPI-contribution value (`WorkResultItem.Value`), not necessarily the raw transaction amount.
`transactionCode`/`cifCode`/`referEmployeeCode` are `null` for a manually-entered actual with no transaction link.

### `MyTargetKpiRowDto` addition

`GET /{year}` rows now also carry `ceilingWarningPercent` (decimal, default informational only): the D9
`targetSuggestionCeilingPercent` SystemParameter value, read live — the same ceiling band the suggestion engine
warns against. `aggregationType` (SUM/RATIO/AVG/NO_AGGREGATION/BALANCE) was already present on this row.

### Deferred (not in this increment)

Employee-level Excel import for tier 3 (bulk-editing the employee-allocation grid from a spreadsheet, mirroring
the Phase 1 branch-year import) is not implemented; employee allocation is entered through the grid (`PUT
.../employee-allocation` / `.../adjust`) only. Tracked as follow-up if the BM/DM screens need it.

### Error codes (Employee side)

`TARGET_FEEDBACK_PROPOSED_SUM_MISMATCH`, `TARGET_ACK_INVALID_STATE`, plus reused `NOT_FOUND`, `FORBIDDEN`,
`MAX_LENGTH_EXCEEDED` (MSG08).
