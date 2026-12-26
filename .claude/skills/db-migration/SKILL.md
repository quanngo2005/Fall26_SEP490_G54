---
name: db-migration
description: Use when changing PostgreSQL schema, EF Core entities, migrations, embedded SQL seed scripts, connection strings, or the G54 DbMigrator.
---

# Database Migration & Seeding (Strict Standard)

## Architecture & Facts

- **Database**: PostgreSQL 16 (`bpms_db` in Docker/dev; user `postgres`, port `5432`).
- **DbContext & Migrations**: `backend/src/G54.DAL/AppDbContext.cs`, `backend/src/G54.DAL/Migrations/`.
- **Embedded Dev Seed Pipeline**: `backend/src/G54.DAL/DatabaseSeeder.cs` executes the ordered embedded SQL scripts in `backend/src/G54.DAL/Scripts/Seed/`:
  - `01_master_data.sql` (organization, KPI catalog, employees, access control, work types, 2026 periods) -> `02_targets_2025_2026.sql` -> `03_performance_2025_2026.sql` -> `04_demo_samples.sql` -> `Acceptance/01_dashboard.sql` (acceptance mode only) -> `05_foundation_2027.sql` (Master Spec CN-HN roster of 28 RM, 2027 period tree, Profile B) -> `06_targets_2027.sql` -> `07_operations_2027.sql` (`06`-`07` are skipped in acceptance mode)
  - The order is the `DemoScripts` / `AcceptanceScripts` lists in `DatabaseSeeder.cs`, not the file names: a script missing from the lists never runs. Add new seed data to the matching section of an existing file. Later files read temp tables of earlier ones, so do not reorder them. Each section header names the old file it came from (merged 2026-12-25).
  - Runs inside a single transaction with `SeedCommandTimeout = 5 minutes`, then synchronizes demo accounts (`NV001..NV045`, `NV046-SO`, `NV047-SO`) and `PositionMapping` roles (`DemoUserRolesSql`).
  - **Acceptance fixtures** (`SeedDataOptions`, env `SeedData__AcceptanceFixtures`, default `false`): `Scripts/Acceptance/00_remove_acceptance_fixtures.sql` always runs first and removes the `Acceptance/01_dashboard.sql` rows by their exact keys (and sets `DEMO-F1-NO-ACCOUNT` INACTIVE). Dev/demo databases therefore keep no fixture data; only an isolated acceptance environment sets the flag to `true`, which re-creates `Acceptance/01_dashboard.sql` for the current month and adds `Scripts/Acceptance/02_extra_cases.sql` (account-creation demo, risk event states). `DemoSeedDatabaseFixture` seeds in acceptance mode, `OperationalSeedDatabaseFixture` in the default mode.
- **DbMigrator**: `backend/src/G54.DbMigrator/Program.cs` runs `MigrateAsync` then `DatabaseSeeder.SeedAsync`. In Docker, `migrator` must exit `0` before `api` starts.

## Create & Verify A Migration

```powershell
dotnet tool install --global dotnet-ef --version 8.*   # once
dotnet ef migrations add <DescriptiveName> --project backend/src/G54.DAL --startup-project backend/src/G54.DbMigrator
dotnet ef migrations has-pending-model-changes --project backend/src/G54.DAL --startup-project backend/src/G54.DAL --context AppDbContext
```

## Apply & Reset Commands

- **Native**: `dotnet run --project backend/src/G54.DbMigrator` (or `./run.ps1` which runs migrator before starting apps).
- **Reset dev business data only** (keeps org/accounts/roles/KPI catalog, rebuilds targets/works/evaluations): `./run.ps1 -ResetDevData` (executes `backend/src/G54.DAL/Scripts/reset_dev_business_data.sql`).
- **Docker migrator**: `docker compose --env-file docker/.env -f docker/docker-compose.yml up migrator`.
- **Full local volume wipe** (destructive, dev only): `docker compose --env-file docker/.env -f docker/docker-compose.yml down -v`.

## Strict Rules

1. **Zero Pending Model Changes (`BE-08` Gate)**: Every entity/`OnModelCreating` change requires a matching EF Core migration in the same change. Never edit a migration that has already been merged to `dev`.
2. **Safe `Down()` Rollback**: Every migration must implement a valid `Down()` reversal.
   - **PostgreSQL Enum Warning**: PostgreSQL cannot drop an enum value (`ALTER TYPE ... DROP VALUE` does not exist). Before adding labels to a PostgreSQL native enum, verify how `DemoSeedPostgresTests` and rollback tests behave, or prefer `CHECK`-constrained `varchar` columns matching surrounding entities.
3. **Snake Case & Constraints**: Use `snake_case` for all table, column, index, and constraint names. Respect existing DB triggers (e.g. `trg_validate_target_children_sum` and `(department_id IS NOT NULL) <> (employee_id IS NOT NULL)` on `target_assignment`).
4. **Idempotent Seeds**: Every statement in `G54.DAL/Scripts/Seed/*.sql` and `DatabaseSeeder.cs` MUST be safe to re-run repeatedly (`ON CONFLICT DO NOTHING` / `DO UPDATE`, deterministic `5eed0000-...` UUIDs, and consistent permission matrix grants matching `docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md`).
5. **Mandatory PostgreSQL Test Verification**: Whenever adding/changing a migration, DB trigger, constraint, or seed script, run the Testcontainers PostgreSQL tests (`DemoSeedPostgresTests` and feature `*PostgresTests`) via `./scripts/codereview-backend.ps1` — EF InMemory never validates SQL migrations, triggers, or constraints.
6. **Never**: Call `Database.Migrate()` inside `G54.Api`, hardcode production credentials, or drop columns/tables without an explicit data-migration plan.
