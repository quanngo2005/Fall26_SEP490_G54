---
name: security-review
description: Use when reviewing G54 backend or frontend code for security, triaging vulnerabilities, classifying findings as Critical/High/Medium/Low, or fixing SEC-BE/SEC-FE checklist items.
---

# Security Review (Fail-Closed Standard)

Security checklists and automated gates live in:
- `docs/codereview/CODEREVIEW_BACKEND.md` (`SEC-BE-*`) + `scripts/codereview-backend.ps1`
- `docs/codereview/CODEREVIEW_FRONTEND.md` (`SEC-FE-*`) + `scripts/codereview-frontend.ps1`

## Workflow

1. Identify all changed files (`git diff --name-only` against base branch) and run GitNexus `detect-changes` (use `explain({target: "<symbol>"})` when PDG taint analysis is available).
2. Run the automated security & quality gates (`./scripts/codereview-backend.ps1` and/or `./scripts/codereview-frontend.ps1`).
3. Audit every `[manual]` item in the matching checklist (`Critical` first, then `High`, then `Medium`).
4. Report each finding in the mandatory format below.
5. **Block completion on any `Critical` or `High` finding** — fix the code, add a regression test, and re-run the codereview script until `## PASSED`.

## Severity Policy

| Severity | Examples | Policy |
| --- | --- | --- |
| **Critical** | Hardcoded secret/key, SQL injection, missing `[Authorize]` on non-public data, IDOR / broken department-branch scope, Maker == Checker self-approval, disabled JWT validation, weak password hash, `bypassSecurityTrust*` on untrusted data, `.innerHTML =` / `eval` | **Blocks merge — fix immediately** |
| **High** | Endpoint missing `[HasPermission]` without verified BLL ownership + `$intentionallyOpen` entry (`SEC-BE-H10`), backend route missing from `auth.interceptor.ts` or broad token prefix leak (`SEC-FE-H04`), High/Critical CVE in NuGet/npm, mass assignment to EF entity, unreviewed `[innerHTML]`, `target="_blank"` without `noopener`, sensitive PII/tokens in logs, missing login rate limit, open redirect | **Blocks merge — fix before completion** |
| **Medium** | Missing security headers/CSP, Swagger exposed in Production, public source maps, verbose 500 stack traces, unrotated/unhashed refresh tokens | Tracked issue required |
| **Low** | Server version header exposed, missing password `autocomplete`, unpinned container base image | Backlog |

When uncertain between two severities, classify at the **higher** severity and explain why.

## Mandatory Finding Format

```text
[CRITICAL] SEC-BE-C04 Department ranking endpoint leaks other departments' evaluations
File: backend/src/G54.BLL/Services/EvaluationService.cs:142
Risk: A Department Manager can pass another departmentId and read/modify peer department scores.
Fix: Enforce DepartmentAccessGuard against the caller's effective evaluation:read scope and return 404/403 when out of scope.
```

## Backend Security Rules (ASP.NET Core 8)

- **Secrets**: Load only from environment variables (`Jwt__Key`, `ConnectionStrings__Postgres`, `ConnectionStrings__Redis`, `Queue__ServiceKey`). Never commit real secrets in `appsettings*.json` or scripts.
- **SQL Safety**: Use LINQ or `FromSqlInterpolated`; never call `FromSqlRaw` / `ExecuteSqlRaw` without `// sql-reviewed:` justification (`SEC-BE-C02`). Escape `%` and `_` wildcards in `ILike` user search patterns.
- **Declarative + Scope RBAC (`SEC-BE-C03`, `SEC-BE-C04`, `SEC-BE-H10`)**:
  - Every controller/action requires `[Authorize]` plus `[HasPermission(resource, action, scope)]` matching `docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md`.
  - Any intentionally `[Authorize]`-only endpoint MUST enforce caller ownership/scope in BLL from JWT claims, have unit tests for cross-user IDOR, and be registered with justification in `$intentionallyOpen` in `scripts/codereview-backend.ps1`.
  - Enforce `PositionMapping` (`400 ROLE_POSITION_MISMATCH`) and Maker != Checker (`BR-02`).
- **DTO Isolation**: Never bind HTTP inputs to EF entities (`SEC-BE-H02`) or expose `BaseEntity` types on DTOs (`BE-24`).
- **Auth & Crypto**: Keep all `TokenValidationParameters` flags `true` (`SEC-BE-C05`), hash passwords with adaptive hashing (`PasswordHasher<T>` / BCrypt), rotate & hash refresh tokens, keep `[EnableRateLimiting]` on `/auth/login`.
- **Logging & Errors**: Never log passwords, JWT/refresh tokens, or sensitive PII (`SEC-BE-H11`). `GlobalExceptionHandler` hides stack traces on 500s (`ErrorCodes.InternalError` + `traceId` only).
- **Uploads & Outbound HTTP**: Validate file size, extension, and content type; store outside web root with generated filenames (`SEC-BE-H06`). Allowlist outbound URLs (`SEC-BE-H09`).

## Frontend Security Rules (Angular 22)

- **Zero Shipped Secrets**: Everything in `frontend/src/` and `environments/` is public in the browser bundle (`SEC-FE-C01`).
- **XSS Prevention**: Never call `bypassSecurityTrust*` without a reviewed `// security-reviewed: <reason>` comment (`SEC-FE-C02`). Never use `.innerHTML =`, `outerHTML`, `document.write`, `insertAdjacentHTML`, `eval`, or `new Function` (`SEC-FE-C03`). Never use `[innerHTML]` in templates without `<!-- security-reviewed: <reason> -->` (`SEC-FE-H02`).
- **Strict Token Scoping (`SEC-FE-H04`)**: `authInterceptor` attaches `Authorization: Bearer` **only** when `requestUrl.origin === apiBase.origin` AND `requestUrl.pathname` matches the explicit root API resource regex (excluding `/auth/login` and `/auth/refresh`). Never use broad `startsWith` checks that leak tokens to assets or third-party hosts, and keep the regex synchronized with backend controllers.
- **Fail-Closed UX & Safe Navigation**: Route guards are UX only; capability flags default to `false` until verified; post-login redirects allowlist internal paths (`SEC-FE-H05`); external `target="_blank"` links require `rel="noopener noreferrer"` (`SEC-FE-H07`).
- **Transport & Headers**: Production `environment.ts` uses `'__API_URL__'` replaced with an `https://` origin (`SEC-FE-H06`). `frontend/nginx.conf` enforces CSP (`connect-src 'self' ${API_URL}`, `frame-ancestors 'none'`), `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `server_tokens off`, and blocks `*.map` (`404`).

## Dependency Audits

- Backend: `dotnet list backend/G54.sln package --vulnerable --include-transitive` (`SEC-BE-H01`).
- Frontend: `npm --prefix frontend audit --omit=dev --audit-level=high` (`SEC-FE-H01`).
- Upgrade vulnerable packages cleanly and re-run full codereview gates; never silence audit checks.
