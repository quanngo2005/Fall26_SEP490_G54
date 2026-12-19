# Frontend Code Review Standard

Run `./scripts/codereview-frontend.ps1` on Windows or `./scripts/codereview-frontend.sh` on Unix. The command creates `docs/codereview/reports/FRONTEND_REPORT.md` and exits non-zero when an automated blocking check fails.

The report lists, at the top, every blocking failure, warning and skipped check with the `file:line` of each problem, so
the report alone says what to fix. Each check ends as **PASS**, **FAIL** (Gate/Critical/High: blocks merge), **WARN**
(Medium/Low: advisory) or **SKIP** (could not run here, e.g. a tool is missing: it is never counted as passed). The full
output of each check is in `docs/codereview/reports/logs/<ID>.log`. The report covers the `[auto]` checks only. In CI
the report is also shown on the run's Summary page.

## Severity Levels

| Severity | Meaning | Merge policy | Fix deadline |
| --- | --- | --- | --- |
| **Critical** | Directly exploitable: XSS, token/secret leak, auth bypass. | **Blocks merge.** | Immediately |
| **High** | Serious weakness exploitable with moderate effort. | **Blocks merge.** | Before merge |
| **Medium** | Defense-in-depth gap; needs other conditions to exploit. | Merge allowed with tracked issue. | Within current sprint |
| **Low** | Hardening or best-practice deviation. | Merge allowed. | Backlog |
| **Info** | Observation or suggestion. | No action required. | — |

Legend: `[auto]` checked by script, `[manual]` checked by reviewer.

## Automated Gates

- [ ] FE-01 `[auto]` Installed dependencies match `package-lock.json` (`npm ls`; CI installs them with `npm ci`).
- [ ] FE-02 `[auto]` ESLint passes without errors.
- [ ] FE-03 `[auto]` Prettier check passes (including compact `{{localization.x}}` template bindings).
- [ ] FE-04 `[auto]` Unit tests pass in headless mode with coverage collection.
- [ ] FE-05 `[auto]` Production build succeeds within configured budgets.
- [ ] FE-06 `[auto]` Strict TypeScript: no explicit `any` / `as any` or unsafe `localization as unknown` casts in application `.ts` files.
- [ ] FE-11 `[auto]` API URLs come from environment files, not components or services.
- [ ] FE-12 `[auto]` Every `__PLACEHOLDER__` in `environment.ts` is substituted in `frontend/scripts/replace_env.sh`.
- [ ] FE-15 `[auto]` No debug `console.log`, `console.debug` or `debugger` committed in `src/`.
- [ ] FE-22 `[auto]` Strict i18n parity: `translations.vi` and `translations.en` share identical keys, non-empty text, identical `{placeholder}` tokens; `translations.en` has no copied Vietnamese diacritics; `formats` contains only the 6 formatting keys; templates contain zero `| translate` pipes.
- [ ] FE-23 `[auto]` No focused tests (`fdescribe`, `fit`), which silently skip every other test.
- [ ] FE-24 `[auto]` No skipped tests (`xdescribe`, `xit`, `pending`).
- [ ] FE-25 `[auto]` Zero ESLint warnings.
- [ ] FE-26 `[auto]` Zero production build warnings (including the 4.00 kB `anyComponentStyle` SCSS budget).
- [ ] FE-27 `[auto]` Every concrete component and service is exercised by at least one `.spec.ts`.
- [ ] FE-28 `[auto]` No `TODO`/`FIXME`/`HACK` left in source.
- [ ] FE-29 `[auto]` Frontend test coverage meets minimum thresholds (`Statements >= 76%`, `Branches >= 58%`, `Functions >= 73%`, `Lines >= 78%`).
- [ ] FE-30 `[auto]` Workspace agent skills and guides (`.agents/skills`, `.claude/skills`, `.opencode/skills`, `AGENTS.md`, `CLAUDE.md`) are byte-synchronized (`scripts/sync-agent-skills.ps1 -VerifyOnly`).

## TypeScript, Angular & UX Architecture

- [ ] FE-07 `[manual]` Components focus on presentation/signals, delegate HTTP work to `app/core/` services, and never conceal failed or empty API responses with mock success.
- [ ] FE-08 `[manual]` Subscriptions and intervals are cleaned up via `takeUntilDestroyed()` or `DestroyRef`.
- [ ] FE-09 `[manual]` Feature routes are lazy-loaded via `loadComponent` in `app.routes.ts`.
- [ ] FE-10 `[manual]` Templates are keyboard-accessible (`Esc` closes modals/drawers, visible focus states, localized `aria-label`s) and use semantic HTML.
- [ ] FE-13 `[manual]` Loading, empty, error, and success states are explicitly modeled; capability flags (`canCreate`, `canApprove`, `canComplete`) fail closed (`false` by default).
- [ ] FE-14 `[manual]` Responsive layout holds cleanly at `375px`, `768px`, and `1440px` (`flex-wrap: wrap` on filter/action bars, `min-width: 0` on flex/grid children, `overflow-x: auto` or card layout on wide tables, zero horizontal viewport overflow).
- [ ] FE-16 `[manual]` Specs verify HTTP method, exact URL, query params, request body, `ApiResponse<T>` envelope, error/empty states, and live `VI <-> EN` switching.
- [ ] FE-17 `[manual]` API contracts match `docs/api/API_CONVENTIONS.md` (`ApiResponse<T>`, `PagedResult<T>`); VND values display in `triệu / trăm triệu / tỷ` and split remainders use **Largest Remainder**.
- [ ] FE-18 `[manual]` Docker host-based nginx config (`FRONTEND_HOST` / `API_HOST`) continues to support Angular SPA routing and CSP `connect-src`.
- [ ] FE-19 `[manual]` New runtime dependencies have a documented reason.
- [ ] FE-20 `[manual]` Review exercises the changed UI in a real browser against a running API (not mocks only).
- [ ] FE-21 `[manual]` UI follows `frontend/docs/DESIGN.md` and reuses `src/app/shared/ui/*`; intentional deviations are documented.

## Security

### Critical

- [ ] SEC-FE-C01 `[auto]` No secrets, API keys, private keys, or passwords in `src/` or environment files. Frontend code is public; anything shipped is readable.
- [ ] SEC-FE-C02 `[auto]` No `bypassSecurityTrust*` calls (`bypassSecurityTrustHtml`, `...Url`, `...ResourceUrl`, `...Script`, `...Style`) without a documented, reviewed justification comment `// security-reviewed:`.
- [ ] SEC-FE-C03 `[auto]` No direct DOM injection: `innerHTML =`, `outerHTML`, `document.write`, `insertAdjacentHTML`, `eval(`, `new Function(`.
- [ ] SEC-FE-C04 `[manual]` Route guards are UX only; every protected action is also authorized by the API.
- [ ] SEC-FE-C05 `[manual]` Auth tokens are never placed in URLs, query strings, or logs.

### High

- [ ] SEC-FE-H01 `[auto]` `npm audit --omit=dev --audit-level=high` reports no High/Critical vulnerabilities in runtime dependencies.
- [ ] SEC-FE-H02 `[auto]` No unreviewed `[innerHTML]` bindings in HTML templates without `<!-- security-reviewed: ... -->`.
- [ ] SEC-FE-H03 `[manual]` Tokens are stored with the least exposure possible (keep access-token lifetime short and clear session on logout/refresh failure).
- [ ] SEC-FE-H04 `[auto]` `auth.interceptor.ts` checks exact `apiBase.origin` and includes every authenticated backend controller root route segment in its explicit allowlist (never leaking tokens to third-party origins or static assets).
- [ ] SEC-FE-H05 `[manual]` Redirects after login use an allowlist of internal routes (open redirect prevented).
- [ ] SEC-FE-H06 `[auto]` Production API URL uses a runtime placeholder replaced with the HTTPS API origin; no `http://` in `environment.ts`.
- [ ] SEC-FE-H07 `[auto]` External links opened with `target="_blank"` and `window.open()` calls include `noopener`.

### Medium

- [ ] SEC-FE-M01 `[manual]` nginx sets security headers: `Content-Security-Policy`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` (or CSP `frame-ancestors`), `Referrer-Policy`.
- [ ] SEC-FE-M02 `[manual]` Production build has source maps disabled or blocked (`404` for `*.map` in `nginx.conf`).
- [ ] SEC-FE-M03 `[manual]` Error messages shown to users do not expose stack traces, SQL, or internal ids.
- [ ] SEC-FE-M04 `[manual]` Logout clears tokens, cached user data, and in-memory state.
- [ ] SEC-FE-M06 `[manual]` Forms validate on the client for UX but never rely on client validation for security.

### Low

- [ ] SEC-FE-L01 `[manual]` Third-party scripts/CDNs use Subresource Integrity or are self-hosted.
- [ ] SEC-FE-L02 `[manual]` Sensitive inputs use proper `autocomplete` attributes (`current-password`, `new-password`, `one-time-code`).
- [ ] SEC-FE-L03 `[manual]` Dependencies stay on supported Angular major and patch versions.
- [ ] SEC-FE-L04 `[manual]` nginx hides version (`server_tokens off`).

## Reporting Findings

Report each finding in this format:

```text
[SEVERITY] SEC-FE-XXX <short title>
File: path/to/file.ts:line
Risk: what an attacker can do
Fix: concrete remediation
```

A review passes only when there are **zero Critical and zero High** findings and all `[auto]` blocking checks pass.
