---
name: diagram-g54
description: Use when drawing sequence or class diagrams of G54 backend flows (diagrams/ folder): sequence via PlantUML/Kroki, class diagrams via the local right-angle renderer scripts/render_class.py. Follows the team's sample style (actor, FrontendUI, Controller, Service, helper services, Repository, Database; dashed returns with values) and the real code layers, where every DB access goes Service -> Repository -> Database and returns Database -> Repository -> Service. For draw.io output, use drawio-sequence or drawio-class.
---

# G54 Diagrams (PlantUML via Kroki)

A diagram that disagrees with the code is worse than none. Trace first, draw second. Match the team's sample style (below), not a generic UML look.

## 1. Trace Before Drawing

For each use case, locate the controller action and service method (via GitNexus `context` / `query` with `repo: "Fall26_SEP490_G54"` or `Select-String`), read only the relevant slice with `read_file` (`StartLine`/`EndLine`), and list every collaborator it actually calls:

- **Repository layer**: services reach data through `uow.<Repo>` (generic `IRepository<T>`: `Query()`, `AddAsync`, `RemoveRange`; plus `ITargetAssignmentRepository`, `IEvaluationPeriodRepository`, etc.). Use real method names. Re-scan the service in `pwsh` before drawing because services get refactored:
  ```powershell
  Select-String -Path backend\src\G54.BLL\Services\<Service>.cs -Pattern "uow\.\w+\.\w+|\bdb\.\w+|permissions\.\w+|notifier\.\w+|changeLog\.\w+" -AllMatches |
    ForEach-Object { $_.Matches.Value } | Group-Object | Select-Object Count, Name
  ```
  If `db.<Entity>` still appears, draw what the code actually does.
- **Access check** (manager flows): `DepartmentAccessGuard.EnsureDepartmentAccessAsync` -> `IPermissionService.HasPermissionAsync(userId, "target", "manage", "All")`; if not `All`, `uow.TargetAssignments.GetAccountDepartmentIdAsync` + `GetDescendantDepartmentIdsAsync`. Employee self-service flows (`my-targets`) have no guard; the caller is resolved from the token (`ResolveEmployeeAsync`, 403 if no employee).
- **Transactions**: `uow.ExecuteInTransactionAsync` around writes. `AddAsync` / `RemoveRange` / entity mutations are tracked and flushed at `SaveChangesAsync` / `COMMIT`.
- **Side services**: `ITargetChangeLogService.LogAsync`, `INotifier.TryPublishAsync`, `IDepartmentService`. They may own their own `AppDbContext`; draw their DB call from that lifeline only when the code actually does it.
- **Errors**: every `throw` becomes an `alt` branch with the exception, error code (`ErrorCodes.*`), and HTTP status.
- **Parallel tracing**: when tracing multiple use cases/endpoints at once, you may delegate read-only tracing to `research` subagents (`Model: "flash"`, reminding them not to call `update_plan` or `wrap_up`).

## 2. Sequence Diagram Style (follow the sample)

Lifelines, left to right:

The actor is named after the real role(s) that use the case, never a generic `User` (e.g. `actor "Teller / Sales" as User` for employee-side My Targets, `Branch Manager`, `Department Manager`). Take the role from the use case, `[Authorize]` / `[HasPermission]`, or ask when unclear. Then:

`<Role>` (actor) -> `FrontendUI` -> `<Name>Controller` -> `<Name>Service` -> helper services (`IPermissionService`, `TargetChangeLogService`, `INotifier`, ...) -> `UnitOfWork (repositories)` (or the specific repository) -> `Database` (PostgreSQL cylinder, last).

Rules:

- **First message** is the user action into `FrontendUI` (`Open My Targets`, `Click Confirm`), then `FrontendUI -> Controller` with the HTTP call (`POST /my-targets/{year}/confirm`), then `Controller -> Service` with the real method signature.
- **Keep `autonumber`**. No notes, no `==` section bars unless a diagram truly has two flows. Keep message text short: method name + key arguments.
- **Keep activation bars** on every active lifeline (`activate` / `deactivate`), including controller, service, helper services, and repository; self-calls use a self arrow.
- **DB access, always three hops**: `Service -> Repository : Repo.Query(...)`, `Repository -> Database : SELECT ...` (short label, e.g. `Check DB (expiry & match)`, `UPDATE Feedback`), then returns `Database --> Repository : <Entity names>` (e.g. `Employee, Department`, never `rows`), `Repository --> Service : <variable or entity>` (e.g. `employee`, `yearRows`). Writes: `Repository -> Database : INSERT / UPDATE` at `SaveChangesAsync`, return entity name, then `saved` to the service.
- **Returns** are dashed with the value or type (`boolean`, `User Details`, `void`, `ApiResponse<T>`), never a bare `return`.
- **Alt frames** show the guard without brackets: `alt Token invalid or expired` (PlantUML adds `[ ]` automatically; typing `alt [text]` renders a blue link and `alt ~[text]` renders `[[text]]`). Include the error return to the controller and HTTP status to `FrontendUI` (`401 Unauthorized`). Show main error branches only; do not list every trivial field check.
- **Final response**: `Service --> Controller : ApiResponse<Dto>`, `Controller --> FrontendUI : 200 OK (what is returned)`, `FrontendUI --> User`.
- **Footer lifelines** repeat at the bottom (PlantUML default; do not `hide footbox`).

Skeleton:

```plantuml
@startuml
title <UC name>
skinparam shadowing false
skinparam defaultFontName "Segoe UI"
skinparam defaultFontSize 12
skinparam sequenceMessageAlign left
skinparam maxMessageSize 170
skinparam ParticipantBackgroundColor #E8E8F5
skinparam ParticipantBorderColor #CCCCCC
skinparam SequenceLifeLineBorderColor #AAAAAA
skinparam ArrowColor #222222
autonumber
actor "Teller / Sales" as User
participant FrontendUI
participant ":MyTargetsController" as MyTargetsController
participant ":MyTargetsService" as MyTargetsService
participant "UnitOfWork (repositories)" as Repo
database Database

User -> FrontendUI : Click Confirm
FrontendUI -> MyTargetsController : POST /my-targets/{year}/confirm
activate MyTargetsController
MyTargetsController -> MyTargetsService : ConfirmAsync(userId, year)
activate MyTargetsService
MyTargetsService -> Repo : EmployeeTargetAcks.Query(employeeId, year)
activate Repo
Repo -> Database : SELECT EmployeeTargetAck
Database --> Repo : EmployeeTargetAck
Repo --> MyTargetsService : ack
deactivate Repo
alt already Confirmed
  MyTargetsService --> MyTargetsController : ConflictException (TARGET_ACK_INVALID_STATE)
  MyTargetsController --> FrontendUI : 409 Conflict
end
MyTargetsService --> MyTargetsController : ApiResponse<ConfirmMyTargetsResultDto>
deactivate MyTargetsService
MyTargetsController --> FrontendUI : 200 OK
deactivate MyTargetsController
FrontendUI --> User : Targets confirmed
@enduml
```

Up to 8 lifelines when the code really has them; merge side services into one lifeline if needed.

## 2b. A4 Page Limit (mandatory)

Every diagram image must fit one A4 portrait page scaled to 17 cm width with room to spare: `height / width <= 1.40` (about 24 cm tall, leaving at least 2 lines under the 25.7 cm text area). Always verify the ratio printed by [render.js](./scripts/render.js); do not deliver a diagram above `1.40`.

When a diagram is too tall:
1. Split by request — one HTTP endpoint per diagram (`-1-approve`, `-2-adjust`), never two flows in one image.
2. If one endpoint is still too tall, split at the transaction point into `-a` (validate) and `-b` (apply) using [split.js](./scripts/split.js). Part `b` starts with `note over Svc : continued from part 1/2`, then re-activates `Ctrl` and `Svc`.
3. Move repeated blocks into a shared diagram and call it with `ref over Svc, Perm, Repo : <Name>` (for example `diagrams/department-access-check.puml` for `DepartmentAccessGuard`), keeping only the `403` branch inline.
4. Keep `skinparam maxMessageSize 170` to wrap long labels, and keep entity lists in DB replies short. Never use `skinparam ParticipantPadding` (Kroki renders an `"is ignored"` warning inside the image).

## 2c. Generator & Cross-Platform Rendering

Write the compact DSL into Antigravity's scratch directory (`<appDataDir>\brain\<conversation-id>\scratch\<flow>.dsl`, never inside the repo), then generate and render in two steps:

1. **Generate `.puml` (sandboxed, `BypassSandbox: false`)** using [gen.js](./scripts/gen.js) (reference: [reply-feedback.dsl](./examples/reply-feedback.dsl)):
   ```powershell
   node .claude/skills/diagram-g54/scripts/gen.js <scratch>\<flow>.dsl diagrams\<slug>.puml
   ```
2. **Render PNG + SVG via Kroki (requires network → run by itself with `BypassSandbox: true`)** using [render.js](./scripts/render.js):
   ```powershell
   node .claude/skills/diagram-g54/scripts/render.js diagrams\<slug>.puml
   ```
   `render.js` normalizes `~[...]` guards, ensures `skinparam maxMessageSize 170`, fetches `.png` + `.svg` from `https://kroki.io/plantuml/`, validates the PNG header and SVG (`Syntax Error` / `is ignored`), and prints dimensions, A4 ratio, and `TOO TALL` warnings.
3. **Split if `TOO TALL` (sandboxed, `BypassSandbox: false`)** using [split.js](./scripts/split.js):
   ```powershell
   node .claude/skills/diagram-g54/scripts/split.js <scratch>\<flow>.dsl <scratch>\<outBase> "<regex of first line of part 2>" Validate Apply
   ```
   Then regenerate `-a.puml` / `-b.puml` and re-render with `render.js`.

DSL lines (everything else passes through as raw PlantUML):

| Line | Expands to |
| --- | --- |
| `@title`, `@actor <role>`, `@ctrl <Controller>`, `@svc <Service>`, `@with Perm Dept Log Notif Def Commit` | header and lifelines (`User`, `UI`, `Ctrl`, `Svc`, `Repo`, `DB` are the aliases for raw lines) |
| `R <Repo.Call> ; <SELECT text> ; <Entities> ; <return var>` | Service -> Repo -> DB -> Repo -> Service with activation on `Repo` |
| `W <Repo.AddAsync(...)> ; tracked` | tracked write (no DB hop until save) |
| `SAVE ; <Entities>` | `SaveChangesAsync` with `INSERT / UPDATE` and entity reply |
| `TXBEGIN` / `TXEND ; <Entities>` | `ExecuteInTransactionAsync` ... flush + `COMMIT` |
| `ERRALT <guard> ; <Exception> ; <HTTP status>` | `alt` frame: `Svc -> Ctrl -> UI -> User` `"Show error"` |
| `ACCESS` | `ref` to `department-access-check` plus the `403` `alt` (use shared `diagrams/department-access-check.puml`) |
| `LOG <call>` / `NOTIFY <call>` | helper service hits DB directly (when that service still owns an `AppDbContext`) |
| `AS <Alias>` | switch caller alias (`Svc`, `Def`, `Commit`, ...) for subsequent `R` / `ERRALT` lines |

## 3. Class Diagram Rules

Class diagrams are **not** rendered by Kroki. Write `diagrams/<slug>.puml` (the plain PlantUML subset below), then draw it locally with right-angle connectors:

```powershell
python .claude/skills/diagram-g54/scripts/render_class.py diagrams/<slug>-class-diagram.puml
```

It writes `<slug>.svg` and `<slug>.png` next to the `.puml` and prints `size=... ratio=...` (needs Python 3 with Pillow: `pip install pillow`; uses Segoe UI on Windows, DejaVu Sans / Arial elsewhere; nothing is sent online; `scripts/_router.py` is its helper). The `.puml` stays the source of truth.

Content:

- Packages mirror layers, top to bottom: `G54.Api (Controllers)`, `G54.BLL (Services)`, `G54.DAL (Persistence)`, `G54.DAL (Entities)`.
- Include controller, service interface + implementation, `IUnitOfWork` with the `IRepository<T>` / specific repositories it exposes, `IPermissionService` and `DepartmentAccessGuard` when used, helper services, and entities.
- Dependency arrows follow the code: `Api -> BLL -> DAL`. Services depend on `IUnitOfWork` only; draw `AppDbContext` under the repositories, not under services (unless the code still injects it).
- Draw only what the feature touches. Entities: show only the attributes the feature reads or writes.

Supported `.puml` syntax (anything else is ignored): `title`, `package "name" #color { ... }`, `class` / `interface` (optional `<<Stereotype>>`, optional `"Label<T>" as Alias`, members one per line in `{ }`), `note right of X ... end note`, and the relations `..>` (dependency), `..|>` (realization), `*--` (composition), `-->` / `<--` (association, optional quoted multiplicities on each side), each with an optional `: label`. `-[hidden]down->` lines and `skinparam` are skipped; layout does not need them.

Connector rules (the same as the ERD):

- Only straight or right-angled lines, never diagonal or curved; lines meet the side of the class box and several lines on one side are spread evenly.
- Notation: dependency = dashed line + open arrow; realization = dashed + hollow triangle; composition = solid + filled diamond on the owner; association = solid + open arrow with multiplicities (`1`, `0..1`, `0..*`); note link = dashed, no head; self reference = small loop with its label.
- The renderer picks sides by position (target below, above or beside), orders classes inside a package by their links to other packages, and wraps wide packages into rows. Do not hand-place anything.

After rendering, open the `.png`, check that no label sits on a line or box, and fix the `.puml` (fewer links, shorter member lists) rather than editing the image. The A4 limit in 2b applies: if `ratio > 1.40`, split the diagram (for example one per endpoint, or persistence and entities on their own page).

## 4. Output & Verification

- Files: `diagrams/<slug>.puml`, `diagrams/<slug>.png`, `diagrams/<slug>.svg` (class diagrams: written by `render_class.py`), and `diagrams/<slug>.md` (listing the traced classes/files, A4 fit dimensions, and `"as of"` date).
- Edit `.puml` files directly with `write_file` / `edit_file` (never via shell string hacks).
- Sequence diagrams: confirm `render.js` reports `errors=0` and `ratio <= 1.40`. Class diagrams: confirm `render_class.py` reports `ratio <= 1.40`.
- Inspect at least one generated `.png` using `read_file` to verify visual layout, alignment, and readability before reporting completion.
