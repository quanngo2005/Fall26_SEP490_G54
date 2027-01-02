import { AllocationRule } from './campaign.models';
import { PagedResult } from './paged-result.model';

/** Wire values of `campaign_contact_status` (docs/api/CAMPAIGN_CONTRACT.md §5.3). */
export type ContactStatus =
  'NOT_CONTACTED' | 'CALLED' | 'APPOINTMENT_SET' | 'MET' | 'CLOSED' | 'LOST';

export const CONTACT_STATUSES: readonly ContactStatus[] = [
  'NOT_CONTACTED',
  'CALLED',
  'APPOINTMENT_SET',
  'MET',
  'CLOSED',
  'LOST',
];

/** Wire values of `lostReason` (docs/api/CAMPAIGN_CONTRACT.md §5.3). */
export const LOST_REASONS = [
  'REFUSED',
  'UNREACHABLE',
  'NOT_ELIGIBLE',
  'ALREADY_HAS_PRODUCT',
  'OTHER',
] as const;

export type LostReason = (typeof LOST_REASONS)[number];

/** The five groups customers are shown in (§5.8), in display order. */
export const CUSTOMER_GROUPS = [
  'NOT_CONTACTED',
  'UNREACHED',
  'IN_PROGRESS',
  'AGREED',
  'LOST',
] as const;

export type CustomerGroup = (typeof CUSTOMER_GROUPS)[number];

/** A customer with a final result can no longer be updated or reassigned. */
export function isFinalContact(status: ContactStatus): boolean {
  return status === 'CLOSED' || status === 'LOST';
}

export interface CampaignCustomer {
  id: string;
  /** Null while the customer is identified by phone only; required to close (§5.5). */
  customerCif: string | null;
  customerName: string;
  phone: string | null;
  note: string | null;
  assigneeEmployeeId: string | null;
  assigneeEmployeeName: string | null;
  contactStatus: ContactStatus;
  /** Answer of the latest call; null before the first one. */
  callAnswered: boolean | null;
  missedCallCount: number;
  appointmentAt: string | null;
  metAt: string | null;
  closedWorkTypeId: string | null;
  closedWorkTypeName: string | null;
  lostReason: LostReason | null;
  lostNote: string | null;
  workId: string | null;
  /** Mirrors the lead Work (NEW, IN_PROGRESS, SUBMITTED, REJECTED, ...); null while unassigned. */
  workStatus: string | null;
  updatedAt: string;
}

export interface CustomerStatusCount {
  status: ContactStatus;
  count: number;
}

export interface CustomerAssigneeSummary {
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  assigned: number;
  handled: number;
  closed: number;
  departmentId: string | null;
  departmentName: string | null;
  reached: number;
  confirmed: number;
  /** Still invited, the next step was planned before today. */
  appointmentLate: number;
  /** Still invited, nothing planned and no contact for too long. */
  unattended: number;
}

export interface CustomerGroupCount {
  status: CustomerGroup;
  count: number;
}

export interface CampaignCustomerSummary {
  total: number;
  unassigned: number;
  byStatus: CustomerStatusCount[];
  byLostReason: { status: LostReason; count: number }[];
  byAssignee: CustomerAssigneeSummary[];
  /** Customers with an assignee only. */
  byGroup: CustomerGroupCount[];
}

export interface CampaignCustomerList {
  page: PagedResult<CampaignCustomer>;
  summary: CampaignCustomerSummary;
}

export interface CampaignCustomerFilter {
  search?: string;
  status?: ContactStatus | '';
  group?: CustomerGroup | '';
  assigneeId?: string;
  departmentId?: string;
  lostReason?: LostReason | '';
  unassignedOnly?: boolean;
  page?: number;
  pageSize?: number;
}

export interface AllocateCustomersPayload {
  rule: AllocationRule;
  employeeIds: string[];
}

export interface AllocationCount {
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  count: number;
}

export interface AllocateCustomersResult {
  assignedCount: number;
  byEmployee: AllocationCount[];
}

export interface CustomerImportError {
  column: string;
  code: string;
  message: string;
}

export type CustomerImportAction = 'CREATE' | 'UPDATE' | 'INVALID';

export interface CustomerImportRow {
  rowNumber: number;
  action: CustomerImportAction;
  data: Record<string, string | null>;
  errors: CustomerImportError[];
  /** The row is still imported. */
  warnings?: CustomerImportError[] | null;
}

export interface CustomerImportPreview {
  fileName: string;
  summary: { totalRows: number; valid: number; invalid: number; create: number; update: number };
  rows: CustomerImportRow[];
}

export interface CustomerImportResult {
  created: number;
  updated: number;
  skipped: number;
}

/** Template and preview column headers (CampaignCustomerImportService). */
export const IMPORT_COLUMNS = {
  cif: 'Customer CIF',
  name: 'Tên khách hàng*',
  phone: 'Số điện thoại',
  note: 'Ghi chú',
} as const;

// ---- employee side ("My campaigns") ----

export interface MyCampaign {
  campaignId: string;
  campaignCode: string;
  campaignName: string;
  status: string;
  startDate: string;
  endDate: string;
  totalAssigned: number;
  handled: number;
  closed: number;
  byStatus: CustomerStatusCount[];
}

export interface MyCustomerFilter {
  search?: string;
  status?: ContactStatus | '';
  page?: number;
  pageSize?: number;
}

export interface UpdateContactPayload {
  status: ContactStatus;
  callAnswered: boolean | null;
  appointmentAt: string | null;
  metAt: string | null;
  transactionCodes: string[] | null;
  note: string | null;
  lostReason: LostReason | null;
  customerCif: string | null;
}
