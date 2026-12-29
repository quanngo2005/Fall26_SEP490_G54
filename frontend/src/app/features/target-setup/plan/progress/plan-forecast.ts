/**
 * Where a KPI ends up at the end of the year or of a quarter: what is done so far plus the rest of the plan at the pace
 * of the last 3 finished months. "Pace" is a share of the plan, so a plan that is heavier in Q4 stays heavier in the
 * forecast. An average or a ratio is not added up: its remaining months take the average of the last 3. A balance stays
 * at the share of its plan it has now, so it ends as far from the target as it is today.
 * An employee keeps pace with the plan of the department (`pace`): targets that move between employees then change
 * nobody's forecast, and the forecasts of the employees add up to the one of the department.
 */
import { PlanDepartmentCell, PlanKpi, YearPlan } from '../../../../core/target-plan.models';
import { isBalance, isSplit } from '../plan-engine';
import { pctOf, shownValue } from '../plan-number';

/** 0 = the whole year, 1-4 = a quarter. */
export type Scope = 0 | 1 | 2 | 3 | 4;
export const SCOPES: readonly Scope[] = [0, 1, 2, 3, 4];

/** % achieved at the end of the period: `high` from 120, `met` from 100, `short` from 90, `far` below 90. */
export type Level = 'high' | 'met' | 'short' | 'far';

const MONTHS = 12;
const RECENT = 3;
export const NEAR_PERCENT = 90;
const HIGH_PERCENT = 120;

/** Months of the plan year that are over, and the part of the running month that has gone by (0 up to 1). */
export interface Clock {
  readonly done: number;
  readonly share: number;
}

export interface MonthPoint {
  /** 1-12. */
  readonly month: number;
  readonly state: 'done' | 'running' | 'ahead';
  readonly plan: number | null;
  readonly actual: number | null;
  /** The whole month as it is or as it is forecast. */
  readonly expected: number | null;
}

export interface Forecast {
  readonly target: number | null;
  readonly actual: number | null;
  readonly value: number | null;
  /** Forecast against target, rounded to what is shown. */
  readonly gap: number | null;
  /** % achieved: forecast against target; for "lower is better" a value over the target counts below 100. */
  readonly percent: number | null;
  readonly level: Level | null;
  /** Average of the last 3 finished months, and in % against the 3 months before; null once the period is over. */
  readonly speed: number | null;
  readonly speedChange: number | null;
  /** What each month left has to bring; null when months are not added up. */
  readonly needed: number | null;
  readonly months: readonly MonthPoint[];
}

export type Row = Pick<PlanKpi | PlanDepartmentCell, 'year' | 'quarters' | 'months' | 'progress'>;
type KpiKind = Pick<PlanKpi, 'unit' | 'aggregationType' | 'direction'>;

const sum = (values: readonly (number | null)[]): number =>
  values.reduce<number>((total, v) => total + (v ?? 0), 0);
const mean = (values: readonly number[]): number => sum(values) / values.length;
const daysIn = (year: number, month: number): number => new Date(year, month, 0).getDate();

export function clockOf(year: number, today: Date): Clock {
  if (today.getFullYear() !== year) {
    return { done: today.getFullYear() > year ? MONTHS : 0, share: 0 };
  }
  const month = today.getMonth() + 1;
  const share = today.getDate() / daysIn(year, month);
  return share >= 1 ? { done: month, share: 0 } : { done: month - 1, share };
}

/** Months of the scope as [first, last], 1-12. */
const monthsOf = (scope: Scope): readonly [number, number] =>
  scope === 0 ? [1, MONTHS] : [(scope - 1) * RECENT + 1, scope * RECENT];

export const isAdditive = (kpi: Pick<PlanKpi, 'aggregationType'>): boolean =>
  kpi.aggregationType === 'SUM';

/** The 12 month targets; a quarter without months is spread over its days (a balance has it in each month). */
export function monthPlan(row: Row, kpi: KpiKind, year: number): (number | null)[] {
  return Array.from({ length: MONTHS }, (_, i) => {
    const q = Math.floor(i / RECENT);
    const inQuarter = [1, 2, 3].map((n) => q * RECENT + n);
    const quarter = row.quarters[q]?.value ?? null;
    if (!isSplit(kpi)) {
      return quarter ?? row.year.value;
    }
    const own = inQuarter.map(
      (m) => row.months?.[m - 1]?.value ?? row.progress?.targetMonths?.[m - 1] ?? null,
    );
    if (own.every((v) => v !== null)) {
      return own[i % RECENT];
    }
    if (isBalance(kpi)) {
      return quarter;
    }
    const days = inQuarter.map((m) => daysIn(year, m));
    return quarter === null ? null : (quarter * days[i % RECENT]) / sum(days);
  });
}

/** % achieved, with the same formula as the plan list; over 100 is better than asked for. */
export function percentOf(
  direction: PlanKpi['direction'],
  target: number,
  value: number,
): number | null {
  if (direction === 'LOWER_BETTER') {
    return value <= target ? 100 : (target / value) * 100;
  }
  if (target <= 0) {
    return value >= target && direction === 'HIGHER_BETTER' ? 100 : null;
  }
  return direction === 'ON_TARGET'
    ? Math.max(0, 100 - (Math.abs(value - target) / target) * 100)
    : (value / target) * 100;
}

/** `percentOf` for the screen: 100 when the two numbers look the same there. */
const achieved = (
  direction: PlanKpi['direction'],
  target: number,
  value: number,
  gap: number,
): number | null => (gap === 0 ? 100 : percentOf(direction, target, value));

/** `value - target` after both are rounded to what the screen shows, so the numbers on it add up. */
export function shownGap(value: number, target: number, unit: string): number {
  const shown = (v: number) => shownValue(v, unit, 'trieu');
  return Math.round((shown(value) - shown(target)) * 1e4) / 1e4;
}

function levelOf(kpi: KpiKind, gap: number, percent: number | null): Level {
  const met =
    kpi.direction === 'LOWER_BETTER'
      ? gap <= 0
      : kpi.direction === 'ON_TARGET'
        ? gap === 0
        : gap >= 0;
  if (met) {
    return percent !== null && percent >= HIGH_PERCENT ? 'high' : 'met';
  }
  // 90% on the dot may come out a hair below it
  return percent !== null && percent < NEAR_PERCENT - 1e-6 ? 'far' : 'short';
}

/** A month against its own target, as it is or as it is forecast. */
export function monthResult(
  kpi: KpiKind,
  month: MonthPoint,
): Pick<Forecast, 'gap' | 'percent' | 'level'> {
  const { expected, plan } = month;
  if (expected === null || plan === null) {
    return { gap: null, percent: null, level: null };
  }
  const gap = shownGap(expected, plan, kpi.unit);
  const percent = achieved(kpi.direction, plan, expected, gap);
  return { gap, percent, level: levelOf(kpi, gap, percent) };
}

/** The period is over: its numbers are a result, not a forecast. */
export const isOver = (f: Forecast | undefined): boolean =>
  (f?.months ?? []).every((m) => m.state === 'done');

export function forecast(
  row: Row,
  kpi: KpiKind,
  year: number,
  scope: Scope,
  clock: Clock,
  pace?: readonly (number | null)[],
): Forecast {
  const [first, last] = monthsOf(scope);
  const plan = monthPlan(row, kpi, year);
  const actuals = Array.from({ length: MONTHS }, (_, i) => row.progress?.actualMonths?.[i] ?? null);
  const target = scope === 0 ? row.year.value : (row.quarters[scope - 1]?.value ?? row.year.value);
  const actual =
    (scope === 0 ? row.progress?.actual : row.progress?.actualQuarters[scope - 1]) ?? null;
  const started = clock.done > 0 || clock.share > 0;
  const base = { target, actual };
  const result =
    !started || !actuals.some((v) => v !== null)
      ? null
      : isAdditive(kpi)
        ? additive(pace ?? plan, actuals, actual ?? 0, target, first, last, clock)
        : isBalance(kpi)
          ? balance(plan, actuals, actual, last, clock)
          : level(kpi, actuals, actual, first, last, clock);
  const months = Array.from({ length: last - first + 1 }, (_, i): MonthPoint => {
    const month = first + i;
    const state =
      month <= clock.done
        ? 'done'
        : month === clock.done + 1 && clock.share > 0
          ? 'running'
          : 'ahead';
    return {
      month,
      state,
      plan: plan[month - 1],
      actual: state === 'ahead' ? null : actuals[month - 1],
      expected: state === 'done' ? actuals[month - 1] : (result?.expected(month) ?? null),
    };
  });
  const speed =
    result && last > clock.done
      ? speedOf(actuals, clock, isAdditive(kpi))
      : { speed: null, speedChange: null };
  const value = result?.value ?? null;
  if (target === null || value === null) {
    return {
      ...base,
      ...speed,
      value,
      gap: null,
      percent: null,
      level: null,
      needed: null,
      months,
    };
  }
  const gap = shownGap(value, target, kpi.unit);
  const percent = achieved(kpi.direction, target, value, gap);
  return {
    ...base,
    ...speed,
    value,
    gap,
    percent,
    level: levelOf(kpi, gap, percent),
    // a KPI that must stay low is never asked for more
    needed: kpi.direction === 'HIGHER_BETTER' ? (result?.needed ?? null) : null,
    months,
  };
}

/** Average of the last 3 finished months against the 3 before them. */
function speedOf(
  actuals: readonly (number | null)[],
  clock: Clock,
  adds: boolean,
): Pick<Forecast, 'speed' | 'speedChange'> {
  const average = (to: number): number | null => {
    const values = actuals.slice(Math.max(0, to - RECENT), Math.max(0, to));
    // a month without a result adds nothing to a total, but is no level of 0
    const known = values.flatMap((v) => (v !== null ? [v] : adds ? [0] : []));
    return known.length ? mean(known) : null;
  };
  const speed = average(clock.done);
  const before = clock.done >= 2 * RECENT ? average(clock.done - RECENT) : null;
  return { speed, speedChange: pctOf(speed, before) };
}

interface Projection {
  value: number | null;
  needed: number | null;
  expected: (month: number) => number | null;
}

function additive(
  plan: readonly (number | null)[],
  actuals: (number | null)[],
  actual: number,
  target: number | null,
  first: number,
  last: number,
  clock: Clock,
): Projection {
  /** Part of a month that is still ahead. */
  const ahead = (month: number) =>
    month <= clock.done ? 0 : month === clock.done + 1 ? 1 - clock.share : 1;
  const scope = Array.from({ length: last - first + 1 }, (_, i) => first + i);
  const left = scope.filter((m) => ahead(m) > 0);
  const planLeft = sum(left.map((m) => (plan[m - 1] ?? 0) * ahead(m)));
  const planned = sum(scope.map((m) => (plan[m - 1] ?? 0) * (1 - ahead(m))));
  const monthsLeft = sum(left.map(ahead));
  const recent = Array.from({ length: Math.min(RECENT, clock.done) }, (_, i) => clock.done - i);
  // a plan of 0 (risk events) has no pace against it: the monthly average runs on
  const byPlan = planLeft > 0 && recent.every((m) => (plan[m - 1] ?? 0) > 0);
  const firstRate = byPlan && planned > 0 ? actual / planned : actual / Math.max(clock.share, 1e-9);
  const rate = !recent.length
    ? firstRate
    : byPlan
      ? sum(recent.map((m) => actuals[m - 1])) / sum(recent.map((m) => plan[m - 1]))
      : mean(recent.map((m) => actuals[m - 1] ?? 0));
  const missing = target === null ? 0 : Math.max(0, target - actual);
  return {
    value: actual + rate * (byPlan ? planLeft : monthsLeft),
    // with less than a month left it is simply what is missing
    needed: monthsLeft > 0 ? missing / Math.max(1, monthsLeft) : null,
    expected: (m) => {
      const rest = rate * ahead(m) * (byPlan ? (plan[m - 1] ?? 0) : 1);
      return (m === clock.done + 1 ? (actuals[m - 1] ?? 0) : 0) + rest;
    },
  };
}

function balance(
  plan: readonly (number | null)[],
  actuals: (number | null)[],
  actual: number | null,
  last: number,
  clock: Clock,
): Projection {
  const reached = Math.min(MONTHS, clock.done + (clock.share > 0 ? 1 : 0));
  const seen = actuals
    .slice(0, reached)
    .flatMap((v, i) => (v === null ? [] : [{ v, i }]))
    .at(-1);
  const at = (month: number): number | null => {
    const [then, now] = [plan[month - 1], seen && plan[seen.i]];
    return !seen ? null : now && then !== null ? (seen.v * then) / now : seen.v;
  };
  return {
    value: last <= clock.done ? actual : at(last),
    needed: null,
    expected: (m) => (m <= reached ? actuals[m - 1] : at(m)),
  };
}

function level(
  kpi: Pick<PlanKpi, 'aggregationType'>,
  actuals: (number | null)[],
  actual: number | null,
  first: number,
  last: number,
  clock: Clock,
): Projection {
  const reached = Math.min(MONTHS, clock.done + (clock.share > 0 ? 1 : 0));
  const known = actuals.slice(0, reached).filter((v): v is number => v !== null);
  const own = actuals.slice(first - 1, Math.min(last, reached)).filter((v) => v !== null).length;
  const recent = known.slice(-RECENT);
  // a level (active customers) is where it was last seen; an average moves with the months still to come
  const next = kpi.aggregationType === 'NO_AGGREGATION' ? recent.slice(-1) : recent;
  const total = last - first + 1;
  const at = (v: number): number | null => {
    if (kpi.aggregationType === 'NO_AGGREGATION') {
      return last <= clock.done ? actual : v;
    }
    const months = last <= reached ? own : total;
    return actual === null || own === 0 ? v : (actual * own + v * (months - own)) / months;
  };
  return {
    value: next.length ? at(mean(next)) : null,
    needed: null,
    expected: (m) => (m <= reached ? actuals[m - 1] : next.length ? mean(next) : null),
  };
}

/** One KPI of a unit (the branch or a department) with its forecast. */
export interface ForecastRow {
  readonly kpi: PlanKpi;
  readonly forecast: Forecast;
}

/** The KPIs of the branch (`unit` null) or of a department that have a target, worst forecast first. */
export function rowsOf(
  plan: YearPlan,
  unit: string | null,
  scope: Scope,
  clock: Clock,
): ForecastRow[] {
  return plan.kpis
    .flatMap((kpi): ForecastRow[] => {
      const row = unit === null ? kpi : kpi.departments.find((d) => d.departmentId === unit);
      if (!row || row.year.value === null) {
        return [];
      }
      return [{ kpi, forecast: forecast(row, kpi, plan.year, scope, clock) }];
    })
    .sort(
      (a, b) => (a.forecast.percent ?? Number.MAX_VALUE) - (b.forecast.percent ?? Number.MAX_VALUE),
    );
}
