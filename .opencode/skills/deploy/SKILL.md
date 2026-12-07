---
name: deploy
description: Use when running, containerizing, configuring, or deploying the G54 API, Angular frontend, PostgreSQL, Redis, pgAdmin, DbMigrator, or optional G54-Queue integration, or when editing run.ps1, run-api.ps1, run-frontend.ps1, run.sh, Dockerfiles, docker-compose, replace_env.sh, or nginx.conf.
---

# Deploy & Local Runtime

## Services (`docker/docker-compose.yml`)

| Service | Port | Notes |
| --- | --- | --- |
| `postgres` | `5432` | PostgreSQL 16 (`bpms_db` / `postgres` in dev) |
| `redis` | `6379` | Redis 7 (auth sessions, cache, rate-limit backing) |
| `pgadmin` | `5050` | Dev DB UI (`PGADMIN_EMAIL` / `PGADMIN_PASSWORD`) |
| `migrator` | — | One-shot `G54.DbMigrator`; must exit `0` before `api` starts |
| `api` | `5000 -> 8080` | ASP.NET Core 8 API + SignalR `/hubs/notifications`; healthcheck `GET /health` |
| `frontend` | `8080 -> 80` | nginx host-based router: `FRONTEND_HOST` serves Angular SPA; `API_HOST` proxies root paths to `api:8080` |

Startup chain: `postgres (healthy) -> migrator (exited 0) -> redis (healthy) -> api (healthy) -> frontend`.
*(Note: `ai-service/` contains the Python FastAPI call-recording ASR/PII triage service tested with `pytest`.)*

## Standard Commands

- **Native dev (Docker infra + hot-reload API & Angular)**: `./run.ps1` (Windows) or `./run.sh` (Unix)
- **Reset dev sample business data & reseed**: `./run.ps1 -ResetDevData`
- **Run only native API (`http://localhost:5000`)**: `./run-api.ps1` (auto-reads `docker/.env` and optional sibling `../G54-Queue/.env`)
- **Run only native frontend (`http://localhost:4200`)**: `./run-frontend.ps1`
- **Full stack in Docker**: `./run.ps1 -Docker` or `docker compose --env-file docker/.env -f docker/docker-compose.yml up --build -d`
- **Stop**: `./run.ps1 -Stop`
- **Production overlay**: add `-f docker/docker-compose.prod.yml`

## Host-Based Routing, CORS & Runtime Env Replacement

- `docker/.env.example` is the committed variable contract; `docker/.env` is local and git-ignored (`BE-05` blocks committing `.env`).
- **No `/api` prefix**: API endpoints live at the root of the API origin (`/auth/login`, `/employees`, `/evaluations`, ...).
- In Docker, `frontend/nginx.conf` defines two `server` blocks differentiated by `Host` header (never by `Accept` header):
  - `FRONTEND_HOST` (default `localhost`, origin `http://localhost:8080`) serves the Angular bundle, returns `404` for `*.map`, and sets CSP (`connect-src 'self' ${API_URL}`), `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`, and `server_tokens off`.
  - `API_HOST` (default `api.localhost`, origin `http://api.localhost:8080`) proxies all requests to `http://api:8080`.
- `frontend/scripts/replace_env.sh` substitutes `__API_URL__` and `__APP_VERSION__` in compiled `*.js` at container startup. Whenever adding a new frontend runtime variable, update `environment.development.ts`, `environment.ts`, `replace_env.sh`, `docker-compose.yml`, and `docker/.env.example` together.
- Keep `FRONTEND_HOST`, `API_HOST`, `API_URL`, `FRONTEND_ORIGIN` (`Cors__Origins__0`), and nginx CSP `connect-src` synchronized.

## Toolchain

- .NET SDK `10.0.403` (`rollForward: latestFeature` in `global.json`, targeting `net8.0` via `Directory.Build.props`), `dotnet-ef` `8.*`, Node `22` LTS (`>=22 <23`), npm `10`, Docker Desktop with WSL2.

## Production Hardening Rules

- Replace all default passwords and `JWT_KEY` (>= 32 random bytes) from a secret manager or host environment; keep `BOOTSTRAP_ADMIN_ENABLED=false` and `SEED_DEMO_PASSWORD=` empty in production.
- Do not expose `postgres` or `redis` host ports; disable `pgadmin`.
- Serve strictly over HTTPS (`SEC-FE-H06`); preserve all nginx security headers and `*.map` blocking.
