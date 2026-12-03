# Role Permission Matrix Contract (SCR-ADM-03-M2)

Status: **partially implemented** — `GET /roles` is available from the backend;
the permission-matrix routes remain planned.

All endpoints require `[HasPermission("role", "update", "System")]` (SYSTEM_ADMIN) and use the standard `ApiResponse<T>` envelope (see `API_CONVENTIONS.md`).

| Method | Endpoint | Description |
|---|---|---|
| GET | `/roles` | List roles for the selector |
| GET | `/roles/{roleId}/permission-matrix` | Matrix of resource × action → scope for a role |
| PUT | `/roles/{roleId}/permission-matrix` | Apply changed cells (optimistic concurrency) |

## Models

```jsonc
// RoleOption
{ "id": "uuid", "code": "DM", "name": "Trưởng phòng", "isSystem": true }

// RolePermissionMatrix
{
  "roleId": "uuid",
  "version": 3,
  "modules": [
    {
      "module": "kpi", "name": "KPI & Mục tiêu",
      "resources": [
        {
          "resource": "target", "name": "Mục tiêu nhân viên",
          "cells": [
            { "action": "view", "applicable": true, "scope": "Dept", "locked": false, "allowedScopes": null },
            { "action": "create", "applicable": true, "scope": null, "locked": true, "lockReason": "Chỉ System Admin tạo KPI" },
            { "action": "approve", "applicable": false, "scope": null, "locked": false }
          ]
        }
      ]
    }
  ]
}
```

- `action`: `view | create | update | approve | import | export`. Missing cell = not applicable.
- `scope`: `Own | Dept | Branch | All | null` (null = not granted), matching `PermissionScopes`.
- `locked`: business-fixed cell; server must reject changes to it.
- `allowedScopes`: optional subset the admin may pick; null = all.

Matrix resources include the AI call triage permissions (`CALL_RECORDING_AI_TRIAGE_CONTRACT.md` §2):

| Resource | Actions | Seeded for |
|---|---|---|
| `ai_review_flag` | `read`, `review` | `VERIFIER`, `SYSTEM_ADMIN` (`All`) |
| `call_recording` | `play` | `VERIFIER`, `SYSTEM_ADMIN` (`All`) |

## PUT body

```json
{ "version": 3, "changes": [{ "resource": "target", "action": "view", "scope": "Branch" }] }
```

Only changed cells are sent. `scope: null` revokes. Returns the updated `RolePermissionMatrix` with a new `version`.

## Errors

| Status | errorCode | When |
|---|---|---|
| 400 | `VALIDATION_ERROR` | Unknown resource/action, non-applicable cell, scope outside `allowedScopes` |
| 403 | `FORBIDDEN` | Caller not SYSTEM_ADMIN, or a locked cell was changed |
| 404 | `ROLE_NOT_FOUND` | Unknown `roleId` |
| 409 | `VERSION_CONFLICT` | `version` is stale; the FE asks the user to reload |

## Role list (SCR-ADM-03)

Status: **implemented** for the list endpoint.

`GET /roles` returns `RoleSummary[]`, a superset of `RoleOption` (the matrix selector ignores the extra fields):

```jsonc
{ "id": "uuid", "code": "TELLER", "name": "Giao dịch viên", "isSystem": true,
  "description": null, "accountCount": 14, "status": "Active" } // status: Active | Inactive
```

`GET /roles/{roleId}/accounts` returns the accounts holding the role:

```jsonc
[{ "id": "uuid", "employeeCode": "NV001", "fullName": "Nguyễn Văn A", "departmentName": "Phòng GD 1" }]
```

The drawer's Permissions tab reuses `GET /roles/{roleId}/permission-matrix` and shows granted cells only. The History tab waits for a role audit endpoint.

## Standard matrix (as of 01/12/2026)

Every database holds exactly this matrix (seed `seed_dev_data.sql` for a fresh database, migration
`StandardizeRolePermissionMatrix` for an existing one): one row per role and permission, scopes `Own | Dept | Branch | All` only.
Grants of the six roles outside it are removed. The role of an account follows its job position (`PositionMapping`):

| Job position | Role |
|---|---|
| `TELLER` (Giao dịch viên), `SALES` (Chuyên viên Kinh doanh) | `EMPLOYEE` |
| `TELLER_MANAGER` (Trưởng phòng Giao dịch), `SALES_MANAGER` (Trưởng phòng Kinh doanh) | `DEPT_MANAGER` |
| `BRANCH_MANAGER` | `BRANCH_MANAGER` |
| `QA` | `VERIFIER` |
| `HR_OFFICER` | `HR_OFFICER` |
| `SYS_ADMIN` | `SYSTEM_ADMIN` |

| Permission | EMPLOYEE | DEPT_MANAGER | BRANCH_MANAGER | HR_OFFICER | VERIFIER | SYSTEM_ADMIN |
|---|---|---|---|---|---|---|
| WORK_READ | Own | Dept | Branch | | | All |
| WORK_CREATE | | Dept | Branch | | | All |
| WORK_UPDATE | Own | Dept | Branch | | | All |
| SUBMISSION_READ | Own | Dept | Branch | | Dept | All |
| SUBMISSION_CREATE | Own | Own | | | | All |
| VERIFICATION_DECIDE | | Dept | Branch | | Dept | All |
| KPI_READ | All | All | All | | All | All |
| KPI_MANAGE | | | | | | All |
| KPI_REQUEST, KPI_APPROVE | | | All | | | All |
| TARGET_MANAGE | | Dept | Branch | | | All |
| OBJECTIVE_READ | | Dept | Branch | | | All |
| OBJECTIVE_MANAGE | | | All | | | All |
| EVALUATION_READ | Own | Dept | Branch | All | Own | All |
| EVALUATION_SUBMIT, EVALUATION_CALIBRATE, EVALUATION_CALCULATE | | Dept | Branch | | | All |
| EVALUATION_FINALIZE | | | Branch | | | All |
| EVALUATION_PROFILE_APPROVE | | | All | | | All |
| EMPLOYEE_READ | Own | Dept | Branch | All | | All |
| ORGANIZATION_READ | | Dept | Branch | All | | All |
| JOB_POSITION_MANAGE | | Dept | Branch | | | |
| WORK_TYPE_MANAGE | | | | | | All |
| WORK_TYPE_APPROVE | | | All | | | |
| CAMPAIGN_READ, CAMPAIGN_MANAGE | | Dept | Branch | | | All |
| CAMPAIGN_CONTACT | Own | Own | Own | | | All |
| HANDOVER_CREATE, HANDOVER_RESPOND | Own | Own | Own | | | All |
| HANDOVER_SET_SHARE, HANDOVER_MANAGE | | Own | Own | | | All |
| NOTIFICATION_READ | Own | Own | Own | Own | Own | All |
| NOTIFICATION_SEND | | Dept | Branch | | | All |
| QUALITY_FLAG_CREATE, QUALITY_FLAG_REWORK | | Dept | Branch | | All | All |
| QUALITY_FLAG_READ, QUALITY_FLAG_DISMISS, QA_SAMPLE_READ, QA_SAMPLE_DECIDE | | | | | All | All |
| RISK_EVENT_READ | | Dept | Branch | | All | All |
| RISK_EVENT_CREATE / CONFIRM / DISMISS / RESOLVE / REVERSE | | | | | All | All |
| RECONCILIATION_READ | | Dept | Branch | | All | All |
| AI_REVIEW_FLAG_READ, AI_REVIEW_FLAG_REVIEW, CALL_RECORDING_PLAY | | | | | All | All |
| TRANSACTION_IMPORT_MANAGE, SERVICE_RATING_IMPORT_MANAGE | | All | All | | All | All |
| QUEUE_COUNTER_OPERATE | Own | | | | | All |
| QUEUE_COUNTER_SUPERVISE | | Dept | Branch | | | All |
| DATA_IMPORT, AUDIT_LOG_VIEW, ROLE_UPDATE, SYSTEM_PARAMETER_VIEW, SYSTEM_PARAMETER_UPDATE | | | | | | All |

`SYSTEM_ADMIN` holds every permission at `All` except `FULL_ACCESS`, `DEPARTMENT_MANAGE`, `EMPLOYEE_MANAGE`,
`JOB_POSITION_MANAGE` and `WORK_TYPE_APPROVE` (`DatabaseSeeder.SystemAdminExcludedPermissions`).
The department head (Trưởng phòng Giao dịch / Kinh doanh) runs a personal KPI as well, hence `SUBMISSION_CREATE` at `Own`;
`VerificationService` rejects verifying one's own submission, so a head's result is decided by someone else.
Their evaluation profiles `EP-SALES-MANAGER` / `EP-TELLER-MANAGER` are seeded with **placeholder weights** (same KPI tree as the
staff profiles, weights split evenly) until the team sets the real ones.

Open points for the team to confirm (not changed here): `SYSTEM_ADMIN` holds `KPI_APPROVE` and `EVALUATION_PROFILE_APPROVE`
although the Branch Manager approves what the admin creates; most `SUBMISSION_CREATE` / `WORK_*` endpoints only require
authentication, so the matrix gates the screens (sidebar, guards) more than the API.
