/** User accounts (SCR-ADM-01/02). See docs/api/USER_ACCOUNT_CONTRACT.md. */
export type UserAccountStatus = 'ACTIVE' | 'LOCKED' | 'EMPLOYEE_TERMINATED';

export interface UserAccountSummary {
  id: string;
  username: string;
  employeeCode: string;
  fullName: string;
  departmentCode: string;
  departmentName: string;
  jobPositionTitle: string | null;
  roleId: string;
  roleName: string;
  status: UserAccountStatus;
  branchId?: string | null;
  branchCode?: string | null;
  branchName?: string | null;
}

export interface UserAccountHistoryEntry {
  occurredAt: string;
  event: string;
  actor: string;
}

export interface UserAccountDetail extends UserAccountSummary {
  employeeId: string;
  suggestedRoleId: string | null;
  createdAt: string;
  createdBy: string;
  passwordChangedAt: string | null;
  history: UserAccountHistoryEntry[];
}

export interface UserAccountFilter {
  keyword?: string;
  branchId?: string;
  roleId?: string;
  departmentId?: string;
  status?: UserAccountStatus;
  page?: number;
  pageSize?: number;
}

export interface UserAccountSummaryCounts {
  activeCount: number;
  lockedCount: number;
  employeesWithoutAccountCount: number;
}

export interface EligibleEmployee {
  id: string;
  employeeCode: string;
  fullName: string;
  departmentCode: string;
  departmentName: string;
  jobPositionTitle: string | null;
  email: string;
  source: string;
  suggestedRoleId: string | null;
  suggestedUsername: string | null;
  branchId?: string | null;
  branchCode?: string | null;
  branchName?: string | null;
}

export interface CreateUserAccountPayload {
  employeeId?: string | null;
  username: string;
  roleId: string;
  mustChangePassword: boolean;
  initialPassword?: string | null;
  employeeCode?: string | null;
  fullName?: string | null;
  email?: string | null;
  branchId?: string | null;
  departmentId?: string | null;
  jobPositionId?: string | null;
}

export interface CreateUserAccountResult {
  account: UserAccountDetail;
  temporaryPassword: string;
}

export interface UpdateUserAccountPayload {
  roleId: string;
}

export interface ResetUserPasswordResult {
  temporaryPassword: string;
}

export interface AccountAvailability {
  available: boolean;
  suggestedEmail: string | null;
}
