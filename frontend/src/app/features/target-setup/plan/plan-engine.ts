/**
 * Suggestion engines of the year plan (D5): branch year, department split and quarter split. Pure functions over the
 * history the API returns (`PlanHistory`, the two previous years), so the screen can preview and apply suggestions
 * without a round trip. Every split adds up to its total exactly (largest remainder, the odd amount on the largest part).
 */
import { PlanAggregation, PlanDirection, PlanHistory } from '../../../core/target-plan.models';

export type BranchMethod = 'PCT_ACTUAL' | 'PCT_TARGET' | 'TREND' | 'AVG2' | 'MANUAL';
export type DeptMethod =
  'MOMENTUM_FLOOR' | 'MOMENTUM' | 'MULTI_YEAR' | 'BLEND' | 'PREV_ACTUAL' | 'PREV_TARGET';
export type QuarterMethod = 'SEASON_PREV' | 'SEASON_AVG' | 'TARGET_PREV' | 'EVEN';
export type MonthMethod = 'MONTH_PREV' | 'MONTH_AVG' | 'MONTH_TARGET_PREV';

export const BRANCH_METHODS: readonly BranchMethod[] = [
  'PCT_ACTUAL',
  'PCT_TARGET',
  'TREND',
  'AVG2',
  'MANUAL',
];
export const DEPT_METHODS: readonly DeptMethod[] = [
  'MOMENTUM_FLOOR',
  'MOMENTUM',
  'MULTI_YEAR',
  'BLEND',
  'PREV_ACTUAL',
  'PREV_TARGET',
];
export const QUARTER_METHODS: readonly QuarterMethod[] = [
  'SEASON_PREV',
  'SEASON_AVG',
  'TARGET_PREV',
  'EVEN',
];
export const MONTH_METHODS: readonly MonthMethod[] = [
  'MONTH_PREV',
  'MONTH_AVG',
  'MONTH_TARGET_PREV',
];

const sum = (values: readonly (number | null | undefined)[]): number =>
  values.reduce<number>((s, v) => s + (v ?? 0), 0);
/** Below this two numbers are the same. */
const EPSILON = 1e-6;
const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));
const roundTo = (v: number, step: number): number => Math.round(v / step) * step;

export const isMoneyUnit = (unit: string): boolean => /VND|đồng/i.test(unit);

/** Rounding step of a KPI: the money step (D6, default 10 triệu) for VND, 1 otherwise. */
export const stepOf = (unit: string, moneyStep: number): number =>
  isMoneyUnit(unit) ? moneyStep : 1;

/** Splits `total` by `weights` on a `step` grid; the parts add up to `total` exactly. */
export function distribute(total: number, weights: readonly number[], step: number): number[] {
  const sw = sum(weights);
  if (!(sw > 0)) {
    return weights.map(() => 0);
  }
  const units = Math.round(total / step);
  const ideal = weights.map((w) => (units * w) / sw);
  const base = ideal.map(Math.floor);
  let left = units - sum(base);
  const order = ideal.map((v, i) => [v - base[i], i] as const).sort((a, b) => b[0] - a[0]);
  for (let k = 0; left > 0; k++, left--) {
    base[order[k % order.length][1]]++;
  }
  const parts = base.map((u) => u * step);
  const odd = total - sum(parts);
  if (odd !== 0) {
    const i = parts.indexOf(Math.max(...parts));
    parts[i] += odd;
  }
  return parts;
}

/** The history entry of `year`, if any. */
export const historyOf = (history: readonly PlanHistory[], year: number): PlanHistory | undefined =>
  history.find((h) => h.year === year);

// ---------------------------------------------------------------- how a KPI is split

interface Aggregated {
  readonly aggregationType: PlanAggregation;
}

/** A balance (outstanding loans): its year is the last quarter, its quarter the last month. */
export const isBalance = (kpi: Aggregated): boolean => kpi.aggregationType === 'BALANCE';

/**
 * Departments and employees share the number out and every period has its own: a cumulative KPI or a balance. Any other
 * KPI has one level for everybody.
 */
export const isSplit = (kpi: Aggregated): boolean =>
  kpi.aggregationType === 'SUM' || isBalance(kpi);

/** The number of a period made by its parts in order; null for a balance whose last part is empty. */
export const wholeOf = (kpi: Aggregated, parts: readonly (number | null)[]): number | null =>
  isBalance(kpi) ? (parts.at(-1) ?? null) : sum(parts);

/**
 * The periods of a balance: each empty one lies on the straight line between the numbers around it (`opening` is the
 * balance before the first period; without it the line starts flat). The last period must have a number.
 */
export function straightLine(
  opening: number | null,
  points: readonly (number | null)[],
  step: number,
): number[] {
  const line = [opening, ...points];
  let from = opening === null ? -1 : 0;
  return points.map((value, i) => {
    const at = i + 1;
    if (value !== null) {
      from = at;
      return value;
    }
    const to = line.findIndex((v, j) => j > at && v !== null);
    const end = line[to]!;
    if (from < 0) {
      return end;
    }
    const start = line[from]!;
    return roundTo(start + ((end - start) * (at - from)) / (to - from), end < step ? 1 : step);
  });
}

// ---------------------------------------------------------------- branch year

/**
 * Suggested number of a level KPI (average, ratio): last year's target, or last year's actual where that is better. A
 * level does not grow by x%: 98% + 10% means nothing. Kept at 2 decimals, rounded to the better side.
 */
function suggestLevel(prev: PlanHistory | undefined, direction: PlanDirection): number | null {
  const values = [prev?.target, prev?.actual].filter((v): v is number => v != null);
  if (!values.length) {
    return null;
  }
  const lower = direction === 'LOWER_BETTER';
  const best = direction === 'ON_TARGET' ? values[0] : (lower ? Math.min : Math.max)(...values);
  const cents = Math.round(best * 1e6) / 1e4;
  return (lower ? Math.floor(cents) : Math.ceil(cents)) / 100;
}

/** Suggested branch number for the year after `prevYear`; null when the method has no data (or MANUAL). */
export function suggestBranch(
  history: readonly PlanHistory[],
  prevYear: number,
  method: BranchMethod,
  pct: number,
  direction: PlanDirection,
  step: number,
  aggregation: PlanAggregation = 'SUM',
): number | null {
  if (method !== 'MANUAL' && (aggregation === 'AVG' || aggregation === 'RATIO')) {
    return suggestLevel(historyOf(history, prevYear), direction);
  }
  const sign = direction === 'LOWER_BETTER' ? -1 : 1;
  const prev = historyOf(history, prevYear);
  const before = historyOf(history, prevYear - 1);
  let v: number | null = null;
  if (method === 'PCT_ACTUAL') {
    const base = prev?.actual ?? prev?.target ?? null;
    v = base === null ? null : base * (1 + (sign * pct) / 100);
  } else if (method === 'PCT_TARGET') {
    v = prev?.target == null ? null : prev.target * (1 + (sign * pct) / 100);
  } else if (method === 'AVG2') {
    const years = [prev?.actual, before?.actual].filter((a): a is number => a != null);
    v = years.length ? (sum(years) / years.length) * (1 + (sign * pct) / 100) : null;
  } else if (method === 'TREND') {
    const a = prev?.actual ?? null;
    const b = before?.actual ?? null;
    v = a !== null && b !== null && a > 0 && b > 0 ? a * clamp(a / b, 0.9, 1.3) : null;
  }
  return v === null ? null : Math.max(0, roundTo(v, step));
}

// ---------------------------------------------------------------- department split

export interface DeptBasis {
  departmentId: string;
  headcount: number;
  history: readonly PlanHistory[];
}

function weightsOf(
  method: DeptMethod,
  depts: readonly DeptBasis[],
  prevYear: number,
): number[] | null {
  const actual = (d: DeptBasis, y: number) => historyOf(d.history, y)?.actual ?? null;
  const target = (d: DeptBasis, y: number) => historyOf(d.history, y)?.target ?? null;
  const shares = (values: (number | null)[]) => {
    const s = sum(values);
    return s > 0 ? values.map((v) => (v ?? 0) / s) : null;
  };
  const positive = (w: number[]) => (sum(w) > 0 ? w : null);
  switch (method) {
    case 'PREV_ACTUAL':
      return positive(depts.map((d) => actual(d, prevYear) ?? 0));
    case 'PREV_TARGET':
      return positive(depts.map((d) => target(d, prevYear) ?? 0));
    case 'MULTI_YEAR': {
      const s1 = shares(depts.map((d) => actual(d, prevYear)));
      const s0 = shares(depts.map((d) => actual(d, prevYear - 1)));
      if (!s1) {
        return null;
      }
      return s0 ? depts.map((_, i) => 0.6 * s1[i] + 0.4 * s0[i]) : s1;
    }
    case 'MOMENTUM':
    case 'MOMENTUM_FLOOR':
      return positive(
        depts.map((d) => {
          const a1 = actual(d, prevYear);
          const a0 = actual(d, prevYear - 1);
          if (!(a1 !== null && a1 > 0)) {
            return 0;
          }
          return a0 !== null && a0 > 0 ? a1 * clamp(a1 / a0, 0.8, 1.25) : a1;
        }),
      );
    case 'BLEND': {
      const st = shares(depts.map((d) => target(d, prevYear)));
      const sa = shares(depts.map((d) => actual(d, prevYear)));
      if (!st && !sa) {
        return null;
      }
      return depts.map((_, i) => 0.5 * (st ?? sa)![i] + 0.5 * (sa ?? st)![i]);
    }
  }
}

/** Weights of a method, falling back like the current engine: last-year target, last-year actual, then headcount. */
export function deptWeights(
  method: DeptMethod,
  depts: readonly DeptBasis[],
  prevYear: number,
): number[] {
  return (
    weightsOf(method, depts, prevYear) ??
    weightsOf('PREV_TARGET', depts, prevYear) ??
    weightsOf('PREV_ACTUAL', depts, prevYear) ??
    depts.map((d) => d.headcount || 1)
  );
}

/** Raises parts below their floor to it and takes the difference from the others by weight. */
function applyFloor(total: number, weights: number[], floors: number[], step: number): number[] {
  if (sum(floors) >= total) {
    return distribute(
      total,
      floors.map((f) => f || 1),
      step,
    );
  }
  const ceilTo = (v: number) => Math.ceil(v / step) * step;
  const fixed = new Set<number>();
  let parts = distribute(total, weights, step);
  for (let guard = 0; guard < weights.length; guard++) {
    const below = parts.map((_, i) => i).filter((i) => !fixed.has(i) && parts[i] < floors[i]);
    if (!below.length) {
      break;
    }
    below.forEach((i) => fixed.add(i));
    const rest = total - sum([...fixed].map((i) => ceilTo(floors[i])));
    const free = distribute(
      rest,
      weights.map((w, i) => (fixed.has(i) ? 0 : w)),
      step,
    );
    parts = parts.map((_, i) => (fixed.has(i) ? ceilTo(floors[i]) : free[i]));
  }
  return parts;
}

/** Splits a SUM KPI's branch number over departments; the parts add up to `total`. */
export function splitDepartments(
  total: number,
  depts: readonly DeptBasis[],
  method: DeptMethod,
  prevYear: number,
  step: number,
): number[] {
  const weights = deptWeights(method, depts, prevYear);
  if (method === 'MOMENTUM_FLOOR') {
    return applyFloor(
      total,
      weights,
      depts.map((d) => historyOf(d.history, prevYear)?.actual ?? 0),
      step,
    );
  }
  return distribute(total, weights, step);
}

// ---------------------------------------------------------------- quarters

/** Splits a SUM year number over the 4 quarters by last year's quarter shape (or two years, or evenly). */
export function splitQuarters(
  year: number,
  history: readonly PlanHistory[],
  prevYear: number,
  method: QuarterMethod,
  step: number,
): number[] {
  const quarters = (y: number) => {
    const q = historyOf(history, y)?.actualQuarters ?? [];
    return q.length === 4 && sum(q) > 0 ? q.map((v) => v ?? 0) : null;
  };
  let weights: number[] | null = null;
  if (method === 'SEASON_PREV') {
    weights = quarters(prevYear);
  } else if (method === 'TARGET_PREV') {
    const t = historyOf(history, prevYear)?.targetQuarters ?? [];
    weights = t.length === 4 && sum(t) > 0 ? t.map((v) => v ?? 0) : null;
  } else if (method === 'SEASON_AVG') {
    const a = quarters(prevYear);
    const b = quarters(prevYear - 1);
    const share = (q: number[]) => q.map((v) => v / sum(q));
    weights = a && b ? share(a).map((v, i) => 0.5 * v + 0.5 * share(b)[i]) : (a ?? b);
  } else {
    weights = [1, 1, 1, 1];
  }
  // no history at all: the current engine's progressive 1:2:3:4 shape
  return distribute(year, weights ?? quarters(prevYear) ?? [1, 2, 3, 4], step);
}

/**
 * Rows of 4 quarters rounded one by one can miss a column total by a step or two. Moves those steps between the open
 * quarters of a row, where it strays least from the even share, until every column equals `totals`; the rows keep
 * their sums. Rows that do not add up to `totals` yet are returned as they are.
 */
export function matchQuarters(
  rows: readonly (readonly number[])[],
  open: readonly (readonly boolean[])[],
  totals: readonly number[],
  step: number,
): number[][] {
  const next = rows.map((r) => [...r]);
  const all = sum(totals);
  const gaps = totals.map((t, i) => sum(next.map((r) => r[i])) - t);
  if (!(all > 0) || Math.abs(sum(gaps)) > EPSILON) {
    return next;
  }
  const ideal = next.map((r) => totals.map((t) => (sum(r) * t) / all));
  for (;;) {
    let best: { row: number; from: number; to: number; cost: number } | null = null;
    for (const [row, r] of next.entries()) {
      for (const [from, over] of gaps.entries()) {
        for (const [to, under] of gaps.entries()) {
          if (
            over > EPSILON &&
            under < -EPSILON &&
            open[row][from] &&
            open[row][to] &&
            r[from] > 0
          ) {
            const cost = ideal[row][from] - r[from] + r[to] - ideal[row][to];
            if (!best || cost < best.cost) {
              best = { row, from, to, cost };
            }
          }
        }
      }
    }
    if (!best) {
      return next;
    }
    const { row, from, to } = best;
    const moved = Math.min(step, gaps[from], -gaps[to], next[row][from]);
    next[row][from] -= moved;
    next[row][to] += moved;
    gaps[from] -= moved;
    gaps[to] += moved;
  }
}

// ---------------------------------------------------------------- months

/**
 * Splits a SUM quarter (1-4) over its 3 months by the share of the same months last year ("tỷ trọng cùng kỳ năm
 * ngoái"): actuals, the two-year average of the shares, or last year's month targets. Null when that history has
 * nothing for the quarter: the BM types those months (publishing is blocked until then).
 */
export function splitMonths(
  value: number,
  quarter: number,
  history: readonly PlanHistory[],
  prevYear: number,
  method: MonthMethod,
  step: number,
): number[] | null {
  const pick = (y: number, kind: 'actualMonths' | 'targetMonths') => {
    const m = (historyOf(history, y)?.[kind] ?? []).slice((quarter - 1) * 3, quarter * 3);
    return m.length === 3 && sum(m) > 0 ? m.map((v) => v ?? 0) : null;
  };
  let weights: number[] | null;
  if (method === 'MONTH_TARGET_PREV') {
    weights = pick(prevYear, 'targetMonths');
  } else if (method === 'MONTH_AVG') {
    const a = pick(prevYear, 'actualMonths');
    const b = pick(prevYear - 1, 'actualMonths');
    const share = (m: number[]) => m.map((v) => v / sum(m));
    weights = a && b ? share(a).map((v, i) => 0.5 * v + 0.5 * share(b)[i]) : (a ?? b);
  } else {
    weights = pick(prevYear, 'actualMonths');
  }
  return weights ? distribute(value, weights, step) : null;
}

/** Year the plan menu opens: next year from October (the BM sets it up in Q4), else the current year. */
export const defaultPlanYear = (today: Date): number =>
  today.getMonth() >= 9 ? today.getFullYear() + 1 : today.getFullYear();

/** Whole-number parts (%) of the periods in their year, adding up to 100 (largest remainder); nulls without a total. */
export function shares(values: (number | null)[]): (number | null)[] {
  const total = values.reduce<number>((s, v) => s + (v ?? 0), 0);
  if (!(total > 0)) {
    return values.map(() => null);
  }
  const exact = values.map((v) => (100 * (v ?? 0)) / total);
  const parts = exact.map(Math.floor);
  const order = exact.map((v, i) => ({ i, r: v - Math.floor(v) })).sort((a, b) => b.r - a.r);
  const missing = 100 - parts.reduce((s, v) => s + v, 0);
  for (let k = 0; k < missing; k++) {
    parts[order[k].i]++;
  }
  return parts;
}
