---
name: api-test-writer
description: Use when writing a GB-xxx test case table plus real-run evidence for a G54/BPMS endpoint or screen — BE via curl/Swagger on http://localhost:5000, FE via the running app on http://localhost:4200 (responsive, interactions, page states, i18n). Triggers on "viết test case", "test API GB-xxx", "bằng chứng test", "chụp evidence", "api-cases", "file test xlsx cho ticket", or when a PR/branch needs a BE and/or FE test sheet — even if the user does not name this skill.
---

# G54 API / UI test writer

Output for one Jira ticket lives in `docs/testing/<JIRA>/` (see `GB-633`, `GB-654`, `GB-878` as references). Job: write the cases, run them for real, keep evidence, only then fill Passed/Failed.

## Step 0 — Scope

`git diff --name-only prod...HEAD` (main branch is `prod`; PRs usually target `dev`):
- `backend/**` changed → BE part (Steps 1–5).
- `frontend/**` changed → FE part (Step FE).
- Both → **two separate sheets**: `<JIRA>-BE` and `<JIRA>-FE`. Never merge them or drop one.

Get the Jira key from the branch name (`GB-654-fe-...` → `GB-654`); if absent, ask once. Reporter = the user's short name used in existing files (e.g. `QuanNT`); ask if unknown.

## Step 0.1 — Context

1. Read the feature contract `docs/api/<FEATURE>_CONTRACT.md` first, then the controller (`backend/src/G54.Api/Controllers`), BLL service/validator/DTOs (`G54.BLL`), and the `[HasPermission(...)]` attribute. Expected results come from the contract + code, not guesses.
2. Use GitNexus (`query` / `context` / `route_map`) to find the route's handler and the detail endpoint linked from a list.
3. Credentials and URLs: load the `read-env` skill. Never print full passwords or tokens.
4. Seed data (`backend/src/G54.DAL/Scripts/seed_dev_data.sql`, `DatabaseSeeder.cs`) — reuse, do not invent:

| Account | Employee | Role |
|---|---|---|
| `admin@bpms.com` | bootstrap admin | full permissions (needs `BOOTSTRAP_ADMIN_ENABLED=true`) |
| `sysadmin@bpms.com` | NV013 | SYSTEM_ADMIN |
| `manager@bpms.com` | NV011 | DEPT_MANAGER |
| `verifier@bpms.com` | NV014 | VERIFIER |
| `employee@bpms.com` | NV012 | EMPLOYEE |
| NV001 / NV002, NV003 / NV004–NV010 (`*@progest.local`) | | BRANCH_MANAGER / DEPT_MANAGER / EMPLOYEE |

Demo accounts use `SEED_DEMO_PASSWORD`. If a case needs data the seed lacks, create it through the API and say so in the precondition; restore changed config afterwards (record old value → change → put back).

## Step 1 — Project API conventions (for expected results)

Source: `docs/api/API_CONVENTIONS.md`.
- Root routes, kebab-case plural (`/audit-logs`, `/verifications/{submissionId}/dossier`). No `/api` prefix.
- Query params: use the exact names Swagger shows (PascalCase from `[FromQuery]` DTO, e.g. `Status`, `Keyword`, `Page`, `PageSize`).
- Auth: `POST /auth/login` → `Authorization: Bearer <token>`.
- Success: `ApiResponse<T>` `{ success: true, status: 200, data, message, errorCode, errors, traceId, title, pagination }`; lists use `PagedResult<T>` `{ items, totalCount, page, pageSize }`, default `page=1`, `pageSize=20` unless the contract says otherwise.
- Business errors: `success: false`, Vietnamese `message`, `errorCode` and `title` from `G54.BLL.Common.Constants.ErrorCodes` (`VALIDATION_ERROR`, `NOT_FOUND`, `FORBIDDEN`, `CONFLICT`, domain codes like `PERIOD_LOCKED`...), `errors`, `traceId`, `status`.
- **401 (no/invalid token), 403 from `[HasPermission]` and login rate limit are framework `ProblemDetails`, not `ApiResponse`** — write expected results accordingly; check the actual body before asserting `errorCode`.
- Model-binding errors (e.g. missing required body field) return 400 with English `errors` ("The X field is required."). Note it, do not mark Failed for language alone.
- Every response carries `X-Trace-Id`; creates return 201 + `Location`.
- Item fields: copy from the real response DTO, never from another endpoint.

## Step 2 — Cases by the 9 standard groups

Case id `<JIRA>-NN` in this order. Skip a group that does not apply with a one-line reason (e.g. config API: no paging/filter/scope).

| # | Group | Check |
|---|---|---|
| 01 | Default | No query: 200, only records in caller's default filter/scope, documented sort order, all fields present, page=1, pageSize=20 |
| 02 | Status filter | `Status=X` returns only X; data covers every valid value |
| 03 | Secondary enum filter | One call per value; a value with no seed data returns `items=[]` and evidence must say so — it does not prove the definition |
| 04 | Keyword | Matches each documented field, case-insensitive (`ILIKE`); unknown keyword (`zzz`) → `items=[]`, `totalCount=0` |
| 05 | Paging | `Page=2&PageSize=2` correct rows and `totalCount`; `Page=999999` → `items=[]`, not 500; PageSize limits if coded |
| 06 | Invalid params | Bad enum / bad date range / Page=0 etc. → 400 `VALIDATION_ERROR` with the exact validator message |
| 07 | Data scope | Own department + children only; not other departments; not own submissions where the rule says so |
| 08 | Authorization | No token 401; seeded role lacking the permission 403 |
| 09 | Detail link | Take first id from the list, call the detail endpoint: 200, consistent with list |

For write endpoints add: valid write + re-read (GET) to prove persistence, each validator rule, state conflicts (409 / domain `errorCode`), not-found id (404), and confirm the DB is unchanged after a failed write.

**No duplicates:** one representative case per behavior. Shared paging/auth/validation middleware across several endpoints in a PR → test once, write "Dùng chung cơ chế, đã test ở <JIRA>-NN" for the rest. Merge variants of the same code path into one case with several test data rows. Add extra cases (sort, combined filters, special characters, soft delete) only when the code has that branch.

## Step 3 — Table

7 columns in order: `Test case# | Test case | Precondition | Test steps | Test data | Expected result | Result`.
- Precondition: account + required data; "Như <JIRA>-01" + difference; "—" if none.
- Steps: `GET /path?query`; number multi-step (1. 2. 3.).
- Expected: status code, fields, counts, order, exact `errorCode`/message. Nothing vague.
- Result stays empty until run. Then `Passed — <short proof, evidence ids>` or `Failed — <what differed>`.
- Vietnamese descriptions; field/enum/route names stay English.

Store the table as `docs/testing/<JIRA>/cases.json` (`{ "jira", "reporter", "cases": [{ id, name, precondition, steps, data, expected, result }] }`, same shape as `GB-633/cases.json`) and export `docs/testing/<JIRA>/<JIRA> - <Reporter> - <Feature>.xlsx` with the `xlsx` skill: tab `Test` = the table, one tab per case id with its evidence image(s).

## Step 4 — Run and collect evidence

1. API must be up: `curl -s http://localhost:5000/health`. If not, ask the user to run `./run.ps1` (do not start servers via Bash).
2. Log in per role, call each case, append one JSON line per call to `docs/testing/<JIRA>/evidence/<JIRA>-NN.jsonl`:
   `{"case","label","time","account":"<email> (Bearer ***che***)","method","url","requestBody","status","traceId","headers":[...],"body"}`.
   Mask tokens and passwords everywhere.
3. Screenshot each call as `shots/<JIRA>-NN-<k>.png` (Swagger UI at `http://localhost:5000/swagger` via the browser pane, showing Request URL, code, response body, `x-trace-id`; hide the curl block). Multi-call cases (03, 05, 06, 08) need one per call.
4. Compare body vs expected, then fill Result. Mismatch → Failed with description. Never edit expected to match, never change production code to force a pass. Report real bugs to the user separately.
5. Cannot run (no server/DB/credentials) → leave Result empty and tell the user; never fabricate screenshots or responses.

## Step 5 — Automated tests (only when asked)

- Project: `backend/tests/G54.UnitTests` (xUnit). Follow existing `*HttpTests.cs` (HTTP pipeline, envelope, auth) and `*ServiceTests.cs`/`*PostgresTests.cs` patterns — no new framework.
- One test per case, name contains the id: `GB654_01_Default_ReturnsNewestFirst`. Arrange/Act/Assert with concrete asserts (ids, order, `totalCount`, `errorCode`), not just 200.
- Group 03 → `[Theory]` per enum value; group 08 → separate 401 and 403 tests.
- Run `dotnet test --filter "FullyQualifiedName~GB654"`, then `./scripts/codereview-backend.ps1`.

## Step FE — UI tests (when `frontend/**` changed)

Run the real app (`http://localhost:4200`, user starts it with `./run.ps1`; open it with the browser pane), log in with a seed account, screenshot every case to `docs/testing/<JIRA>/fe-shots/<JIRA>-FE-NN-<what>.png`. Same 7-column table, ids `<JIRA>-FE-NN`.

| # | Group | Check and capture |
|---|---|---|
| FE-01 | Responsive | 375×812, 768×1024, ≥1280 (`resize_window`, reset to desktop after). No broken layout or horizontal overflow; tables/menus scroll or collapse |
| FE-02 | Controls | Every control actually in the component template: dropdowns, autocomplete, filters (apply, combine, clear), sort, paging, action buttons, dialogs/confirm. Before + after shots |
| FE-03 | Page states | Loading, data, empty, API error (4xx/5xx/offline), no permission (403 / hidden button), form validation, success/fail toast, disabled while submitting |
| FE-04 | i18n | Switch vi ↔ en live; no hardcoded text (`translations.vi` / `translations.en` same keys); long strings do not break layout |
| FE-05 | API match | Network request route/params match the contract; displayed data matches the response |

Read the template first and list only controls that exist. Bugs → Failed with screenshot. FE unit test log (`npm test -- --watch=false`) may be saved as `fe-unit-test.log` as extra evidence.

## Final report

Number of cases, skipped groups + reason, Passed/Failed/not-run per case, paths to `cases.json`, evidence, shots, xlsx and any test files. Bugs found go to the user, not silently fixed.

## Checklist

- [ ] BE + FE changed → both `<JIRA>-BE` and `<JIRA>-FE` sheets exist
- [ ] No duplicate BE cases for shared paging/auth/validation
- [ ] All 9 groups present or skipped with a reason
- [ ] 401, 403, 400 `VALIDATION_ERROR`, past-last-page covered (where applicable)
- [ ] Ids match across table, evidence, shots and test names
- [ ] Expected results concrete and checked against contract + code
- [ ] Passed only with real-run evidence; tokens/passwords masked; changed config restored
- [ ] FE: 3 responsive sizes, each real control, each page state, vi/en
