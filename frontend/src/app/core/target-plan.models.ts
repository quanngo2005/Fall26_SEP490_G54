/** Year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan"): numbers are VND / catalogue units, null = empty. */

export type PlanValueSource = 'USER' | 'SUGGESTED' | 'IMPORTED';
export type PlanAggregation = 'SUM' | 'AVG' | 'RATIO' | 'NO_AGGREGATION';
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
}

export interface PlanDepartmentCell {
  departmentId: string;
  eligible: boolean;
  headcount: number;
  deptYearId: string | null;
  year: PlanValue;
  quarters: PlanValue[];
  history: PlanHistory[];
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
}

export interface PlanCellInput {
  kpiId: string;
  departmentId: string | null;
  value: number | null;
  source: PlanValueSource | null;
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
}

/** One saved version with its plan document (`payload` is a JSON object as text). */
export interface TargetPlanDraft extends TargetPlanDraftItem {
  branchId: string;
  year: number;
  payload: string;
}

/** Prefix of a KPI made in a draft (not in the catalogue): it has no id in the database until publish. */
export const TEMP_KPI_PREFIX = 'temp:';

/** A KPI made in a draft: definition only, kept in the saved version and not written to the catalogue. */
export interface TempKpiDefinition {
  code: string;
  name: string;
  unit: string;
  aggregationType: PlanAggregation;
  direction: PlanDirection;
  groupName: string;
}

/**
 * The plan as a saved version: KPIs, every year and quarter number (branch and departments) and the KPIs made in the
 * draft. Restoring a version compares it with the plan on screen and sends only the differences.
 */
export interface PlanSnapshot {
  version: 1;
  kpiIds: string[];
  tempKpis: TempKpiDefinition[];
  cells: PlanCellInput[];
  quarters: PlanQuarterInput[];
}
