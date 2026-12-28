# Admin Dashboard Contract

Status: **IMPLEMENTED** (2026-12-17) — supports the System Administrator home screen (`/home`, Action Center).

Served by `AdminDashboardController`, logic in `AdminDashboardService`.

Provides an operational overview for `SYSTEM_ADMIN`: account health and branch/role distribution, KPI/profile/work-type catalog readiness, recent import status, and latest system audit entries.

## Authorization & Permissions

All endpoints require authentication (`[Authorize]`) and System Administrator permission:
- `[HasPermission("role", "update", PermissionScopes.All)]`

Granted exclusively to `SYSTEM_ADMIN`. Other authenticated roles receive `403 Forbidden`; unauthenticated requests receive `401 Unauthorized` (`ProblemDetails`).

## Endpoints

| Method | Route | Description |
|---|---|---|
| `GET` | `/admin-dashboard` | Get System Administrator operational summary |

---

### 1. GET `/admin-dashboard`

#### Query Parameters

None.

#### Response `200 OK`

Standard `ApiResponse<AdminDashboardDto>` envelope (camelCase JSON).

```json
{
  "success": true,
  "status": 200,
  "data": {
    "asOf": "2026-12-17T13:05:00Z",
    "accounts": {
      "totalCount": 45,
      "activeCount": 45,
      "lockedCount": 0,
      "terminatedCount": 0,
      "employeesWithoutAccountCount": 1,
      "byBranch": [
        {
          "branchId": "5eed0000-0000-0000-0001-000000000020",
          "branchCode": "CN-HL",
          "branchName": "Chi nhánh Hoà Lạc",
          "activeCount": 10,
          "lockedCount": 0
        },
        {
          "branchId": "5eed0000-0000-0000-0001-000000000001",
          "branchCode": "CN-HN",
          "branchName": "Chi nhánh Hà Nội",
          "activeCount": 34,
          "lockedCount": 0
        },
        {
          "branchId": null,
          "branchCode": null,
          "branchName": null,
          "activeCount": 1,
          "lockedCount": 0
        }
      ],
      "byRole": [
        {
          "roleId": "5eed0000-0000-0000-0008-000000000004",
          "roleCode": "EMPLOYEE",
          "roleName": "Nhân viên",
          "accountCount": 32,
          "byBranch": [
            { "branchId": "5eed0000-0000-0000-0001-000000000020", "accountCount": 8 },
            { "branchId": "5eed0000-0000-0000-0001-000000000001", "accountCount": 24 }
          ]
        }
      ]
    },
    "catalog": {
      "kpis": {
        "totalCount": 26,
        "activeCount": 26,
        "draftCount": 0,
        "pendingApprovalCount": 0,
        "rejectedCount": 0
      },
      "evaluationProfiles": {
        "totalCount": 4,
        "activeCount": 4,
        "draftCount": 0,
        "pendingApprovalCount": 0,
        "rejectedCount": 0
      },
      "workTypes": {
        "totalCount": 18,
        "activeCount": 18,
        "unassignedPositionCount": 0
      }
    },
    "imports": {
      "totalBatches": 1,
      "batchesWithErrors": 1,
      "totalErrorRows": 5,
      "latestBatch": {
        "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
        "fileType": "TRANSACTION",
        "fileName": "06_Giao_dich.xlsx",
        "totalRows": 23,
        "importedRows": 18,
        "errorRows": 5,
        "importedAt": "2026-12-16T08:00:00Z"
      }
    },
    "recentAuditLogs": [
      {
        "id": "3fa85f64-5717-4562-b3fc-2c963f66afa7",
        "entityName": "RolePermissions",
        "entityId": "5eed0000-0000-0000-0008-000000000004",
        "action": "Update",
        "actorName": "Quản trị hệ thống",
        "occurredAt": "2026-12-17T09:15:00Z",
        "changedColumns": ["Permissions"]
      }
    ]
  },
  "traceId": "00-..."
}
```

#### Field Rules

| Field | Rule |
|---|---|
| `asOf` | UTC timestamp (`ISO 8601`) generated when the summary was computed. |
| `accounts.activeCount` | Accounts where `!isLocked && employee.status == ACTIVE`. |
| `accounts.lockedCount` | Accounts where `isLocked && employee.status != TERMINATED`. |
| `accounts.terminatedCount` | Accounts where `employee.status == TERMINATED`. |
| `accounts.employeesWithoutAccountCount` | Non-terminated employees without an account. |
| `accounts.byBranch` | Active branch departments (`levelType == BRANCH`) ordered by `branchName`, counting non-terminated accounts whose department falls in the branch subtree. If any non-terminated account belongs to Head Office / outside a branch subtree, an additional trailing bucket with `branchId: null, branchCode: null, branchName: null` is appended. |
| `accounts.byRole` | Active roles with total assigned `accountCount` and per-active-branch counts (`byBranch`, matching `accounts.byBranch` entries with non-null `branchId`), ordered by `accountCount` descending, then `roleName` ascending. |
| `catalog.workTypes.unassignedPositionCount` | Active work types with zero linked job positions (`job_position_work_type`). |
| `imports.latestBatch` | Most recent `import_batch` ordered by `importedAt` descending, or `null` when no imports exist. `fileType` is `"TRANSACTION"` or `"SERVICE_RATING"`. |
| `recentAuditLogs` | Up to 8 most recent entries from `audit_log`, ordered by `occurredAt` descending. `action` is `Create`, `Update`, `Delete`, or `SoftDelete`. |

#### Error Responses

- `401 Unauthorized` (`ProblemDetails`) — missing or invalid JWT.
- `403 Forbidden` (`ProblemDetails`) — caller lacks `role:update` with `All` scope.
