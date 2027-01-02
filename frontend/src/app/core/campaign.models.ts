import { PagedResult } from './paged-result.model';

/** API values are UPPER_SNAKE strings (docs/api/CAMPAIGN_CONTRACT.md). */
export type CampaignStatus = 'PLANNED' | 'RUNNING' | 'PAUSED' | 'COMPLETED' | 'CANCELLED';
export type AllocationRule = 'ROUND_ROBIN' | 'LOAD_BALANCING' | 'EQUAL_SPLIT';

export const ALLOCATION_RULES: readonly AllocationRule[] = [
  'ROUND_ROBIN',
  'LOAD_BALANCING',
  'EQUAL_SPLIT',
];

export type UnitLevel = 'BRANCH' | 'DEPARTMENT' | 'TEAM';

export interface CampaignSummary {
  id: string;
  code: string;
  name: string;
  description: string | null;
  /** Date-only, YYYY-MM-DD. */
  startDate: string;
  endDate: string;
  status: CampaignStatus;
  businessObjectiveId: string;
  businessObjectiveCode: string;
  businessObjectiveName: string;
  participantsCount: number;
  workTypesCount: number;
  generatedWorksCount: number;
  completedWorksCount: number;
  updatedAt: string;
  /** Handled / all customers x 100, or completed / all works without customers (same as the detail metrics). */
  progressPercent: number;
  /** Share of the campaign days elapsed, 0..100. */
  timeElapsedPercent: number;
  /** progressPercent - timeElapsedPercent; negative = behind schedule. */
  paceGap: number;
  kpiCode: string | null;
  kpiName: string | null;
  targetUnit: string | null;
  targetValue: number | null;
  actualValue: number | null;
  customerTotal: number;
  customerHandled: number;
  customerClosed: number;
  /** Kinds of approval issues of a PLANNED campaign; 0 for any other status. */
  blockingIssueCount: number;
  warningIssueCount: number;
  /** The unit that owns the campaign; both null when it is not known. */
  ownerDepartmentName?: string | null;
  ownerDepartmentLevel?: UnitLevel | null;
}

export interface CampaignOverviewMetrics {
  totalCampaigns: number;
  runningCampaigns: number;
  plannedCampaigns: number;
  completedCampaigns: number;
  totalTasksGenerated: number;
  totalCompletedTasks: number;
  /** Campaigns of the filtered list (all pages) whose paceGap is below 0. */
  slowCampaignCount: number;
}

export interface CampaignListOverview {
  canCreate: boolean;
  canReview: boolean;
  /** Today by the server, YYYY-MM-DD. */
  businessDate?: string;
  /** Plans waiting for approval in the caller's scope, whatever the filters. */
  pendingApprovalCount?: number;
  workTypeOptions?: { id: string; name: string }[];
  /** Empty for a caller who only reads one department. */
  departmentOptions?: { id: string; name: string; level: UnitLevel }[];
  /** Counts follow every filter but the status. */
  metrics: CampaignOverviewMetrics;
  campaigns: PagedResult<CampaignSummary>;
}

export interface CampaignFilter {
  search?: string;
  status?: CampaignStatus | '';
  objectiveId?: string;
  workTypeId?: string;
  departmentId?: string;
  /** Campaigns that overlap the range, YYYY-MM-DD. */
  from?: string;
  to?: string;
  page?: number;
  pageSize?: number;
}

export interface CampaignObjective {
  id: string;
  code: string;
  name: string;
  description: string | null;
}

export interface CampaignWorkType {
  workTypeId: string;
  code: string;
  name: string;
  process: string | null;
  expectedResult: string | null;
  requiredEvidence: string | null;
  /** Unit of the work type's KPI (accounts, VND billion, ...); null when it has no current KPI. */
  targetUnit: string | null;
}

export interface CampaignParticipant {
  employeeId: string;
  employeeCode: string;
  fullName: string;
  jobPositionTitle: string | null;
  departmentName: string | null;
  assignedTasksCount: number;
  completedTasksCount: number;
}

export interface CampaignMetrics {
  totalWorksCount: number;
  completedWorksCount: number;
  inExecutionWorksCount: number;
  pendingWorksCount: number;
  progressPercent: number;
  customerTotal: number;
  customerUnassigned: number;
  customerClosed: number;
  /** Customers actually reached; a missed call does not count. */
  customerHandled: number;
  /** Closed customers whose result was verified. */
  customerVerified: number;
  customerLost: number;
  timeElapsedPercent: number;
  /** Days left after the business date; negative once the end date has passed. */
  daysLeft: number;
  /** Customers with an assignee; the denominator of every rate (§5.10). */
  customerAssigned: number;
  /** Customers talked to at least once. */
  customerReached: number;
  /** Agreed customers whose codes are sent and none is matched yet. */
  customerWaitingCore: number;
}

/** One department of the assignees, compared on the overview. */
export interface CampaignDepartment {
  departmentId: string;
  departmentName: string;
  assigned: number;
  reached: number;
  closed: number;
  confirmed: number;
  actualValue: number | null;
}

/** Weeks since the start day; every count but `contacts` adds up (§3.6). */
export interface CampaignWeeklyProgress {
  customerTotal: number;
  customersWithoutHistory: number;
  customerAssigned: number;
  weeks: {
    from: string;
    to: string;
    contacts: number;
    handled: number;
    agreed: number;
    timeElapsedPercent: number;
    reached: number;
  }[];
}

export type CampaignIssueCode =
  | 'KPI_MISSING'
  | 'TARGET_MISSING'
  | 'NO_ACTIVE_PARTICIPANT'
  | 'POSITION_MISMATCH'
  | 'PARTICIPANT_NO_KPI_TARGET';

/** One thing a plan needs before approval; the employee fields are null for an issue of the whole plan. */
export interface CampaignApprovalIssue {
  code: CampaignIssueCode;
  isBlocking: boolean;
  employeeId: string | null;
  employeeName: string | null;
  jobPositionTitle: string | null;
}

export interface CampaignDetail {
  id: string;
  code: string;
  name: string;
  description: string | null;
  startDate: string;
  endDate: string;
  status: CampaignStatus;
  businessObjective: CampaignObjective;
  workTypes: CampaignWorkType[];
  participants: CampaignParticipant[];
  metrics: CampaignMetrics;
  canGenerateBatchWork: boolean;
  canApprove: boolean;
  updatedAt: string;
  kpiName: string | null;
  targetUnit: string | null;
  targetValue: number | null;
  actualValue: number | null;
  /** Empty unless the campaign is PLANNED. */
  approvalIssues: CampaignApprovalIssue[];
  ownerDepartmentName: string | null;
  ownerDepartmentLevel: UnitLevel | null;
  /** Who sent the plan; null for older campaigns. */
  createdByName: string | null;
  /** The caller may edit, import, allocate, complete or cancel it. */
  canManage: boolean;
  /** When it was completed or cancelled, and the reason typed; null before. */
  endedAt: string | null;
  endReason: string | null;
  /** Null for a department manager, who never compares departments. */
  byDepartment: CampaignDepartment[] | null;
}

export interface CreateCampaignPayload {
  businessObjectiveId: string;
  name: string;
  description: string | null;
  startDate: string;
  endDate: string;
  workTypeIds: string[];
  participantEmployeeIds: string[];
  /** In the KPI's unit (money in VND); null for none. */
  targetValue: number | null;
}

/** The code and the objective never change after creation; a null target keeps the stored one. */
export type UpdateCampaignPayload = Omit<CreateCampaignPayload, 'businessObjectiveId'>;

export type CampaignDecision = 'APPROVE' | 'REJECT';

export interface CampaignDecisionPayload {
  decision: CampaignDecision;
  note: string | null;
}

export interface CampaignDecisionResult {
  campaignId: string;
  status: CampaignStatus;
  decidedAt: string;
  message: string;
}

export interface BatchWorkPayload {
  workTypeId: string;
  leadPoolSource: string;
  allocationRule: AllocationRule;
  totalLeadsCount: number;
  plannedEndDate: string | null;
  targetEmployeeIds: string[];
  /** Total expected result of the generated works, in the work type's KPI unit; null for none. */
  targetValue: number | null;
}

export interface BatchWorkResult {
  campaignId: string;
  campaignCode: string;
  totalGenerated: number;
  participantCount: number;
  message: string;
}
