import { PlanAggregation, PlanDirection } from './target-plan.models';

/** Changes of a sent year and the requests the branch manager answers (docs/api/TARGET_ALLOCATION_CONTRACT.md). */

/**
 * `MONTH`: numbers move between employees within a month. `RATIO`: the level an average or ratio KPI asks for, from the
 * running quarter on. `SECONDARY`: more secondary target for a quarter.
 */
export type TargetChangeKind = 'MONTH' | 'RATIO' | 'SECONDARY';

/** `EXPIRED`: nobody answered before the period ended or was locked. */
export type TargetChangeStatus = 'PENDING' | 'APPROVED' | 'REJECTED' | 'WITHDRAWN' | 'EXPIRED';

export type TargetChangeReason =
  | 'REASSIGN'
  | 'CUSTOMERS'
  | 'CORRECTION'
  | 'HANDOVER'
  | 'NEW_CUSTOMERS'
  | 'NEW_STAFF'
  | 'AHEAD'
  | 'OTHER';

/** A month (1-12) or quarter (1-4); `open` is false once it ended or was locked. */
export interface AdjustPeriod {
  readonly index: number;
  readonly code: string;
  readonly state: 'ENDED' | 'CURRENT' | 'UPCOMING';
  readonly open: boolean;
}

export interface AdjustPerson {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  /** False for an employee who has left or is about to: takes nothing more. */
  readonly active: boolean;
  /** 1-12 when hired within the year: takes targets from that month on. */
  readonly joinedMonth: number | null;
}

/**
 * Targets of an employee (null without the KPI) and actuals by month and quarter (null until the period starts);
 * `secondary` has the 4 quarters.
 */
export interface EmployeeNumbers {
  readonly employeeId: string;
  readonly year: number | null;
  readonly quarters: (number | null)[];
  readonly months: (number | null)[];
  readonly actuals: (number | null)[];
  readonly quarterActuals: (number | null)[];
  /** The year so far. */
  readonly yearActual: number | null;
  readonly secondary: number[];
}

/** A KPI with the department's own numbers; `waiting` has the periods (`M11`, `Q4`) with an unanswered request. */
export interface AdjustKpi {
  readonly kpiId: string;
  readonly code: string;
  readonly name: string;
  readonly unit: string;
  readonly groupName: string;
  readonly aggregationType: PlanAggregation;
  readonly direction: PlanDirection;
  readonly year: number | null;
  readonly quarters: (number | null)[];
  readonly waiting: string[];
  readonly people: EmployeeNumbers[];
}

/** `GET /target-assignments/employee-plan/adjustment`. */
export interface TargetAdjustment {
  readonly departmentId: string;
  readonly year: number;
  readonly months: AdjustPeriod[];
  readonly quarters: AdjustPeriod[];
  readonly employees: AdjustPerson[];
  readonly kpis: AdjustKpi[];
}

/** The number seen and the one wanted; refused (409) when it changed since. */
export interface TargetChangeCell {
  kpiId: string;
  employeeId: string;
  from: number;
  to: number;
}

/** `POST /target-assignments/employee-plan/changes`. */
export interface SaveTargetChanges {
  departmentId: string;
  year: number;
  kind: TargetChangeKind;
  period: string;
  reasonType: TargetChangeReason;
  reason: string;
  cells: TargetChangeCell[];
}

/** Codes of the KPIs in effect at once, and of those sent to the branch manager. */
export interface TargetChangesResult {
  readonly applied: string[];
  readonly requested: string[];
}

export interface TargetChangeLine {
  readonly employeeId: string;
  readonly employeeCode: string;
  readonly employeeName: string;
  readonly from: number;
  readonly to: number;
}

export interface TargetChangeRequest {
  readonly id: string;
  readonly departmentId: string;
  readonly departmentName: string;
  readonly year: number;
  readonly kind: TargetChangeKind;
  readonly period: string;
  readonly kpiId: string;
  readonly kpiCode: string;
  readonly kpiName: string;
  readonly unit: string;
  readonly direction: PlanDirection;
  readonly status: TargetChangeStatus;
  readonly reasonType: TargetChangeReason;
  readonly reason: string;
  readonly requestedBy: string | null;
  readonly requestedAt: string;
  readonly decidedBy: string | null;
  readonly decidedAt: string | null;
  readonly decisionNote: string | null;
  /** Everyone who held the KPI when the request was sent, changed or not. */
  readonly lines: TargetChangeLine[];
}

/** `GET /target-assignments/change-requests/{id}`: `adjustment` has the request's KPI only, as it stands now. */
export interface TargetChangeRequestDetail {
  readonly request: TargetChangeRequest;
  readonly adjustment: TargetAdjustment;
}
