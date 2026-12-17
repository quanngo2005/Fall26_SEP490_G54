/**
 * New-year setup wizard (docs/plans/TARGET_LOCK_FLEX_PLAN.md, 8c): which department gets which KPI, then the numbers
 * of the year, quarters and months from the chosen suggestion methods. Pure functions over the plan from the API.
 */
import {
  PlanCellInput,
  PlanKpi,
  PlanMonthInput,
  PlanQuarterInput,
  YearPlan,
} from '../../../core/target-plan.models';
import {
  BranchMethod,
  DeptBasis,
  DeptMethod,
  distribute,
  historyOf,
  MonthMethod,
  QuarterMethod,
  splitDepartments,
  splitMonths,
  splitQuarters,
  stepOf,
  suggestAverage,
  suggestBranch,
} from './plan-engine';

/** PREV: the department had the KPI last year (ticked); SUGGEST: staffed for it but new (not ticked); LOCKED: no staff. */
export type MatrixState = 'PREV' | 'SUGGEST' | 'LOCKED';

export interface WizardMethods {
  branch: BranchMethod;
  pct: number;
  dept: DeptMethod;
  quarter: QuarterMethod;
  month: MonthMethod;
  moneyStep: number;
}

/** A quarter whose months cannot be suggested (no history): the BM types them. */
export interface MissingMonths {
  kpiCode: string;
  scope: string | null;
  quarter: number;
}

/** KPIs given per department: a single branch-wide value has no department column. */
export const hasDepartments = (kpi: PlanKpi): boolean => kpi.aggregationType !== 'NO_AGGREGATION';

export function matrixState(kpi: PlanKpi, departmentId: string, prevYear: number): MatrixState {
  const cell = kpi.departments.find((d) => d.departmentId === departmentId);
  if (!cell || !cell.eligible) {
    return 'LOCKED';
  }
  return historyOf(cell.history, prevYear)?.target != null ? 'PREV' : 'SUGGEST';
}

/** Ticked by default: the pairs the department already had last year, and any number already set. */
export function defaultSelection(plan: YearPlan): Record<string, string[]> {
  const prev = plan.year - 1;
  return Object.fromEntries(
    plan.kpis
      .filter(hasDepartments)
      .map((k) => [
        k.kpiId,
        k.departments
          .filter((d) => d.year.value !== null || matrixState(k, d.departmentId, prev) === 'PREV')
          .map((d) => d.departmentId),
      ]),
  );
}

/** Year numbers: the branch from the branch method, then the ticked departments that are still empty. */
export function yearCells(
  plan: YearPlan,
  selection: Record<string, string[]>,
  m: WizardMethods,
): PlanCellInput[] {
  const prev = plan.year - 1;
  const cells: PlanCellInput[] = [];
  const cell = (kpiId: string, departmentId: string | null, value: number): PlanCellInput => ({
    kpiId,
    departmentId,
    value,
    source: 'SUGGESTED',
  });
  for (const k of plan.kpis) {
    const step = stepOf(k.unit, m.moneyStep);
    const total =
      k.year.value ?? suggestBranch(k.history, prev, m.branch, m.pct, k.direction, step);
    if (total === null) {
      continue;
    }
    if (k.year.value === null) {
      cells.push(cell(k.kpiId, null, total));
    }
    const ticked = new Set(selection[k.kpiId] ?? []);
    const chosen = k.departments.filter((d) => ticked.has(d.departmentId));
    const empty = chosen.filter((d) => d.year.value === null);
    if (!empty.length) {
      continue;
    }
    const basis: DeptBasis[] = empty.map((d) => ({
      departmentId: d.departmentId,
      headcount: d.headcount,
      history: d.history,
    }));
    if (k.aggregationType !== 'SUM') {
      basis.forEach((b) =>
        cells.push(cell(k.kpiId, b.departmentId, suggestAverage(total, b, prev))),
      );
      continue;
    }
    const left = Math.max(0, total - chosen.reduce((s, d) => s + (d.year.value ?? 0), 0));
    const parts = splitDepartments(left, basis, m.dept, prev, step);
    basis.forEach((b, i) => cells.push(cell(k.kpiId, b.departmentId, parts[i])));
  }
  return cells;
}

/** The rows a SUM KPI is split on: its departments with a year number, else the branch. */
function scopesOf(k: PlanKpi) {
  const depts = k.departments.filter((d) => d.year.value !== null);
  return depts.length
    ? depts.map((d) => ({
        id: d.departmentId as string | null,
        year: d.year.value,
        quarters: d.quarters,
        months: d.months,
        history: d.history,
      }))
    : [
        {
          id: null,
          year: k.year.value,
          quarters: k.quarters,
          months: k.months,
          history: k.history,
        },
      ];
}

/** Quarters of every SUM row with a year number and no quarter yet. */
export function quarterRows(plan: YearPlan, m: WizardMethods): PlanQuarterInput[] {
  const rows: PlanQuarterInput[] = [];
  for (const k of plan.kpis.filter((x) => x.aggregationType === 'SUM')) {
    for (const s of scopesOf(k)) {
      if (s.year === null || s.quarters.some((q) => q.value !== null)) {
        continue;
      }
      const quarters = splitQuarters(
        s.year,
        s.history,
        plan.year - 1,
        m.quarter,
        stepOf(k.unit, m.moneyStep),
      );
      rows.push({
        kpiId: k.kpiId,
        departmentId: s.id,
        quarters,
        sources: quarters.map(() => 'SUGGESTED'),
      });
    }
  }
  return rows;
}

/** Months of every SUM quarter with a number and no month yet; quarters with no history are listed instead. */
export function monthRows(
  plan: YearPlan,
  m: WizardMethods,
): { rows: PlanMonthInput[]; missing: MissingMonths[] } {
  const rows: PlanMonthInput[] = [];
  const missing: MissingMonths[] = [];
  for (const k of plan.kpis.filter((x) => x.aggregationType === 'SUM')) {
    for (const s of scopesOf(k)) {
      s.quarters.forEach((q, i) => {
        const months = (s.months ?? []).slice(i * 3, i * 3 + 3);
        if (q.value === null || months.some((v) => v.value !== null)) {
          return;
        }
        const step = stepOf(k.unit, m.moneyStep);
        const parts =
          q.value === 0
            ? distribute(0, [1, 1, 1], step)
            : splitMonths(q.value, i + 1, s.history, plan.year - 1, m.month, step);
        if (parts) {
          rows.push({ kpiId: k.kpiId, departmentId: s.id, quarter: i + 1, months: parts });
        } else {
          missing.push({ kpiCode: k.code, scope: s.id, quarter: i + 1 });
        }
      });
    }
  }
  return { rows, missing };
}
