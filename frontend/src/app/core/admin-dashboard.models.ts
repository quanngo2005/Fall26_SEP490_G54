/** System Administrator home dashboard. Contract: docs/api/ADMIN_DASHBOARD_CONTRACT.md. */
export interface AdminDashboard {
  asOf: string;
  accounts: AdminAccountOverview;
  catalog: AdminCatalogOverview;
  imports: AdminImportOverview;
  recentAuditLogs: AdminAuditLogItem[];
}

export interface AdminAccountOverview {
  totalCount: number;
  activeCount: number;
  lockedCount: number;
  terminatedCount: number;
  employeesWithoutAccountCount: number;
  byBranch: AdminBranchAccountCount[];
  byRole: AdminRoleAccountCount[];
}

export interface AdminBranchAccountCount {
  branchId: string | null;
  branchCode: string | null;
  branchName: string | null;
  activeCount: number;
  lockedCount: number;
}

export interface AdminRoleAccountCount {
  roleId: string;
  roleCode: string;
  roleName: string;
  accountCount: number;
  byBranch: AdminRoleBranchCount[];
}

export interface AdminRoleBranchCount {
  branchId: string;
  accountCount: number;
}

export interface AdminCatalogOverview {
  kpis: AdminApprovalStatusCounts;
  evaluationProfiles: AdminApprovalStatusCounts;
  workTypes: AdminWorkTypeOverview;
}

export interface AdminApprovalStatusCounts {
  totalCount: number;
  activeCount: number;
  draftCount: number;
  pendingApprovalCount: number;
  rejectedCount: number;
}

export interface AdminWorkTypeOverview {
  totalCount: number;
  activeCount: number;
  unassignedPositionCount: number;
}

export interface AdminImportOverview {
  totalBatches: number;
  batchesWithErrors: number;
  totalErrorRows: number;
  latestBatch: AdminLatestImportBatch | null;
}

export interface AdminLatestImportBatch {
  id: string;
  fileType: 'TRANSACTION' | 'SERVICE_RATING';
  fileName: string;
  totalRows: number;
  importedRows: number;
  errorRows: number;
  importedAt: string;
}

export interface AdminAuditLogItem {
  id: string;
  entityName: string;
  entityId: string;
  action: 'Create' | 'Update' | 'Delete' | 'SoftDelete' | string;
  actorName: string | null;
  occurredAt: string;
  changedColumns: string[] | null;
}
