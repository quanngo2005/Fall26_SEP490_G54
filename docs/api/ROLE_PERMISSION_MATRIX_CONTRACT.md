# Role Permission Matrix Contract (SCR-ADM-03 / SCR-ADM-03-M2)

Status: **implemented** — all role listing, accounts, permission-matrix read/write, and audit history endpoints are served by the backend.

All endpoints require `[HasPermission("role", "update", "System")]` (`SYSTEM_ADMIN`) and use the standard `ApiResponse<T>` envelope (see `API_CONVENTIONS.md`).

| Method | Endpoint | Description |
|---|---|---|
| GET | `/roles` | List all roles (`RoleSummary[]`) |
| GET | `/roles/{roleId}/accounts` | List accounts assigned to a role (`RoleAccount[]`) |
| GET | `/roles/{roleId}/permission-matrix` | Grouped list of all system permissions and their granted scope for a role |
| PUT | `/roles/{roleId}/permission-matrix` | Apply changed permission scopes (optimistic concurrency + audit log + cache invalidation) |
| GET | `/roles/{roleId}/history` | Audit history of permission changes for a role (`RoleAuditHistoryItem[]`) |

## Models

```jsonc
// RoleSummary (GET /roles)
{
  "id": "uuid",
  "code": "DEPT_MANAGER",
  "name": "Trưởng phòng",
  "isSystem": true,
  "description": "Quản lý phòng ban của mình",
  "accountCount": 4,
  "status": "Active" // Active | Inactive
}

// RoleAccount (GET /roles/{roleId}/accounts)
{
  "id": "uuid",
  "username": "manager@bpms.com",
  "employeeCode": "NV002",
  "fullName": "Nguyễn Văn A",
  "departmentName": "Phòng Kinh doanh",
  "status": "ACTIVE" // ACTIVE | LOCKED | EMPLOYEE_TERMINATED
}

// RolePermissionMatrix (GET / PUT /roles/{roleId}/permission-matrix)
{
  "roleId": "uuid",
  "roleCode": "DEPT_MANAGER",
  "roleName": "Trưởng phòng",
  "version": 1734340000000,
  "modules": [
    {
      "module": "work",
      "permissions": [
        {
          "permissionId": "uuid",
          "code": "WORK_READ",
          "name": "Xem công việc",
          "resource": "work",
          "action": "read",
          "scope": "Dept", // Own | Dept | Branch | All | null (not granted)
          "locked": false,
          "lockReasonCode": null, // ROLE_UPDATE_ADMIN_LOCKED | SYSTEM_ADMIN_EXCLUDED | null
          "allowedScopes": ["Own", "Dept", "Branch", "All"]
        }
      ]
    }
  ]
}

// RoleAuditHistoryItem (GET /roles/{roleId}/history)
{
  "id": "uuid",
  "action": "Update",
  "actorName": "Development Administrator",
  "occurredAt": "2026-12-16T09:50:00Z",
  "changes": [
    {
      "permissionCode": "WORK_READ",
      "permissionName": "Xem công việc",
      "oldScope": "Dept",
      "newScope": "Branch"
    }
  ]
}
```

- `module`: `work | kpi | evaluation | qaRisk | campaignOrg | system | other`. Frontend localizes module labels in VI/EN.
- `scope`: `Own | Dept | Branch | All | null` (`null` = not granted), matching `PermissionScopes`.
- `locked`: business-fixed permission for this role (e.g., `ROLE_UPDATE` and excluded permissions on `SYSTEM_ADMIN`); server rejects changes to locked permissions with `403 FORBIDDEN`.
- `version`: optimistic concurrency token derived from `role.UpdatedAt` (Unix epoch milliseconds).

## PUT body

```json
{
  "version": 1734340000000,
  "changes": [
    { "permissionId": "uuid", "scope": "Branch" },
    { "permissionId": "uuid2", "scope": null }
  ]
}
```

Only changed permissions are sent. `scope: null` revokes the permission. Returns the updated `RolePermissionMatrix` with a new `version`, invalidates cached user permissions for all accounts holding the role, and writes an `AuditLog` entry (`entityName = "RolePermissions"`, `entityId = roleId`).

## Errors

| Status | errorCode | When |
|---|---|---|
| 400 | `VALIDATION_ERROR` | Empty/duplicate changes, unknown/excluded `permissionId`, or unsupported `scope` |
| 403 | `FORBIDDEN` | Caller not SYSTEM_ADMIN, or a locked permission was changed |
| 404 | `ROLE_NOT_FOUND` | Unknown `roleId` |
| 409 | `VERSION_CONFLICT` | `version` is stale; the FE asks the user to reload |

## Standard matrix (as of 01/12/2026)

Every database holds exactly this matrix (seed `seed_dev_data.sql` for a fresh database, migration
`StandardizeRolePermissionMatrix` for an existing one): one row per role and permission, scopes `Own | Dept | Branch | All` only.
Grants of the six roles outside it are removed. The role of an account follows its job position (`PositionMapping`):

| Job position | Role |
|---|---|
| `SALES` (RM Khách hàng cá nhân) | `EMPLOYEE` |
| `SALES_MANAGER` (Trưởng bộ phận Kinh doanh), `PGD_DIRECTOR` (Giám đốc PGD) | `DEPT_MANAGER` |
| `BRANCH_MANAGER` | `BRANCH_MANAGER` |
| `QA` | `VERIFIER` |
| `HR_OFFICER` | `HR_OFFICER` |
| `SYS_ADMIN` | `SYSTEM_ADMIN` |

| Permission | EMPLOYEE | DEPT_MANAGER | BRANCH_MANAGER | HR_OFFICER | VERIFIER | SYSTEM_ADMIN |
|---|---|---|---|---|---|---|
| WORK_READ | Own | Dept | Branch | | | All |
| WORK_CREATE | Own | Dept | Branch | | | All |
| WORK_UPDATE | Own | Dept | Branch | | | All |
| SUBMISSION_READ | Own | Dept | Branch | | Dept | All |
| SUBMISSION_CREATE | Own | Own | | | | All |
| VERIFICATION_DECIDE | | Dept | Branch | | Dept | |
| KPI_READ | All | All | All | | All | All |
| KPI_MANAGE | | | | | | All |
| KPI_REQUEST, KPI_APPROVE | | | All | | | All |
| TARGET_MANAGE | | Dept | Branch | | | All |
| OBJECTIVE_READ | | Dept | Branch | | | All |
| OBJECTIVE_MANAGE | | | All | | | All |
| EVALUATION_READ | Own | Dept | Branch | All | Own | All |
| EVALUATION_SUBMIT, EVALUATION_CALIBRATE, EVALUATION_CALCULATE | | Dept | Branch | | | |
| EVALUATION_FINALIZE | | | Branch | | | |
| EVALUATION_PROFILE_APPROVE | | | All | | | All |
| EMPLOYEE_READ | Own | Dept | Branch | All | | All |
| ORGANIZATION_READ | | Dept | Branch | All | | All |
| JOB_POSITION_MANAGE | | Dept | Branch | | | |
| WORK_TYPE_MANAGE | | | | | | All |
| WORK_TYPE_APPROVE | | | All | | | |
| CAMPAIGN_READ, CAMPAIGN_MANAGE | | Dept | Branch | | | All |
| CAMPAIGN_CONTACT | Own | Own | Own | | | All |
| CUSTOMER_READ | Own | Dept | Branch | | | All |
| CUSTOMER_CONTACT | Own | Own | Own | | | |
| HANDOVER_CREATE, HANDOVER_RESPOND | Own | Own | Own | | | All |
| HANDOVER_SET_SHARE, HANDOVER_MANAGE | | Own | Own | | | All |
| NOTIFICATION_READ | Own | Own | Own | Own | Own | All |
| NOTIFICATION_SEND | | Dept | Branch | | | All |
| QUALITY_FLAG_CREATE, QUALITY_FLAG_REWORK | | Dept | Branch | | All | |
| QUALITY_FLAG_READ, QA_SAMPLE_READ | | | | | All | All |
| QUALITY_FLAG_DISMISS, QA_SAMPLE_DECIDE | | | | | All | |
| RISK_EVENT_READ | | Dept | Branch | | All | All |
| RISK_EVENT_CREATE / CONFIRM / DISMISS / RESOLVE / REVERSE | | | | | All | |
| RECONCILIATION_READ | | Dept | Branch | | All | All |
| TRANSACTION_IMPORT_MANAGE, SERVICE_RATING_IMPORT_MANAGE | | All | All | | All | All |
| DATA_IMPORT, AUDIT_LOG_VIEW, ROLE_UPDATE, SYSTEM_PARAMETER_VIEW, SYSTEM_PARAMETER_UPDATE | | | | | | All |

`SYSTEM_ADMIN` holds every permission at `All` except `FULL_ACCESS`, `DEPARTMENT_MANAGE`, `EMPLOYEE_MANAGE`,
`JOB_POSITION_MANAGE`, `WORK_TYPE_APPROVE`, `EVALUATION_SUBMIT`, `EVALUATION_CALIBRATE`, `EVALUATION_CALCULATE`,
`EVALUATION_FINALIZE` (P5Z-01: the system or a branch manager locks the period; managers run the evaluation), `VERIFICATION_DECIDE`,
`RISK_EVENT_CREATE` / `CONFIRM` / `DISMISS` / `RESOLVE` / `REVERSE`, `QUALITY_FLAG_CREATE` / `REWORK` / `DISMISS` and
`QA_SAMPLE_DECIDE` (Phase 6, TC-A02: the administrator does not decide work results and only reads QA cases) (`DatabaseSeeder.SystemAdminExcludedPermissions`).
The department head (Trưởng phòng Giao dịch / Kinh doanh) runs a personal KPI as well, hence `SUBMISSION_CREATE` at `Own`;
`VerificationService` rejects verifying one's own submission, so a head's result is decided by someone else.
Their evaluation profile `EP-SALES-MANAGER` is seeded with **placeholder weights** (same KPI tree as the
staff profiles, weights split evenly) until the team sets the real ones.

Open points for the team to confirm (not changed here): `SYSTEM_ADMIN` holds `KPI_APPROVE` and `EVALUATION_PROFILE_APPROVE`
although the Branch Manager approves what the admin creates; most `SUBMISSION_CREATE` / `WORK_*` endpoints only require
authentication, so the matrix gates the screens (sidebar, guards) more than the API.
