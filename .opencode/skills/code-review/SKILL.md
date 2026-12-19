---
name: code-review
description: Use when reviewing G54 backend or frontend code, running codereview scripts, validating quality gates, auditing manual security/architecture checklists, or producing BACKEND_REPORT.md / FRONTEND_REPORT.md.
---

# Code Review (Zero-Tolerance Gate)

## Canonical Files

- Standards: `docs/codereview/CODEREVIEW_BACKEND.md`, `docs/codereview/CODEREVIEW_FRONTEND.md`
- Scripts: `scripts/codereview-backend.ps1`, `scripts/codereview-frontend.ps1` (`.sh` wrappers on Unix/macOS)
- Coverage & Sync: `scripts/check-coverage.ps1`, `scripts/sync-agent-skills.ps1`
- Generated Reports: `docs/codereview/reports/BACKEND_REPORT.md`, `docs/codereview/reports/FRONTEND_REPORT.md`

## Mandatory Review Workflow

1. **Scope & Blast Radius Check**:
   - Inspect `git diff --stat` against the base branch and run `node .gitnexus/run.cjs detect-changes --scope all --repo .` (if `partial: true` or `truncated: true`, re-run; never treat `UNKNOWN` as low risk without text-search verification).
   - Flag scope creep, dead code, unnecessary abstractions, or silent API contract drift against `docs/api/API_CONVENTIONS.md` and `docs/api/<FEATURE>_CONTRACT.md`.
2. **Run Automated Gates in Foreground**:
   - Backend touched (`backend/**`, `scripts/**`, `.agents/**`, `.claude/**`, `.opencode/**`): run `./scripts/codereview-backend.ps1`.
   - Frontend touched (`frontend/**`, `backend/src/G54.Api/Controllers/**`, `scripts/**`, `.agents/**`, `.claude/**`, `.opencode/**`): run `./scripts/codereview-frontend.ps1`.
   - Read the generated report (`BACKEND_REPORT.md` / `FRONTEND_REPORT.md`). Fix every `FAIL`, `WARN`, and `SKIP` (start Docker if Testcontainers or tools were skipped) and re-run until the report ends with `## PASSED`.
3. **Walk Every `[manual]` Item (Correctness + Security + Design)**:
   - Load `security-review` and audit all `[manual]` items in the matching standard file:
     - **Backend**: Object-level authorization / department-branch scope (`SEC-BE-C04`), Maker != Checker (`BR-02`), `Role <-> JobPosition` sync (`PositionMapping`), period locks (`PERIOD_LOCKED` / `MONTH_HARD_LOCKED`), `decimal` + Largest-Remainder math, N+1 queries / `AsNoTracking()`, `CancellationToken` forwarding, and `*PostgresTests` coverage for DB triggers/enums/constraints/`ILike`.
     - **Frontend**: Click-by-click UX accuracy, no mock fallback concealing failed/empty API calls, fail-closed capability checks, `DESIGN.md` compliance, responsive layout at `375px` / `768px` / `1440px` (zero horizontal overflow, drawers/modals unobstructed), keyboard/focus accessibility, VND `triệu / trăm triệu / tỷ` display, and live `VI <-> EN` switching across templates, aria-labels, toasts, and dialogs.
   - Report every finding with exact `file:line`, severity, risk, and fix. Fix all `Critical` and `High` findings immediately and re-run step 2.
4. **Mandatory Live Execution Test (Never Skip)**:
   - Start missing local dependencies (`docker start docker-postgres-1 docker-redis-1`, then native API / frontend; load `read-env` for demo accounts).
   - **Backend**: Call new/changed endpoints over real HTTP covering success (`200/201`), validation (`400/422`), auth/RBAC (`401/403`), and not-found/conflict (`404/409`).
   - **Frontend**: Drive the changed screen in a real browser against the live API across `375px`, `768px`, and `1440px` in both `VI` and `EN`.
   - State explicitly every endpoint, role, viewport, and case exercised.
5. **Status & Skill Sync Verification**:
   - Confirm `docs/BE_STATUS.md` and/or `docs/FE_STATUS.md` accurately reflect what was verified, remaining gaps, and the updated date.
   - If any agent skill or rule changed, run `./scripts/sync-agent-skills.ps1` so `.agents/`, `.claude/`, `.opencode/`, `AGENTS.md`, and `CLAUDE.md` stay byte-synchronized.

## Pass Criteria

- Report ends with `## PASSED` (`0` blocking failures, `0` skipped gates in CI, coverage above ratchet thresholds, `0` component style budget or untested-class regressions).
- Zero `Critical` and zero `High` manual findings.
- Live HTTP / browser verification completed and documented.

## Iron Rules

- **Never** edit `BACKEND_REPORT.md` or `FRONTEND_REPORT.md` by hand.
- **Never** weaken a regex, lower a coverage threshold, or broaden an allowlist without justification to make a script pass; fix the code.
- If an automated check triggers a genuine false positive, explain the exact line and get human approval before refining the check.
