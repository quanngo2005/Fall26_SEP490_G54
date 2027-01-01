/** Work API enums are PascalCase on the wire (docs/api/WORK_CONTRACT.md, section 6). */
export type WorkStatus =
  | 'NEW'
  | 'IN_PROGRESS'
  | 'HANDED_OVER'
  | 'SUBMITTED'
  | 'VERIFIED'
  | 'REJECTED'
  | 'OVERDUE'
  | 'DONE'
  | 'CANCELLED';

/** Work still needing action; mirrors `WorkStatusGroups.Open` in the backend. */
export const OPEN_WORK_STATUSES: readonly WorkStatus[] = [
  'NEW',
  'IN_PROGRESS',
  'HANDED_OVER',
  'SUBMITTED',
  'REJECTED',
  'OVERDUE',
];

/** Work verified or closed out; mirrors `WorkStatusGroups.Completed` in the backend. */
export const COMPLETED_WORK_STATUSES: readonly WorkStatus[] = ['DONE', 'VERIFIED'];

export type WorkPriority = 'Low' | 'Medium' | 'High' | 'Critical';

/** Where the KPI of a work stands, derived from its transaction codes (WORK_LIFECYCLE_CONTRACT §2). */
export type WorkKpiState =
  'NOT_APPLICABLE' | 'NEEDS_REVIEW' | 'CONFIRMED' | 'PARTIAL' | 'WAITING_CORE';

export interface WorkKpiStatus {
  status: WorkKpiState;
  matchedCount: number;
  totalCount: number;
  reason: string | null;
}

export type WorkOutcome =
  'SUCCESS' | 'REFUSED' | 'UNREACHABLE' | 'NOT_ELIGIBLE' | 'DISCONTINUED' | 'CREATED_BY_MISTAKE';

export type WorkTab = 'ACTION' | 'WAITING' | 'CLOSED' | 'SUBMITTED';
export type WorkColumn = 'NEW' | 'DOING' | 'REVIEW' | 'CLOSED';
export type WorkGroup = 'FIX' | 'LATE' | 'TODAY' | 'NEXT' | 'WON' | 'LOST';
export type WorkDue = 'LATE' | 'TODAY' | 'WEEK' | 'MONTH';
export type WorkSource = 'CAMPAIGN' | 'OTHER';

export interface WorkLatestSubmission {
  id: string;
  submissionNo: number;
  status: 'SUBMITTED' | 'UNDER_REVIEW' | 'APPROVED' | 'REJECTED' | 'WITHDRAWN';
  submittedAt: string;
  returnReason: string | null;
  reviewedBy: string | null;
}

/** Mirrors `WorkListItemDto` returned by `GET /works`. Dates are date-only (`YYYY-MM-DD`) unless noted. */
export interface WorkListItem {
  id: string;
  code: string;
  title: string;
  workTypeId: string | null;
  workTypeName: string | null;
  businessCampaignId: string | null;
  assigneeEmployeeId: string;
  assigneeEmployeeCode: string | null;
  assigneeEmployeeName: string | null;
  departmentId: string | null;
  departmentCode: string | null;
  departmentName: string | null;
  priority: WorkPriority;
  status: WorkStatus;
  plannedStartDate: string | null;
  plannedEndDate: string | null;
  /** ISO 8601 date-time with offset. */
  updatedAt: string;
  kpi?: WorkKpiStatus;
  /** The resubmit deadline while a returned result is open, otherwise `plannedEndDate`. */
  effectiveDeadline?: string | null;
  outcome?: WorkOutcome | null;
  completedAt?: string | null;
  canClose?: boolean;
  canReopen?: boolean;
  creationSource?: string | null;
  customerCif?: string | null;
  customerName?: string | null;
  customerPhone?: string | null;
  campaignCode?: string | null;
  campaignName?: string | null;
  isNewCustomer?: boolean;
  group?: WorkGroup;
  column?: WorkColumn;
  transactionCode?: string | null;
  /** A code the assignee can correct alone. */
  wrongCode?: { transactionCode: string; reason: string } | null;
  latestSubmission?: WorkLatestSubmission | null;
}

/** `GET /works/summary`: counts with the filters of the list except its tab, column and statuses. */
export interface WorkSummary {
  /** The business day on the server, `YYYY-MM-DD`. */
  today: string;
  openByAssignee: WorkLoad[];
  tabs: { action: number; waiting: number; closed: number; all: number };
  groups: Partial<Record<WorkGroup, number>>;
  columns: WorkColumnCount[];
  sources: { campaign: number; other: number };
  output: { submitted: number; waitingReview: number; confirmed: number };
}

export interface WorkLoad {
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  open: number;
  overdue: number;
  columnNew: number;
  columnDoing: number;
  columnReview: number;
}

export interface WorkColumnCount {
  column: WorkColumn;
  total: number;
  late: number;
  today: number;
  next: number;
  noDate: number;
}

/** Mirrors `WorkDetailDto` returned by `GET /works/{id}` and `PATCH /works/{id}/status`. */
export interface WorkDetail {
  id: string;
  code: string;
  title: string;
  description: string | null;
  workTypeId: string | null;
  workTypeName: string | null;
  businessCampaignId: string | null;
  businessCampaignName: string | null;
  assigneeEmployeeId: string;
  assigneeEmployeeName: string | null;
  assigneeEmployeeCode: string | null;
  priority: WorkPriority;
  status: WorkStatus;
  plannedStartDate: string | null;
  plannedEndDate: string | null;
  estimatedHours: number | null;
  updatedAt: string;
  /** The fields below arrive with the work detail screen (SCR-WRK-03); older responses do not have them. */
  customerName?: string | null;
  customerCif?: string | null;
  /** ISO 8601 date-time with offset. */
  assignedAt?: string | null;
  assignedByEmployeeId?: string | null;
  assignedByName?: string | null;
  assignedByPositionTitle?: string | null;
  checklistItems?: WorkChecklistItem[];
  /** Share of done checklist items, 0 to 100; null while the work has no checklist and is not done yet. */
  progressPercent?: number | null;
  relatedKpis?: WorkKpi[];
  /** The caller may change the deadline, priority and checklist (the assignee's manager). */
  canEditPlan?: boolean;
  /** The caller may tick checklist items (the assignee, while the work is open). */
  canUpdateChecklist?: boolean;
  kpi?: WorkKpiStatus;
  /** The resubmit deadline while a returned result is open, otherwise `plannedEndDate`. */
  effectiveDeadline?: string | null;
  outcome?: WorkOutcome | null;
  /** Kept on an open work that was reopened only for a note. */
  completedAt?: string | null;
  canClose?: boolean;
  canReopen?: boolean;
  creationSource?: string | null;
  exclusionConfirmedAt?: string | null;
  customerPhone?: string | null;
  businessCampaignCode?: string | null;
  closing?: { byName: string | null; at: string; reason: string | null } | null;
  /** The last day the Core files cover, `YYYY-MM-DD`; null when none was imported. */
  coreDataThrough?: string | null;
  transactions?: WorkDetailTransaction[] | null;
  /** Null when the caller may not read the risk events of the assignee. */
  riskEvents?: WorkRiskEvent[] | null;
}

export interface WorkDetailTransaction {
  id: string;
  transactionCode: string;
  status: 'IN_REVIEW' | 'MATCHED' | 'NOT_MATCHED';
  reason: string | null;
  /** The day in the Core file; null until the code matches. */
  transactionDate: string | null;
  amount: number | null;
  /** What Core recorded instead, for a code of another product. */
  coreWorkTypeName: string | null;
}

export interface WorkRiskEvent {
  id: string;
  code: string;
  eventType: string;
  description: string;
  severity: 'LOW' | 'MEDIUM' | 'HIGH' | 'CRITICAL';
  status: 'OPEN' | 'CONFIRMED' | 'RESOLVED';
  occurredAt: string;
  penaltyPoints: number | null;
}

/** `GET /works/{id}/service-history`: what the bank has done for the same customer, newest first. */
export interface ServiceHistory {
  customerCif: string | null;
  unavailableReason: string | null;
  items: ServiceHistoryItem[];
}

/** `workId` is null for a work the caller may not read. */
export interface ServiceHistoryItem {
  workTypeName: string | null;
  campaignName: string | null;
  handledBy: string | null;
  status: WorkStatus;
  outcome: WorkOutcome | null;
  completedAt: string | null;
  updatedAt: string;
  workId: string | null;
}

export interface WorkChecklistItem {
  id: string;
  title: string;
  isDone: boolean;
  sortOrder: number;
  /** ISO 8601 date-time with offset; null while the item is open. */
  doneAt: string | null;
}

export type WorkKpiCreditRole = 'PROCESSOR' | 'REFERRER';

export interface WorkKpi {
  code: string;
  name: string;
  creditRole: WorkKpiCreditRole;
}

/** One entry of the activity log (`GET /works/{id}/activities`), newest first. `actorName` is null for the system. */
export interface WorkActivity {
  id: string;
  action: string;
  message: string;
  actorEmployeeId: string | null;
  actorName: string | null;
  /** ISO 8601 date-time with offset. */
  createdAt: string;
}

/** A checklist line of `PUT /works/{id}/plan`: an existing item keeps its id, a new one has none. */
export interface WorkPlanChecklistItem {
  id?: string;
  title: string;
}

/** `PUT /works/{id}/plan` body. Done items must be listed unchanged; not-done items left out are removed. */
export interface UpdateWorkPlanRequest {
  /** `YYYY-MM-DD`. */
  plannedEndDate: string;
  /** Omit to keep the current priority. */
  priority?: WorkPriority;
  /** Omit to keep the checklist as it is. */
  checklist?: WorkPlanChecklistItem[];
  /** At most 1000 characters. */
  note?: string;
}

export interface WorkFilter {
  keyword?: string;
  /** Sent as a comma separated list; empty means every status. */
  status?: readonly WorkStatus[];
  assigneeEmployeeId?: string;
  departmentId?: string;
  includeChildDepartments?: boolean;
  workTypeId?: string;
  priority?: WorkPriority;
  /** Leaves out works late by more than the `dashboardOverdueMaxDays` system parameter. */
  hideLongOverdue?: boolean;
  campaignId?: string;
  includeCampaignCustomers?: boolean;
  /** Business days (`YYYY-MM-DD`), both included; open works always stay. */
  completedFrom?: string;
  completedTo?: string;
  tab?: WorkTab;
  column?: WorkColumn;
  due?: WorkDue;
  source?: WorkSource;
  newCustomers?: boolean;
  /** `AGREED` hides works of campaign customers who have not agreed; `SETTLED` hides only the open ones. */
  customerStage?: 'AGREED' | 'SETTLED';
  sort?: 'URGENCY';
  page?: number;
  /** Server limit is 100. */
  pageSize?: number;
}

/** Only these target statuses can be set through `PATCH /works/{id}/status`. */
export type WorkManualStatus = 'IN_PROGRESS' | 'DONE' | 'CANCELLED';

export interface WorkStatusChange {
  status: WorkManualStatus;
  /** How the work ended; the assignee must send it when closing or stopping. */
  outcome?: WorkOutcome;
  reasonCode?: WorkReopenReason;
  /** Required when cancelling; at most 500 characters. */
  reason?: string;
  /** Codes of this work that were typed by mistake; they are never matched with Core again. */
  mistakenTransactionIds?: string[];
}

export type WorkReopenReason = 'NOTE_ONLY' | 'CLOSED_BY_MISTAKE' | 'MORE_WORK';

/** `POST /works` body (`CreateWorkRequestDto`). Dates are `YYYY-MM-DD`. */
export interface CreateWorkRequest {
  title: string;
  workTypeId: string;
  assigneeEmployeeId: string;
  priority: WorkPriority;
  plannedEndDate: string;
  checklistItems?: string[];
  customerName?: string;
  customerCif?: string;
  customerPhone?: string;
  description?: string;
}
