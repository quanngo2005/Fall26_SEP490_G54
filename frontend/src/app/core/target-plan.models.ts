/** Year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan"): numbers are VND / catalogue units, null = empty. */

export type PlanValueSource = 'USER' | 'SUGGESTED' | 'IMPORTED';
export type PlanAggregation = 'SUM' | 'AVG' | 'RATIO' | 'BALANCE' | 'NO_AGGREGATION';
export type PlanDirection = 'HIGHER_BETTER' | 'LOWER_BETTER' | 'ON_TARGET';

export interface PlanValue {
  value: number | null;
  source: PlanValueSource | null;
}

export interface PlanHistory {
  year: number;
  target: number | null;
  actual: number | null;
  actualQuarters: (number | null)[];
  targetQuarters: (number | null)[];
  /** 12 items, empty where only quarters are loaded. */
  actualMonths?: (number | null)[];
  targetMonths?: (number | null)[];
}

/** A period of the plan year: the year (index 1), a quarter (1-4) or a month (1-12). */
export interface PlanPeriod {
  id: string;
  code: string;
  type: 'YEAR' | 'QUARTER' | 'MONTH';
  index: number;
  startDate: string;
  endDate: string;
  status: 'OPEN' | 'IN_REVIEW' | 'LOCKED' | 'CLOSED';
  state: 'ENDED' | 'CURRENT' | 'UPCOMING';
  locked: boolean;
}

/** What a version changes: the branch number, the share of the departments, or the share of the periods. */
export type VersionKind = 'BRANCH' | 'DEPARTMENTS' | 'PERIODS';
export type VersionReason = 'DOCUMENT' | 'STAFFING' | 'MARKET' | 'CORRECTION' | 'OTHER';

/** The issued document behind a version; every part is optional. */
export interface VersionDocument {
  number: string | null;
  /** `yyyy-MM-dd`. */
  date: string | null;
  fileName: string | null;
  /** Bytes. */
  fileSize: number | null;
}

/** A published version of the year plan. */
export interface PlanVersion {
  id: string;
  number: number;
  name: string;
  status: 'DRAFT' | 'PENDING_DM' | 'APPLIED' | 'SUPERSEDED';
  reasonType: VersionReason | null;
  reason: string | null;
  appliedAt: string | null;
  appliedByName: string | null;
}

export interface PlanDepartmentCell {
  departmentId: string;
  eligible: boolean;
  headcount: number;
  /** Null while the department does not have the KPI. */
  deptYearId: string | null;
  year: PlanValue;
  quarters: PlanValue[];
  history: PlanHistory[];
  /** 12 month targets. */
  months?: PlanValue[];
  /** This year's targets and actuals. */
  progress?: PlanHistory | null;
}

export interface PlanKpi {
  kpiId: string;
  code: string;
  name: string;
  unit: string;
  aggregationType: PlanAggregation;
  direction: PlanDirection;
  groupCode: string;
  groupName: string;
  branchYearId: string;
  status: 'DRAFT' | 'ACTIVE';
  year: PlanValue;
  quarters: PlanValue[];
  history: PlanHistory[];
  departments: PlanDepartmentCell[];
  months?: PlanValue[];
  progress?: PlanHistory | null;
}

/** What a DM gave an employee on top of the target; never part of the BM's number. */
export interface PlanSecondary {
  year: number;
  quarters: number[];
}

/** One employee's share of a SUM KPI of a published year (`GET /target-assignments/year-plan/employees`). */
export interface PlanEmployee {
  kpiId: string;
  departmentId: string;
  employeeId: string;
  employeeName: string;
  /** Null for an employee with results but no target. */
  target: number | null;
  targetQuarters: (number | null)[];
  targetMonths: (number | null)[];
  actualMonths: (number | null)[];
  secondary: PlanSecondary | null;
}

export interface PlanDepartment {
  id: string;
  code: string;
  name: string;
}

export interface PlanCatalogKpi {
  kpiId: string;
  code: string;
  name: string;
  unit: string;
  aggregationType: PlanAggregation;
  groupName: string;
  hadPreviousYearTarget: boolean;
}

export interface YearPlan {
  branchId: string;
  branchCode: string;
  year: number;
  hasYearPeriod: boolean;
  status: 'NONE' | 'DRAFT' | 'ACTIVE';
  historyYears: number[];
  departments: PlanDepartment[];
  kpis: PlanKpi[];
  catalog: PlanCatalogKpi[];
  periods?: PlanPeriod[];
  versions?: PlanVersion[];
}

export interface PlanCellInput {
  kpiId: string;
  departmentId: string | null;
  value: number | null;
  source: PlanValueSource | null;
}

/** The 3 months of one quarter (1-4) of a SUM KPI; the branch when `departmentId` is null. */
export interface PlanMonthInput {
  kpiId: string;
  departmentId: string | null;
  quarter: number;
  months: (number | null)[];
}

export interface PlanQuarterInput {
  kpiId: string;
  departmentId: string | null;
  quarters: (number | null)[];
  sources: (PlanValueSource | null)[] | null;
}

/** One saved version of a year plan in the list (`GET year-plan/drafts`). */
export interface TargetPlanDraftItem {
  id: string;
  name: string;
  updatedAt: string;
  updatedByName: string | null;
}

/** One year of the branch on the plan list (`GET /target-assignments/year-plans`). */
export interface YearPlanSummary {
  year: number;
  status: 'DRAFT' | 'ACTIVE' | 'CLOSED';
  kpiCount: number;
  /** KPIs whose branch year number is set. */
  yearDone: number;
  /** KPIs whose four branch quarters are set. */
  quarterDone: number;
  versionCount: number;
  updatedAt: string | null;
  /** Published versions, newest first. */
  versions?: PlanVersion[];
}

export interface PlanCompletionGroup {
  name: string;
  kpiCount: number;
  /** Mean of its KPIs with a result, each capped at 100; null when none has one. */
  percent: number | null;
  /** The KPI furthest from its target; null once every one is met. */
  lowest: { code: string; name: string; percent: number } | null;
}

/** How far a published year is met (`GET /target-assignments/plan-completion`). */
export interface PlanCompletion {
  year: number;
  /** 1-4, or null for the whole year. */
  quarter: number | null;
  /** Months of the year that have started, 0-12. */
  startedMonths: number;
  kpiCount: number;
  met: number;
  /** From 90% of the target. */
  near: number;
  low: number;
  noData: number;
  groups: PlanCompletionGroup[];
  /**
   * Running total in percent of the period: one item per started month; the plan has the 4 quarter ends of a year or
   * the 3 months of a quarter (empty when it is not split that far).
   */
  trend: { kpiCount: number; actual: number[]; plan: number[] };
}

/** One saved version with its plan document (`payload` is a JSON object as text). */
export interface TargetPlanDraft extends TargetPlanDraftItem {
  branchId: string;
  year: number;
  payload: string;
}

/**
 * The plan as a saved version: KPIs, and every year and quarter number (branch and departments). Restoring a version
 * compares it with the plan on screen and sends only the differences.
 */
export interface PlanSnapshot {
  version: 1;
  kpiIds: string[];
  cells: PlanCellInput[];
  quarters: PlanQuarterInput[];
  /** The departments of each KPI, with or without a number. */
  departments: PlanDepartmentKpi[];
}

/** A KPI given to a department. */
export interface PlanDepartmentKpi {
  kpiId: string;
  departmentId: string;
}

/** A number of a version: `applied` is the value in effect; `editable` false for a closed period. */
export interface VersionValue {
  value: number | null;
  applied: number | null;
  editable: boolean;
}

/** The branch (`departmentId` null) or a department: year, 4 quarters, 12 months. */
export interface VersionRow {
  departmentId: string | null;
  year: VersionValue;
  quarters: VersionValue[];
  months: VersionValue[];
}

export interface VersionKpi {
  kpiId: string;
  code: string;
  name: string;
  unit: string;
  aggregationType: PlanAggregation;
  branch: VersionRow;
  departments: VersionRow[];
}

export interface VersionDepartment {
  departmentId: string;
  name: string;
  changed: boolean;
  hasEmployeeTargets: boolean;
  status: 'UNCHANGED' | 'WAITING_DM' | 'CONFIRMED';
}

/** A version of a published plan (`/target-assignments/year-plan/versions/{id}`). */
export interface PlanVersionDetail {
  id: string;
  number: number;
  name: string;
  status: PlanVersion['status'];
  /** Null while no number differs from the plan in effect. */
  kind: VersionKind | null;
  /** The reasons this kind of change allows. */
  reasons: VersionReason[];
  reasonType: VersionReason | null;
  reason: string | null;
  document: VersionDocument | null;
  branchId: string;
  year: number;
  branchYearId: string | null;
  periods: PlanPeriod[];
  kpis: VersionKpi[];
  departments: VersionDepartment[];
}

export interface VersionCellInput {
  kpiId: string;
  departmentId: string | null;
  periodType: 'YEAR' | 'QUARTER' | 'MONTH';
  index: number;
  /** Null empties a quarter, or the year, of whoever gets the KPI with the version. */
  value: number | null;
}

/** `PUT year-plan/versions/{id}/kpis`: a KPI of the branch (`departmentId` null) or of one department. */
export interface VersionKpiInput {
  kpiId: string;
  departmentId: string | null;
}

/** `POST year-plan/versions/{id}/apply`. */
export interface ApplyVersionInput {
  reasonType: VersionReason;
  reason: string;
  documentNumber: string | null;
  documentDate: string | null;
}

export interface VersionChange {
  kpiId: string;
  kpiCode: string;
  departmentId: string | null;
  departmentName: string;
  periodCode: string;
  oldValue: number;
  newValue: number;
  /** Nothing is in effect yet: `oldValue` is 0. */
  isNew?: boolean;
}

export interface VersionEmployeeImpact {
  employeeId: string;
  employeeCode: string;
  employeeName: string;
  departmentId: string;
  kpiId: string;
  kpiCode: string;
  periodCode: string;
  oldValue: number;
  newValue: number;
  actual: number;
  oldPercent: number | null;
  newPercent: number | null;
  belowActual: boolean;
}

export interface VersionImpact {
  departments: VersionChange[];
  employees: VersionEmployeeImpact[];
}
