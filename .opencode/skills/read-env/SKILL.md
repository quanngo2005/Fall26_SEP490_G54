---
name: read-env
description: Use when authenticating against the local G54 API for manual HTTP verification or browser testing, reading local docker/.env settings safely without leaking secrets, or selecting seeded demo accounts by role.
---

# Read Local Environment & Authenticate Safely

Use this skill whenever performing live manual API or UI testing (Step 3a of `AGENTS.md`).

## Strict Secret Hygiene

- **Never print, echo, log, or paste secret values** (`JWT_KEY`, `SEED_DEMO_PASSWORD`, `BOOTSTRAP_ADMIN_PASSWORD`, `POSTGRES_PASSWORD`) into chat responses, commit messages, test files, or status docs.
- Read `docker/.env` **in memory only** inside the shell session that needs to authenticate. If `docker/.env` does not exist yet, check `docker/.env.example` (note: demo accounts are only created by `DbMigrator` when `SEED_DEMO_PASSWORD` is non-empty in `docker/.env`).

## Seeded Demo Accounts

When `SEED_DEMO_PASSWORD` is set in `docker/.env` and `DbMigrator` has run, `DatabaseSeeder` provisions accounts whose `Role` matches their `JobPosition` (`PositionMapping`):

| Role | Email (`username`) | Employee | Position | Typical Use |
| --- | --- | --- | --- | --- |
| `SYSTEM_ADMIN` | `sysadmin@bpms.com` | `NV013` (Demo System Admin) | `SYS_ADMIN` | KPI/WorkType/Profile setup, user accounts, roles, system parameters, imports, audit logs |
| `BRANCH_MANAGER` | `bm.hanoi@bpms.com` | `NV001` (Nguyễn Văn An) | `BRANCH_MANAGER` | Branch targets, approvals (KPI, profile, campaign, ranking), branch dashboards |
| `DEPT_MANAGER` | `manager@bpms.com` | `NV011` (Demo Manager) | `SALES_MANAGER` | Sales department targets, works, verifications, evaluations, department ranking |
| `DEPT_MANAGER` | `nam.trinh@progest.local` | `NV015` (Trịnh Hoài Nam) | `PGD_DIRECTOR` | PGD department manager scenarios |
| `VERIFIER` | `verifier@bpms.com` | `NV014` (Demo Verifier) | `QA` | QA queue, quality flags, 5% samples, risk events, reconciliations, AI review flags |
| `EMPLOYEE` | `employee@bpms.com` | `NV012` (Demo Employee) | `SALES` | My work, submissions, my targets, my campaigns, appeals, personal evaluation |
| `EMPLOYEE` | `so1@bpms.com` / `so2@bpms.com` | `NV046-SO` / `NV047-SO` (Acceptance SO1/SO2) | `SALES` | Sales dashboard acceptance data (`13_dashboard_acceptance.sql`) |

*(Optional bootstrap admin: if `BOOTSTRAP_ADMIN_ENABLED=true`, email is `BOOTSTRAP_ADMIN_EMAIL` with `BOOTSTRAP_ADMIN_PASSWORD`.)*

## Exact `POST /auth/login` Wire Contract

`POST /auth/login` (and `POST /auth/refresh`) is the documented exception to `ApiResponse<T>`: it returns `AuthResponseDto` **directly at the top level of the JSON**, NOT nested under `.data`:

```json
{
  "accessToken": "<jwt>",
  "refreshToken": "<opaque-token>",
  "expiresAt": "2026-12-05T09:00:00Z",
  "refreshTokenExpiresAt": "2026-12-12T08:00:00Z",
  "mustChangePassword": false,
  "user": {
    "id": "uuid",
    "email": "manager@bpms.com",
    "fullName": "Demo Manager",
    "roles": ["DEPT_MANAGER"],
    "permissions": ["work:read", "..."]
  }
}
```

## Safe PowerShell Login Pattern (Windows PowerShell 5.1 / `pwsh`)

Use this pattern to obtain a token and call endpoints without ever printing the password or raw token:

```powershell
$envMap = @{}
Get-Content -LiteralPath "docker/.env" | ForEach-Object {
    if ($_ -match '^\s*([A-Za-z0-9_]+)\s*=(.*)$') { $envMap[$Matches[1]] = $Matches[2].Trim() }
}
$apiBase = "http://localhost:5000"   # Native API (or http://api.localhost:8080 in full Docker)
$loginBody = @{ email = "sysadmin@bpms.com"; password = $envMap["SEED_DEMO_PASSWORD"] } | ConvertTo-Json
$auth = Invoke-RestMethod -Method Post -Uri "$apiBase/auth/login" -ContentType "application/json" -Body $loginBody
$headers = @{ Authorization = "Bearer $($auth.accessToken)" }   # Top-level .accessToken, NOT .data.accessToken!

# Example authenticated call:
$res = Invoke-RestMethod -Method Get -Uri "$apiBase/me/permissions" -Headers $headers
Write-Output "Authenticated roles: $($auth.user.roles -join ', ')"
```

## Browser Login for UI Testing

`scripts/dev-login.ps1` reads `SEED_DEMO_PASSWORD` in memory, logs in against a local API only, and prints one JavaScript line that stores the session under `g54.auth.session` and opens `/home`:

```powershell
./scripts/dev-login.ps1 -Email so1@bpms.com
```

Run the printed line in the browser pane on the frontend origin (e.g. `http://localhost:4200`). The line holds a short-lived local token: pass it straight to the browser tool, never quote it in chat, docs, commits or tests.

## Starting Missing Local Services

Never skip manual verification because services are stopped:
1. Start infra: `docker start docker-postgres-1 docker-redis-1` (or `docker compose --env-file docker/.env -f docker/docker-compose.yml up -d postgres redis migrator`).
2. Start native API if `http://localhost:5000/health` is down (see `run-api.ps1`).
3. Verify `GET http://localhost:5000/health` returns `200` before running endpoint checks.
