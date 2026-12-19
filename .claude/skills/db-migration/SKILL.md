---
name: db-migration
description: Use when changing PostgreSQL schema, EF Core entities, migrations, embedded SQL seed scripts, connection strings, or the G54 DbMigrator.
---

# Database Migration & Seeding (Strict Standard)

## Architecture & Facts

- **Database**: PostgreSQL 16 (`bpms_db` in Docker/dev; user `postgres`, port `5432`).
- **DbContext & Migrations**: `backend/src/G54.DAL/AppDbContext.cs`, `backend/src/G54.DAL/Migrations/`.
- **Embedded Dev Seed Pipeline**: `backend/src/G54.DAL/DatabaseSeeder.cs` executes the 12 ordered embedded SQL scripts in `backend/src/G54.DAL/Scripts/Seed/`:
  - `01_organization.sql` -> `02_kpi_catalog.sql` -> `03_positions_profiles_employees.sql` -> `04_access_control.sql` -> `05_work_types.sql` -> `06_periods.sql` -> `07_strategy_targets_work_items.sql` -> `08_comparison_year.sql` -> `09_evaluation_performance.sql` -> `10_work_transactions.sql` -> `11_target_acknowledgments.sql` -> `12_notifications_performance_history.sql`
  - Runs inside a single transaction with `SeedCommandTimeout = 5 minutes`, then synchronizes demo accounts (`NV001..NV035`) and `PositionMapping` roles (`DemoUserRolesSql`).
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
