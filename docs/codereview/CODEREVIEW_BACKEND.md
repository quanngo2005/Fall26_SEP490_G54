# Backend Code Review Standard

Run `./scripts/codereview-backend.ps1` on Windows or `./scripts/codereview-backend.sh` on Unix. The command creates `docs/codereview/reports/BACKEND_REPORT.md` and exits non-zero when an automated blocking check fails.

The report lists, at the top, every blocking failure, warning and skipped check with the `file:line` of each problem, so
the report alone says what to fix. Each check ends as **PASS**, **FAIL** (Gate/Critical/High: blocks merge), **WARN**
(Medium/Low: advisory) or **SKIP** (could not run here, e.g. a tool is missing: it is never counted as passed). The full
output of each check is in `docs/codereview/reports/logs/<ID>.log`. The report covers the `[auto]` checks only. In CI
the report is also shown on the run's Summary page.

## Severity Levels

| Severity | Meaning | Merge policy | Fix deadline |
| --- | --- | --- | --- |
| **Critical** | Directly exploitable: data breach, auth bypass, RCE, secret leak. | **Blocks merge.** | Immediately |
| **High** | Serious weakness exploitable with moderate effort or insider access. | **Blocks merge.** | Before merge |
| **Medium** | Defense-in-depth gap; exploitable only with other conditions. | Merge allowed with tracked issue. | Within current sprint |
| **Low** | Hardening or best-practice deviation with minimal risk. | Merge allowed. | Backlog |
| **Info** | Observation or suggestion. | No action required. | — |

Legend: `[auto]` checked by script, `[manual]` checked by reviewer.

## Automated Gates

- [ ] BE-01 `[auto]` Solution restores without package errors.
- [ ] BE-02 `[auto]` Release build succeeds with warnings treated as errors.
- [ ] BE-03 `[auto]` All xUnit tests pass (with coverage collection).
- [ ] BE-04 `[auto]` `dotnet format --verify-no-changes` passes.
- [ ] BE-05 `[auto]` No committed build output, binaries or secret files (`bin/`, `obj/`, `*.dll`, `*.pfx`, `*.key`, `.env`) are tracked by git.
- [ ] BE-18 `[auto]` Line coverage meets the ratchet thresholds in `scripts/check-coverage.ps1` (`G54.Api >= 60%`, `G54.BLL >= 83%`, `G54.DAL >= 85%`, `Total >= 83%`; migrations excluded).
- [ ] BE-19 `[auto]` No test was skipped in the run (a skipped test hides a missing database, Redis or a disabled test).
- [ ] BE-20 `[auto]` No sync-over-async (`.Result`, `.Wait()`, `GetAwaiter().GetResult()`), `async void`, empty `catch {}`, `DateTime.Now`/`DateTime.Today`/`DateTimeOffset.Now`, `Thread.Sleep`, or `Console.Write` in API/BLL/DAL code.
- [ ] BE-21 `[auto]` Every testable source file (>= 30 lines, excluding DI/host wiring, seeder, DTOs, entities) meets at least 50% line coverage.
- [ ] BE-22 `[auto]` No `TODO`/`FIXME`/`HACK` left in source.
- [ ] BE-24 `[auto]` Workspace agent skills and guides (`.agents/skills`, `.claude/skills`, `.opencode/skills`, `AGENTS.md`, `CLAUDE.md`) are bidirectionally synchronized (`scripts/sync-agent-skills.ps1 -VerifyOnly`, zero missing, drifted, or orphan files).

## Architecture & Wire Contract

- [ ] BE-06 `[auto]` Controllers only handle HTTP concerns; controllers never reference `AppDbContext` or `G54.DAL`.
- [ ] BE-07 `[auto]` BLL does not depend on API; DAL does not depend on BLL or API (checked on `ProjectReference`).
- [ ] BE-08 `[auto]` The EF model has no change without a migration (`dotnet ef migrations has-pending-model-changes`).
- [ ] BE-09 `[manual]` DbMigrator remains idempotent and owns migration/seed execution (`G54.DAL/Scripts/Seed/01..12`); new migrations have a safe rollback (`Down`) and respect PostgreSQL enum rollback rules.
- [ ] BE-10 `[auto]` DTOs in `G54.BLL/Dtos` never expose `G54.DAL.Entities` persistence entity classes directly.
- [ ] BE-23 `[auto]` Controllers use explicit root plural kebab-case routes without `/api` prefixes or `[controller]` tokens (`docs/api/API_CONVENTIONS.md`).

## Correctness, Domain Rules & Performance

- [ ] BE-11 `[manual]` Async I/O accepts and forwards `CancellationToken` where appropriate.
- [ ] BE-12 `[manual]` Read-only EF queries use `AsNoTracking`; list endpoints avoid N+1 queries and are paginated (`PagedResult<T>`).
- [ ] BE-13 `[manual]` User input and period locks (`409 PERIOD_LOCKED` / `MONTH_HARD_LOCKED`) are validated before persistence.
- [ ] BE-14 `[manual]` Business/application errors return `ApiResponse.Fail` with stable `ErrorCodes` and `traceId` via `GlobalExceptionHandler` (no stack traces); ASP.NET Core `401`/`403`/`429` challenges emit `ProblemDetails` per `API_CONVENTIONS.md`.
- [ ] BE-15 `[manual]` New behavior includes both service unit tests and controller/HTTP wire tests (`200/201`, `400/422`, `401/403`, `404/409`).
- [ ] BE-25 `[manual]` Changes touching migrations, PostgreSQL enums, DB `CHECK` constraints, DB triggers (e.g. `trg_validate_target_children_sum`), `ILike` queries, or SQL seeds include `*PostgresTests` against real PostgreSQL (not EF InMemory alone).
- [ ] BE-26 `[manual]` Money, KPI values, weights, and scores use `decimal` (never `float`/`double`), distribute remainders via **Largest Remainder** (never dumped onto Q4), and persist timestamps with `DateTimeOffset.UtcNow` (never `DateTime.Now`).

## Operations

- [ ] BE-16 `[manual]` `/health` is a liveness check; `/health/ready` verifies required dependencies.
- [ ] BE-17 `[manual]` Swagger describes public endpoints and accurate `ProducesResponseType` status codes, and `frontend/src/app/core/auth.interceptor.ts` includes any new authenticated root route segment.

## Security

### Critical

- [ ] SEC-BE-C01 `[auto]` No hardcoded secrets, API keys, private keys, or production connection strings in source (`appsettings.Production.json` must not contain real credentials).
- [ ] SEC-BE-C02 `[auto]` No unreviewed raw SQL (`FromSqlRaw` / `ExecuteSqlRaw` require `// sql-reviewed:`). Use LINQ or `FromSqlInterpolated`/parameters.
- [ ] SEC-BE-C03 `[manual]` Every endpoint that reads or mutates non-public data has `[Authorize]` and `[HasPermission]` matching `docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md`. Anonymous access requires explicit `[AllowAnonymous]` with justification.
- [ ] SEC-BE-C04 `[manual]` Object-level authorization (IDOR), Maker != Checker (`BR-02`), and `PositionMapping` (`400 ROLE_POSITION_MISMATCH`): resource ownership, department/branch scope (`DepartmentAccessGuard`), and self-approval bans are enforced in BLL before returning or mutating data.
- [ ] SEC-BE-C05 `[auto]` JWT validation is never disabled (`ValidateIssuerSigningKey`, `ValidateLifetime`, `ValidateIssuer`, `ValidateAudience` stay `true`).
- [ ] SEC-BE-C06 `[manual]` Passwords are hashed with a strong adaptive algorithm (ASP.NET Identity `PasswordHasher`, BCrypt, Argon2). Never plain text, MD5, or SHA1.
- [ ] SEC-BE-C07 `[auto]` No insecure deserialization (`BinaryFormatter`, `TypeNameHandling.All/Auto`).

### High

- [ ] SEC-BE-H01 `[auto]` Vulnerable NuGet packages are not introduced (`dotnet list package --vulnerable` reports none with High/Critical severity).
- [ ] SEC-BE-H02 `[manual]` Mass assignment prevented: requests bind to dedicated DTOs, never directly to EF entities.
- [ ] SEC-BE-H03 `[manual]` Input validation covers length, format, and range for all user input; `ILike` searches escape `%` and `_`.
- [ ] SEC-BE-H04 `[manual]` Logs never contain passwords, tokens, full card numbers, or sensitive personal data.
- [ ] SEC-BE-H05 `[auto]` CORS never combines `AllowAnyOrigin` with credentials; production origins come from configuration.
- [ ] SEC-BE-H06 `[manual]` File uploads validate size, extension, and content type; files are stored outside web root with generated names (path traversal prevented).
- [ ] SEC-BE-H07 `[manual]` Authentication endpoints (login, register, reset password) have rate limiting or lockout.
- [ ] SEC-BE-H08 `[manual]` JWT signing key is at least 256 bits, loaded from environment/secret store, with short access-token lifetime.
- [ ] SEC-BE-H09 `[manual]` Outbound HTTP calls using user-supplied URLs validate against an allowlist (SSRF).
- [ ] SEC-BE-H10 `[auto]` Every controller endpoint declares `[HasPermission]` (or role/policy `[Authorize]`) unless verified safe (BLL ownership/scope + unit tests) and documented in `$intentionallyOpen` in `scripts/codereview-backend.ps1`.
- [ ] SEC-BE-H11 `[auto]` Log statements never mention `password`, `passwd`, `token`, or `secret` (enforces SEC-BE-H04).

### Medium

- [ ] SEC-BE-M01 `[manual]` Production error responses hide exception details; `DeveloperExceptionPage` only in Development.
- [ ] SEC-BE-M02 `[manual]` Security headers are set for API responses where applicable (`X-Content-Type-Options: nosniff`, HSTS behind TLS).
- [ ] SEC-BE-M03 `[manual]` Swagger UI is disabled or protected in Production.
- [ ] SEC-BE-M04 `[manual]` Redis cache keys do not contain sensitive data; cached user data has expiration.
- [ ] SEC-BE-M05 `[manual]` Database user used by API has least privilege in production (no superuser).
- [ ] SEC-BE-M06 `[manual]` Refresh tokens (if used) are rotated, stored hashed, and revocable.
- [ ] SEC-BE-M07 `[manual]` Seed data does not create default admin accounts with known passwords in production.

### Low

- [ ] SEC-BE-L01 `[manual]` Server/version headers are minimized (`AddServerHeader = false` on Kestrel).
- [ ] SEC-BE-L02 `[manual]` Security-relevant events (login failure, permission denied) are logged with trace id.
- [ ] SEC-BE-L03 `[manual]` Dependencies are kept on supported patch versions.
- [ ] SEC-BE-L04 `[manual]` Docker images run as non-root and use pinned base image tags.

## Reporting Findings

Report each finding in this format:

```text
[SEVERITY] SEC-BE-XXX <short title>
File: path/to/File.cs:line
Risk: what an attacker can do
Fix: concrete remediation
```

A review passes only when there are **zero Critical and zero High** findings and all `[auto]` blocking checks pass.
