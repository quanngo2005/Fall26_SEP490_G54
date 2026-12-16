/** Role permission configuration (SCR-ADM-03 / SCR-ADM-03-M2). See docs/api/ROLE_PERMISSION_MATRIX_CONTRACT.md. */

/** Mirrors G54.BLL.Common.Constants.PermissionScopes; `null` means not granted. */
export const PERMISSION_SCOPES = ['Own', 'Dept', 'Branch', 'All'] as const;
export type PermissionScope = (typeof PERMISSION_SCOPES)[number];

export interface RoleOption {
  id: string;
  code: string;
  name: string;
  isSystem: boolean;
}

export interface RolePermissionItem {
  permissionId: string;
  code: string;
  name: string;
  resource: string;
  action: string;
  scope: PermissionScope | null;
  locked: boolean;
  lockReasonCode?: string | null;
  allowedScopes?: PermissionScope[] | null;
}

export interface RolePermissionModule {
  module: string;
  permissions: RolePermissionItem[];
}

export interface RolePermissionMatrix {
  roleId: string;
  roleCode: string;
  roleName: string;
  version: number;
  modules: RolePermissionModule[];
}

export interface RolePermissionChange {
  permissionId: string;
  scope: PermissionScope | null;
}

export interface RolePermissionMatrixSavePayload {
  version: number;
  changes: RolePermissionChange[];
}

/** Role list row (SCR-ADM-03). `GET /roles` returns these; extra fields are optional for selectors. */
export type RoleStatus = 'Active' | 'Inactive';

export interface RoleSummary extends RoleOption {
  description?: string | null;
  accountCount: number;
  status: RoleStatus;
}

export type RoleAccountStatus = 'ACTIVE' | 'LOCKED' | 'EMPLOYEE_TERMINATED';

export interface RoleAccount {
  id: string;
  username: string;
  employeeCode: string;
  fullName: string;
  departmentName?: string | null;
  status: RoleAccountStatus;
}

export interface RoleAuditHistoryChange {
  permissionCode: string;
  permissionName: string;
  oldScope: PermissionScope | null;
  newScope: PermissionScope | null;
}

export interface RoleAuditHistoryItem {
  id: string;
  action: string;
  actorName: string;
  occurredAt: string;
  changes: RoleAuditHistoryChange[];
}
