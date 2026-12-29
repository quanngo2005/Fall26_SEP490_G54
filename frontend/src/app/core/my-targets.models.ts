/**
 * DTOs for the employee "my-targets" API (Target Allocation v3, BR-36).
 * Contract: docs/api/TARGET_ALLOCATION_CONTRACT.md § "Employee side: my-targets".
 */
import { PlanAggregation } from './target-plan.models';
import { SalesKpiStatus, SalesStatusReason } from './sales-dashboard.models';

export type AckStatus = 'PENDING' | 'CONFIRMED' | 'RECONFIRM';

export interface MyTargetKpi {
  readonly kpiId: string;
  readonly kpiCode: string;
  readonly kpiName: string;
  readonly unit: string;
  readonly aggregationType: PlanAggregation;
  readonly year: number;
  /** Null for a quarter without a target: before a KPI starts, or before the employee came. */
  readonly q1: number | null;
  readonly q2: number | null;
  readonly q3: number | null;
  readonly q4: number | null;
  readonly previousYearTarget: number | null;
  readonly previousYearActual: number | null;
  /** Last year's results of quarters 1-4. */
  readonly previousYearQuarters: readonly (number | null)[];
  readonly changed: boolean;
  readonly changedOldValue: number | null;
  readonly changedNewValue: number | null;
  readonly hasFeedback: boolean;
  /** The manager replied to the latest feedback. */
  readonly feedbackAnswered: boolean;
  /** What the manager gave on top of the numbers above. */
  readonly secondary: MyTargetSecondary | null;
}

export interface MyTargetSecondary {
  readonly year: number;
  /** Quarters 1-4, 0 without one. */
  readonly quarters: readonly number[];
}

export interface MyTargetYear {
  readonly year: number;
  readonly employeeId: string;
  readonly employeeName: string;
  readonly departmentId: string;
  readonly departmentName: string;
  readonly ackStatus: AckStatus;
  readonly confirmedAt: string | null;
  readonly kpis: readonly MyTargetKpi[];
}

export interface MyTargetConfirmResult {
  readonly year: number;
  readonly ackStatus: AckStatus;
  readonly confirmedAt: string;
}

export interface MyTargetFeedbackRequest {
  readonly kpiId: string;
  readonly reason: string;
  readonly proposedYear?: number | null;
  readonly proposedQ1?: number | null;
  readonly proposedQ2?: number | null;
  readonly proposedQ3?: number | null;
  readonly proposedQ4?: number | null;
}

/** A feedback with the numbers in effect now, the ones proposed (null where nothing is proposed) and the reply. */
export interface MyTargetFeedback {
  readonly id: string;
  readonly year: number;
  readonly kpiId: string;
  readonly kpiCode: string;
  readonly kpiName: string;
  readonly unit: string;
  readonly aggregationType: PlanAggregation;
  readonly employeeId: string;
  readonly employeeCode: string;
  readonly employeeName: string;
  readonly reason: string | null;
  readonly currentYear: number | null;
  readonly currentQuarters: readonly (number | null)[];
  readonly proposedYear: number | null;
  readonly proposedQuarters: readonly (number | null)[];
  readonly reply: string | null;
  readonly repliedByName: string | null;
  readonly repliedAt: string | null;
  readonly createdAt: string;
}

/** A change of a target: `period` is `YEAR`, `Q1`-`Q4` or `M1`-`M12`, with a `*` for a secondary target. */
export interface MyTargetChange {
  readonly id: string;
  readonly occurredAt: string;
  readonly action: string;
  readonly period: string;
  readonly oldValue: number | null;
  readonly newValue: number | null;
}

export type ProgressPeriod = 'YEAR' | 'Q1' | 'Q2' | 'Q3' | 'Q4';

/** The same statuses, set by the same API rules, as the sales dashboard. */
export type PaceStatus = SalesKpiStatus;

export interface MyTargetKpiProgress {
  readonly target: number;
  /** Latest total; null without data. */
  readonly achieved: number | null;
  readonly inReviewCount: number;
  readonly achievedPercent: number | null;
  /** Pace fields stop at the last closed working day. */
  readonly expectedPacePercent: number | null;
  readonly adherenceRate: number | null;
  readonly paceStatus: PaceStatus;
  readonly statusReason: SalesStatusReason | null;
  readonly sourceCompleteThrough: string | null;
}

export interface MyTargetProgressKpi {
  readonly kpiId: string;
  readonly kpiCode: string;
  readonly kpiName: string;
  readonly unit: string;
  readonly progress: MyTargetKpiProgress;
}

export interface MyTargetProgress {
  readonly year: number;
  readonly period: string;
  readonly kpis: readonly MyTargetProgressKpi[];
}
