---
name: github-workflow
description: Use when creating Git commits, pull requests, branch management, running GitHub Actions CI checks, CodeQL security analysis, or validating PR quality gates in G54.
---

# GitHub Workflow & CI Quality Gates

## Git Branching & Commit Conventions

### Branch Strategy
- `main` / `prod`: Production-ready releases.
- `dev`: Primary integration branch.
- Feature / Task branches: `<author>/<task-id>-<description>` or `<task-id>-<description>` (e.g., `thanhnt`, `manhTD`, `feat/GB-196-full-schema`).

### Commit Message Format
Follow the project's commit message format:
```text
GB-<TaskID> / <Author> / <type>: <description>
```
Or for direct task commits:
```text
GB-<TaskID>: <description>
```
Examples:
- `GB-196 / ManhTD / feat: add full database schema and streamline local deployment (#14)`
- `GB-195 / ManhTD / Update agent skill and frontend code review (#11)`
- `GB-151 / ManhTD / Initialize authentication service (#13)`

Types: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`, `perf`, `ci`.

## Continuous Integration (CI) Workflows

GitHub Actions workflows in `.github/workflows/`:

1. **Backend CI (`.github/workflows/backend-ci.yml`)**:
   - Triggers on: changes to `backend/**`, `scripts/codereview-backend.*`, `.github/workflows/backend-ci.yml`.
   - Setup: .NET 8.0.x SDK.
   - Script: `./scripts/codereview-backend.ps1` (compilation, nullable warnings, xUnit tests, security checks).
   - Artifact: uploads `docs/codereview/reports/BACKEND_REPORT.md`.

2. **Frontend CI (`.github/workflows/frontend-ci.yml`)**:
   - Triggers on: changes to `frontend/**`, `scripts/codereview-frontend.*`, `.github/workflows/frontend-ci.yml`.
   - Setup: Node.js 22 LTS, `npm ci`.
   - Script: `./scripts/codereview-frontend.ps1` (TypeScript strict build, tests, prettier, eslint, security checks).
   - Artifact: uploads `docs/codereview/reports/FRONTEND_REPORT.md`.

3. **CodeQL Security Analysis (`.github/workflows/codeql.yml`)**:
   - Analyzes C# and JavaScript/TypeScript code for vulnerabilities.
   - Blocks on Critical and High severity alerts.

## Pre-PR Quality Checklist

Before opening or merging a Pull Request:

1. **Run Backend Code Review**:
   ```powershell
   ./scripts/codereview-backend.ps1
   ```
   Must pass all quality gates and produce 0 Critical, 0 High issues in `docs/codereview/reports/BACKEND_REPORT.md`.

2. **Run Frontend Code Review**:
   ```powershell
   ./scripts/codereview-frontend.ps1
   ```
   Must pass all quality gates and produce 0 Critical, 0 High issues in `docs/codereview/reports/FRONTEND_REPORT.md`.

3. **Verify Database Migrations**:
   - Ensure any entity changes have an accompanying EF Core migration.
   - Test DbMigrator: `dotnet run --project backend/src/G54.DbMigrator`.

4. **Verify UI & Accessibility**:
   - Ensure components follow `frontend/docs/DESIGN.md` guidelines.
   - Check responsive layouts across desktop, tablet, and mobile.

5. **Secrets & Credentials**:
   - Never commit `.env`, connection strings with production secrets, or JWT private keys.
   - Use environment variable placeholders (`__API_URL__`, `ConnectionStrings__Postgres`).
