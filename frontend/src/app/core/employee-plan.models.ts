/**
 * DM employee plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan"): year numbers and quarters per employee,
 * saved as flexible drafts; publishing and post-publish adjustments use the Phase 3 / mid-term adjustment routes.
 */
import { PlanAggregation, PlanDirection, PlanHistory, PlanValue } from './target-plan.models';

export type EmployeePlanStatus = 'NONE' | 'DRAFT' | 'SENT';
export type DepartmentTierStatus = 'NONE' | 'DRAFT' | 'ACTIVE' | 'CLOSED';
export type EmployeeAckStatus = 'PENDING' | 'CONFIRMED' | 'RECONFIRM';
export type EmployeePlanSource = 'USER' | 'SUGGESTED';

/** One year of the department in `GET /target-assignments/employee-plans`. */
export interface EmployeePlanSummary {
  readonly year: number;
  readonly departmentStatus: DepartmentTierStatus;
  readonly status: EmployeePlanStatus;
  readonly anchorDeptYearId: string | null;
  readonly kpiCount: number;
  readonly yearDone: number;
  readonly quarterDone: number;
  readonly versionCount: number;
  readonly departmentChanged: boolean;
  readonly updatedAt: string | null;
}

export interface EmployeePlanEmployee {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly jobPositionName: string | null;
  readonly ackStatus: EmployeeAckStatus | null;
}

export interface EmployeePlanCell {
  readonly employeeId: string;
  readonly year: PlanValue;
  readonly quarters: PlanValue[];
  readonly history: PlanHistory[];
}

export interface EmployeePlanDepartment {
  readonly year: number;
  readonly quarters: number[];
  /** The BM's number before a mid-term change of the department year, with the time of the change. */
  readonly previousValue: number | null;
  readonly changedAt: string | null;
}

export interface EmployeePlanKpi {
  readonly kpiId: string;
  readonly code: string;
  readonly name: string;
  readonly unit: string;
  readonly aggregationType: PlanAggregation;
  readonly direction: PlanDirection;
  readonly groupCode: string;
  readonly groupName: string;
  readonly deptYearId: string;
  readonly departmentStatus: DepartmentTierStatus;
  /** Employee rows of the KPI: none yet, draft, or published. */
  readonly status: 'NONE' | 'DRAFT' | 'ACTIVE';
  readonly department: EmployeePlanDepartment;
  readonly history: PlanHistory[];
  readonly employees: EmployeePlanCell[];
}

export interface EmployeePlan {
  readonly departmentId: string;
  readonly departmentCode: string;
  readonly departmentName: string;
  readonly year: number;
  readonly departmentStatus: DepartmentTierStatus;
  readonly status: EmployeePlanStatus;
  readonly anchorDeptYearId: string | null;
  readonly historyYears: number[];
  readonly employees: EmployeePlanEmployee[];
  readonly kpis: EmployeePlanKpi[];
}

/** One employee year number; `value: null` deletes the year and its quarters. */
export interface EmployeePlanCellInput {
  kpiId: string;
  employeeId: string;
  value: number | null;
  source: EmployeePlanSource | null;
}

export interface EmployeePlanQuarterInput {
  kpiId: string;
  employeeId: string;
  quarters: (number | null)[];
  sources: (EmployeePlanSource | null)[] | null;
}

export interface EmployeePlanDraftItem {
  readonly id: string;
  readonly name: string;
  readonly updatedAt: string;
  readonly updatedByName: string | null;
}

export interface EmployeePlanDraft extends EmployeePlanDraftItem {
  readonly departmentId: string;
  readonly year: number;
  /** JSON of an `EmployeePlanSnapshot`. */
  readonly payload: string;
}

/** What a saved version keeps: every employee year and quarter row with its source. */
export interface EmployeePlanSnapshot {
  version: 1;
  cells: EmployeePlanCellInput[];
  quarters: EmployeePlanQuarterInput[];
}

/** One employee of `PUT /{deptYearId}/employee-allocation/adjust` (the full set already assigned). */
export interface EmployeeAdjustRow {
  employeeId: string;
  year: number;
  q1: number;
  q2: number;
  q3: number;
  q4: number;
}

// ---------------------------------------------------------------- period detail and mid-year reallocation

export type EmployeePeriodState = 'ENDED' | 'CURRENT' | 'UPCOMING';

/** A year (`YEAR`), quarter (`Q1`..`Q4`) or month (`M1`..`M12`). */
export interface EmployeePeriodInfo {
  readonly code: string;
  readonly name: string;
  readonly startDate: string;
  readonly endDate: string;
  readonly state: EmployeePeriodState;
}

export interface EmployeePeriodPoint {
  readonly label: string;
  readonly target: number | null;
  readonly actual: number | null;
}

export interface EmployeePeriodCell {
  readonly employeeId: string;
  readonly target: number | null;
  readonly actual: number | null;
  readonly expected: number | null;
  /** A month without its own row: its quarter split evenly. */
  readonly derived: boolean;
  readonly series: EmployeePeriodPoint[];
}

export interface EmployeePeriodKpi {
  readonly kpiId: string;
  readonly code: string;
  readonly name: string;
  readonly unit: string;
  readonly aggregationType: PlanAggregation;
  readonly direction: PlanDirection;
  readonly groupName: string;
  readonly editable: boolean;
  readonly target: number | null;
  readonly actual: number | null;
  readonly expected: number | null;
  readonly departmentTarget: number | null;
  readonly children: EmployeePeriodPoint[];
  readonly series: EmployeePeriodPoint[];
  readonly employees: EmployeePeriodCell[];
}

export interface EmployeePeriodEmployee {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly jobPositionName: string | null;
  readonly teamName: string | null;
}

/** `GET /target-assignments/employee-plan/period`. */
export interface EmployeePeriod {
  readonly departmentId: string;
  readonly departmentName: string;
  readonly year: number;
  readonly today: string;
  readonly period: EmployeePeriodInfo;
  readonly children: EmployeePeriodInfo[];
  readonly editable: boolean;
  readonly lockedReason: string | null;
  readonly employees: EmployeePeriodEmployee[];
  readonly kpis: EmployeePeriodKpi[];
}

export interface EmployeePeriodCellInput {
  kpiId: string;
  employeeId: string;
  value: number;
}
