---
name: backend-feature
description: Use when adding or changing ASP.NET Core controllers, BLL services, DAL entities, repositories, DTOs, validators, permissions, or backend tests in G54.
---

# Backend Feature (Strict Standard)

## Layout & Dependency Rule

```text
backend/
  G54.sln
  src/G54.Api          Thin HTTP controllers, auth/permission attributes, middleware, hubs, Program.cs
  src/G54.BLL          Services, interfaces, DTOs, validation, RBAC/scope guards, domain math
  src/G54.DAL          AppDbContext, entities, migrations, embedded SQL seeds, DatabaseSeeder
  src/G54.DbMigrator   One-shot console runner applying migrations + idempotent seeds
  tests/G54.UnitTests  xUnit unit, HTTP wire, and Testcontainers PostgreSQL/Redis tests
```

Strict dependency direction: `G54.Api -> G54.BLL -> G54.DAL`. `G54.DbMigrator -> G54.DAL` only (enforced by `BE-06`, `BE-07`).

## Mandatory Pre-Flight Before Editing

1. **GitNexus Impact Gate**: Run `impact({target: "<Symbol>", direction: "upstream", repo: "Fall26_SEP490_G54"})` or `node .gitnexus/run.cjs impact "<Symbol>" --direction upstream --repo .` before changing any existing interface, service, DTO, entity, or controller. Warn on `HIGH`/`CRITICAL`; resolve `UNKNOWN` via text search before assuming zero callers.
2. **Contract-First (`docs/api/`)**: Read `docs/api/API_CONVENTIONS.md` and `docs/api/<FEATURE>_CONTRACT.md`. If missing, create `docs/api/<FEATURE>_CONTRACT.md` **first** (HTTP method, root route, `[HasPermission]`, path/query/body types & nullability, enum wire values, pagination, status/error codes, JSON examples). If a frontend client already exists under `frontend/src/app/core/`, reconcile shapes explicitly — never invent silent aliases.

## End-to-End Implementation Steps

1. **Entity (`G54.DAL`)**: Inherit `BaseEntity` in `src/G54.DAL/Entities/<Name>.cs`. Map snake_case table/columns, indexes, and check constraints in `AppDbContext.OnModelCreating`.
2. **Migration & Seed**: Load the `db-migration` skill whenever the EF model or seed changes (`BE-08` blocks pending model changes).
3. **DTOs (`G54.BLL`)**: Define immutable `record` request/response DTOs in `src/G54.BLL/Dtos/<Feature>/`. **Never expose `BaseEntity` classes on DTO properties** (`BE-24` blocks).
4. **Service (`G54.BLL`)**: Create `I<Name>Service` and `sealed class <Name>Service` in `src/G54.BLL/Services/`.
   - Accept and forward `CancellationToken` on all async I/O.
   - Use `AsNoTracking()` on read-only queries; avoid N+1 queries; return `PagedResult<T>` for lists.
   - Enforce input validation, period locks, RBAC scope, and ownership here (never in controllers).
5. **DI Registration**: Register in `G54.BLL/ServiceCollectionExtensions.AddBusinessLogic`.
6. **Controller (`G54.Api`)**: Add `sealed class <Name>Controller` in `src/G54.Api/Controllers/`:
   - Use `[ApiController]` and an explicit root plural kebab-case route `[Route("kpi-definitions")]` — **never** use `/api/...` prefixes or `[controller]` tokens (`BE-23` blocks).
   - Require `[Authorize]` and `[HasPermission(resource, action, scope)]` (see Authorization below).
   - Add accurate `[ProducesResponseType]` attributes. Delegate directly to BLL services.
7. **Frontend Auth Interceptor Sync (Mandatory)**: When introducing a new authenticated root route segment (e.g. `/ranking-slot-quotas`, `/call-recordings`), add it to the allowlist regex in `frontend/src/app/core/auth.interceptor.ts` and `auth.interceptor.spec.ts` (`SEC-FE-H04` blocks drift).
8. **Tests (`G54.UnitTests`)**:
   - Write BLL unit tests covering happy path, validation, period locks, RBAC/IDOR (`403`/`404`), and conflicts (`409`).
   - Write controller/HTTP tests proving route binding, HTTP status codes, and `ApiResponse<T>` wire envelopes.
   - **Write `*PostgresTests` (Testcontainers)** whenever touching migrations, PostgreSQL enums, DB `CHECK` constraints, deferred triggers (such as `trg_validate_target_children_sum`), `ILike` queries, or SQL seeds — EF InMemory skips all of these.
9. **Verification & Docs**:
   - Run `./scripts/codereview-backend.ps1` (plus `./scripts/codereview-frontend.ps1` if `auth.interceptor.ts` changed) until `## PASSED` with zero blocking findings.
   - Exercise the live endpoints against the running API (load `read-env` for demo accounts): test `200/201`, `400/422`, `401/403`, and `404/409`.
   - Run `node .gitnexus/run.cjs detect-changes --scope all --repo .` before committing.
   - Update `docs/BE_STATUS.md` (and `docs/FE_STATUS.md` if screen gaps changed).

## Authorization, Role Sync & Anti-IDOR (Fail-Closed)

- Align every `[HasPermission(resource, action, scope)]` with `docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md` (`Own | Dept | Branch | All`).
- Account role strictly follows JobPosition (`PositionMapping`: `TELLER`/`SALES` -> `EMPLOYEE`; `TELLER_MANAGER`/`SALES_MANAGER`/`PGD_DIRECTOR` -> `DEPT_MANAGER`; `BRANCH_MANAGER` -> `BRANCH_MANAGER`; `QA` -> `VERIFIER`; `HR_OFFICER` -> `HR_OFFICER`; `SYS_ADMIN` -> `SYSTEM_ADMIN`). Reject mismatches with `400 ROLE_POSITION_MISMATCH`.
- Enforce Maker != Checker (`BR-02`): users cannot verify or approve their own submissions/requests.
- Any endpoint without `[HasPermission]` (self-scoped `/me`, `/my-*`, or shared lookup catalogs) **fails `SEC-BE-H10`** unless:
  1. Ownership/department scope is strictly enforced in the BLL service from JWT claims,
  2. Cross-user/cross-department IDOR rejection is covered by unit tests, and
  3. The `VERB /route` entry is documented with its exact safety guarantee in `$intentionallyOpen` inside `scripts/codereview-backend.ps1`.

## Wire Envelopes & Domain Invariants

- **Success**: `ApiResponse<T>` (camelCase). `POST` creates return `201 Created` with `Location` and matching `status: 201`; `204 No Content` has an empty body. Exception: `POST /auth/login` and `/auth/refresh` return `AuthResponseDto` at top-level JSON.
- **Errors**: Throw `AppException` subclasses with stable `G54.BLL.Common.Constants.ErrorCodes` — `GlobalExceptionHandler` emits `ApiResponse.Fail` with `traceId`. Only ASP.NET Core `401`/`403`/`429` challenges emit `ProblemDetails`.
- **Period Lock (`BR-29`)**: Reject mutations in `LOCKED`/`CLOSED` periods (`409 PERIOD_LOCKED`) and hard-locked months (`409 MONTH_HARD_LOCKED`).
- **Decimal & Largest-Remainder Math**: Always use `decimal` (never `float`/`double`) for VND money, KPI values, weights, and scores. Distribute rounding/split remainders by **Largest Remainder** — never dump remainders onto Q4 or the last item.
- **Time**: Use `DateTimeOffset.UtcNow` (never `DateTime.Now`, `DateTime.Today`, or `DateTimeOffset.Now`, enforced by `BE-20`) and `DateOnly` (`YYYY-MM-DD`).
- **Code Hygiene**: File-scoped namespaces, `sealed` classes, primary constructors, nullable enabled (`TreatWarningsAsErrors`), `LoggerMessage.Define` (`CA1848`). Keep every testable `.cs` file >= 50% line coverage (`BE-21` Gate).

## Never

- Access `AppDbContext` or `G54.DAL` from controllers (`BE-06`).
- Expose `BaseEntity` types in DTOs (`BE-24`) or bind requests to entities (`SEC-BE-H02`).
- Use `[Route("api/...")]` or `[controller]` route tokens (`BE-23`).
- Block on async (`.Result`, `.Wait()`, `GetAwaiter().GetResult()`, `Thread.Sleep`), call `DateTime.Now`/`DateTime.Today`, write `async void`, leave empty `catch {}`, or call `Console.Write*` (`BE-20`).
- Commit skipped tests (`BE-19`), `TODO`/`FIXME`/`HACK` comments (`BE-22`), or hardcoded secrets/URLs (`SEC-BE-C01`).
- Auto-migrate in `G54.Api` startup or edit generated review reports.
