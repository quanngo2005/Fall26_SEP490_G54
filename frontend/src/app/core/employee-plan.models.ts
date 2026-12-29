/**
 * DM employee plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan"): year numbers and quarters per employee,
 * saved as flexible drafts; publishing and post-publish adjustments use the Phase 3 / mid-term adjustment routes.
 */
import { SalesKpiStatus, SalesStatusReason } from './sales-dashboard.models';
import { EmployeeNumbers } from './target-change.models';
import {
  PlanAggregation,
  PlanDirection,
  PlanHistory,
  PlanValue,
  VersionDocument,
  VersionReason,
} from './target-plan.models';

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
  /** A BM version waiting for this department to re-split and confirm. */
  readonly revision?: EmployeePlanRevisionSummary | null;
}

export type EmployeeRevisionStatus = 'WAITING' | 'CONFIRMED' | 'APPLIED';

export interface EmployeePlanRevisionSummary {
  readonly versionId: string;
  readonly number: number;
  readonly name: string;
  readonly reasonType: VersionReason | null;
  readonly reason: string | null;
  readonly status: EmployeeRevisionStatus;
}

/** A changed number of the department in the BM version. */
export interface EmployeeRevisionChange {
  readonly kpiId: string;
  readonly kpiCode: string;
  readonly unit: string;
  readonly periodCode: string;
  readonly oldValue: number;
  readonly newValue: number;
  /** Nothing is in effect: `oldValue` is 0. */
  readonly isNew?: boolean;
  readonly kpiName: string;
  readonly groupName: string;
}

export interface EmployeeRevisionQuarter {
  readonly periodId: string;
  readonly code: string;
  readonly index: number;
  readonly oldValue: number;
  readonly newValue: number;
}

/** Every list is in the order of the KPI's quarters. */
export interface EmployeeRevisionEmployee {
  readonly employeeId: string;
  readonly code: string;
  readonly name: string;
  readonly year: number;
  /** The year an average or ratio gets with the version; the one of a split KPI follows from the numbers given. */
  readonly newYear: number;
  readonly current: number[];
  /** Null for an average or ratio without a result yet. */
  readonly achieved: (number | null)[];
  readonly suggested: number[];
  readonly confirmed: number[] | null;
}

export interface EmployeeRevisionKpi {
  readonly kpiId: string;
  readonly code: string;
  readonly name: string;
  readonly unit: string;
  /** Employees add up to the department for `SUM` and `BALANCE`; for the others nobody has it easier than it. */
  readonly aggregationType: PlanAggregation;
  readonly direction: PlanDirection;
  /** The year of the department. */
  readonly oldYear: number;
  readonly newYear: number;
  readonly quarters: EmployeeRevisionQuarter[];
  readonly employees: EmployeeRevisionEmployee[];
  /** The department gets the KPI with this version: the numbers in effect are 0. */
  readonly isNew?: boolean;
  readonly groupName: string;
}

/** `GET employee-plan/revision`: the BM version waiting for the department. */
export interface EmployeeRevision {
  readonly versionId: string;
  readonly number: number;
  readonly name: string;
  readonly reasonType: VersionReason | null;
  readonly reason: string | null;
  readonly document: VersionDocument | null;
  readonly status: EmployeeRevisionStatus;
  readonly confirmedAt: string | null;
  readonly departmentCount: number;
  readonly confirmedCount: number;
  readonly changes: EmployeeRevisionChange[];
  readonly kpis: EmployeeRevisionKpi[];
}

export interface EmployeeRevisionRowInput {
  readonly kpiId: string;
  readonly employeeId: string;
  readonly values: number[];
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
  /** The DM stretch target on top of the primary one (SUM KPIs); null when none. */
  readonly secondary?: EmployeePlanSecondary | null;
  /** False for someone who left or no longer works on the KPI: their numbers stay as they are. */
  readonly responsible: boolean;
}

/** A secondary (stretch) target: the year and its 4 quarters. */
export interface EmployeePlanSecondary {
  readonly year: number;
  readonly quarters: (number | null)[];
}

/** `PUT employee-plan/secondary`: a null year removes it; quarters split like the primary ones when omitted. */
export interface EmployeePlanSecondaryInput {
  readonly kpiId: string;
  readonly employeeId: string;
  readonly year: number | null;
  readonly quarters: number[] | null;
}

export interface EmployeePlanDepartment {
  readonly year: number;
  readonly quarters: (number | null)[];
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

/** The shared KPI status; `closedActual` and `expected` are both taken at the closed cutoff. */
export interface EmployeePeriodResult {
  readonly status: SalesKpiStatus;
  readonly statusReason: SalesStatusReason | null;
  readonly closedActual: number | null;
  readonly expected: number | null;
}

export interface EmployeePeriodCell extends EmployeePeriodResult {
  readonly employeeId: string;
  readonly target: number | null;
  readonly actual: number | null;
  /** A month without its own row: its quarter split evenly. */
  readonly derived: boolean;
  readonly series: EmployeePeriodPoint[];
}

export interface EmployeePeriodKpi extends EmployeePeriodResult {
  readonly kpiId: string;
  readonly code: string;
  readonly name: string;
  readonly unit: string;
  readonly aggregationType: PlanAggregation;
  readonly direction: PlanDirection;
  readonly groupName: string;
  readonly target: number | null;
  readonly actual: number | null;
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
  /** Working days of the period that are over, out of all of them; today is never closed. */
  readonly closedDays: number;
  readonly workingDays: number;
  readonly closedThrough: string | null;
  readonly period: EmployeePeriodInfo;
  readonly children: EmployeePeriodInfo[];
  readonly editable: boolean;
  readonly lockedReason: string | null;
  readonly employees: EmployeePeriodEmployee[];
  readonly kpis: EmployeePeriodKpi[];
}

/** A month of the transfer (1-12); `state` is CURRENT or UPCOMING. */
export interface EmployeeTransferMonth {
  readonly index: number;
  readonly code: string;
  readonly state: string;
}

export interface EmployeeTransferQuarter {
  readonly index: number;
  readonly code: string;
}

/** Why targets move: it decides what the running month keeps. */
export type EmployeeTransferReason = 'LEAVING' | 'DEPARTMENT_CHANGE' | 'REASSIGN';

export interface EmployeeTransferPerson {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  /** False for an employee who has left, is about to or works in another department by now (never a receiver). */
  readonly active: boolean;
  /** Holds targets of the year: only those can hand over. */
  readonly holds: boolean;
  /** 1-12 when hired within the year: receives from that month on. */
  readonly joinedMonth: number | null;
  /** The reasons HR's record allows, the usual one first. */
  readonly reasons: EmployeeTransferReason[];
  /** The department HR moves them to, and from which day (`yyyy-MM-dd`); null when they stay. */
  readonly movesTo?: string | null;
  readonly movesOn?: string | null;
}

/** A colleague who can take the KPI, with the targets in effect (per month, or per quarter for secondary). */
export interface EmployeeTransferReceiver {
  readonly employeeId: string;
  readonly current: number[];
}

/** A KPI the leaver holds; every list follows the transfer's months (secondary: quarters). */
export interface EmployeeTransferKpi {
  readonly kpiId: string;
  readonly code: string;
  readonly name: string;
  readonly unit: string;
  readonly groupName: string;
  readonly aggregationType: PlanAggregation;
  readonly direction: PlanDirection;
  readonly current: number[];
  readonly achieved: number[];
  readonly keeps: number[];
  readonly transfer: number[];
  readonly receivers: EmployeeTransferReceiver[];
  readonly secondary: number[] | null;
  /** What leaves `secondary`: a quarter that has started keeps what it brought over the primary target. */
  readonly secondaryMoves: number[] | null;
  readonly secondaryReceivers: EmployeeTransferReceiver[];
  /** Everyone with the KPI in the department, and the receivers. */
  readonly people: EmployeeNumbers[];
}

/** `GET /target-assignments/employee-plan/transfer`. */
export interface EmployeeTransfer {
  readonly departmentId: string;
  readonly year: number;
  readonly fromMonth: number;
  readonly employees: EmployeeTransferPerson[];
  readonly fromEmployeeId: string | null;
  /** The reason in effect: the one asked for when the employee allows it. */
  readonly reasonType: EmployeeTransferReason;
  readonly openMonths: EmployeeTransferMonth[];
  readonly months: EmployeeTransferMonth[];
  readonly quarters: EmployeeTransferQuarter[];
  readonly kpis: EmployeeTransferKpi[];
}

export interface EmployeeTransferValuesInput {
  employeeId: string;
  values: number[];
}

export interface EmployeeTransferKpiInput {
  kpiId: string;
  /** What moves: typed for REASSIGN, else as previewed; refused (409) when it no longer fits the numbers. */
  moves: number[];
  receivers: EmployeeTransferValuesInput[];
  secondary: EmployeeTransferValuesInput[] | null;
}

export type EmployeeTransferSecondaryMode = 'MOVE' | 'DROP';

/** `PUT /target-assignments/employee-plan/transfer`. */
export interface SaveEmployeeTransferRequest {
  departmentId: string;
  year: number;
  fromEmployeeId: string;
  fromMonth: number;
  reasonType: EmployeeTransferReason;
  reason: string;
  secondaryMode: EmployeeTransferSecondaryMode | null;
  kpis: EmployeeTransferKpiInput[];
}

/** A changed number of a saved transfer; `period` is `M1`..`M12`, or `Q1*`..`Q4*` for a secondary target. */
export interface EmployeeTransferHistoryCell {
  readonly kpiCode: string;
  readonly kpiName: string;
  readonly unit: string;
  readonly employeeId: string;
  readonly employeeCode: string;
  readonly employeeName: string;
  readonly period: string;
  readonly from: number;
  readonly to: number;
}

/** `GET /target-assignments/employee-plan/transfers`: one saved transfer. */
export interface EmployeeTransferHistory {
  readonly at: string;
  readonly by: string | null;
  readonly fromEmployeeId: string;
  /** Null for a transfer saved before reasons had a type. */
  readonly reasonType: EmployeeTransferReason | null;
  readonly reason: string;
  readonly cells: EmployeeTransferHistoryCell[];
}
