/**
 * The people behind a year plan: how much each of them (or each department of the branch) brings to a KPI, and how far
 * the secondary targets are. There is one actual per employee and KPI: it fills the target first, only what is over it
 * counts for the secondary target.
 */
import { PlanEmployee, PlanKpi, YearPlan } from '../../../../core/target-plan.models';
import {
  Clock,
  Forecast,
  forecast,
  isAdditive,
  Level,
  monthPlan,
  NEAR_PERCENT,
  Row,
  Scope,
  shownGap,
} from './plan-forecast';

export interface Person {
  readonly id: string;
  readonly name: string;
  readonly kpiId: string;
  readonly departmentId: string;
  readonly forecast: Forecast;
  /** The secondary target in the scope, 0 without one. */
  readonly secondary: number;
}

/** A department or an employee with its part of the actual, in % with one decimal (null while there is none). */
export interface Share {
  readonly id: string;
  readonly name: string;
  readonly forecast: Forecast;
  readonly percent: number | null;
}

export interface SecondaryLine {
  readonly kpi: PlanKpi;
  readonly departmentId: string;
  readonly target: number;
  readonly done: number;
  /** Null while there is no forecast. */
  readonly expected: number | null;
  readonly percent: number | null;
  readonly level: Level | null;
  readonly people: readonly {
    readonly id: string;
    readonly name: string;
    readonly target: number;
    readonly done: number;
  }[];
}

const QUARTER = 3;

const total = (values: readonly (number | null)[]): number =>
  values.reduce<number>((sum, v) => sum + (v ?? 0), 0);

/**
 * An employee's numbers in the form of a plan row. Of a total (`adds`) one of the `begun` months without a result counts as
 * 0; a balance is the last one read.
 */
export function rowOf(
  employee: Pick<PlanEmployee, 'target' | 'targetQuarters' | 'targetMonths' | 'actualMonths'>,
  year: number,
  begun: number,
  adds = true,
): Row {
  const actualMonths = employee.actualMonths.map((v, i) => v ?? (adds && i < begun ? 0 : null));
  const made = (months: readonly (number | null)[]) =>
    adds ? total(months) : (months.filter((v) => v !== null).at(-1) ?? null);
  const value = (v: number | null) => ({ value: v, source: null });
  return {
    year: value(employee.target),
    quarters: employee.targetQuarters.map(value),
    months: employee.targetMonths.map(value),
    progress: {
      year,
      target: employee.target,
      actual: made(actualMonths),
      actualQuarters: [0, 1, 2, 3].map((q) =>
        made(actualMonths.slice(q * QUARTER, (q + 1) * QUARTER)),
      ),
      targetQuarters: employee.targetQuarters,
      actualMonths,
    },
  };
}

export function peopleOf(
  plan: YearPlan,
  employees: readonly PlanEmployee[],
  scope: Scope,
  clock: Clock,
): Person[] {
  const kpis = new Map(plan.kpis.map((k) => [k.kpiId, k]));
  // before the first result of a KPI nobody is at 0: there is nothing to say yet
  const measured = new Set(
    employees.filter((e) => e.actualMonths.some((v) => v !== null)).map((e) => e.kpiId),
  );
  const begun = clock.done + (clock.share > 0 ? 1 : 0);
  return employees.flatMap((e): Person[] => {
    const kpi = kpis.get(e.kpiId);
    const department = kpi?.departments.find((d) => d.departmentId === e.departmentId);
    return kpi
      ? [
          {
            id: e.employeeId,
            name: e.employeeName,
            kpiId: e.kpiId,
            departmentId: e.departmentId,
            forecast: forecast(
              rowOf(e, plan.year, measured.has(e.kpiId) ? begun : 0, isAdditive(kpi)),
              kpi,
              plan.year,
              scope,
              clock,
              department && monthPlan(department, kpi, plan.year),
            ),
            secondary: (scope === 0 ? e.secondary?.year : e.secondary?.quarters[scope - 1]) ?? 0,
          },
        ]
      : [];
  });
}

/** The largest part first; the parts add up to exactly 100%. */
export function sharesOf(
  items: readonly { readonly id: string; readonly name: string; readonly forecast: Forecast }[],
): Share[] {
  const sorted = [...items].sort((a, b) => (b.forecast.actual ?? 0) - (a.forecast.actual ?? 0));
  const all = total(sorted.map((i) => i.forecast.actual));
  if (all <= 0) {
    return sorted.map(({ id, name, forecast: f }) => ({ id, name, forecast: f, percent: null }));
  }
  const exact = sorted.map((i) => ((i.forecast.actual ?? 0) / all) * 1000);
  const tenths = exact.map(Math.floor);
  const byRest = exact.map((v, i) => [v - tenths[i], i]).sort((a, b) => b[0] - a[0]);
  for (const [, i] of byRest.slice(0, 1000 - total(tenths))) {
    tenths[i]++;
  }
  return sorted.map(({ id, name, forecast: f }, i) => ({
    id,
    name,
    forecast: f,
    percent: tenths[i] / 10,
  }));
}

/** Secondary targets by department and KPI, the worst forecast first. */
export function secondaryOf(plan: YearPlan, people: readonly Person[]): SecondaryLine[] {
  const over = (value: number | null, p: Person) =>
    Math.min(p.secondary, Math.max(0, (value ?? 0) - (p.forecast.target ?? 0)));
  return plan.kpis
    .flatMap((kpi) =>
      plan.departments.flatMap((d): SecondaryLine[] => {
        const given = people.filter(
          (p) => p.kpiId === kpi.kpiId && p.departmentId === d.id && p.secondary > 0,
        );
        if (!given.length) {
          return [];
        }
        const target = total(given.map((p) => p.secondary));
        const known = given.some((p) => p.forecast.value !== null);
        const expected = known ? total(given.map((p) => over(p.forecast.value, p))) : null;
        const percent =
          expected === null
            ? null
            : shownGap(expected, target, kpi.unit) === 0
              ? 100
              : (expected / target) * 100;
        return [
          {
            kpi,
            departmentId: d.id,
            target,
            done: total(given.map((p) => over(p.forecast.actual, p))),
            expected,
            percent,
            level:
              percent === null
                ? null
                : percent >= 100
                  ? 'met'
                  : percent >= NEAR_PERCENT
                    ? 'short'
                    : 'far',
            people: given.map((p) => ({
              id: p.id,
              name: p.name,
              target: p.secondary,
              done: over(p.forecast.actual, p),
            })),
          },
        ];
      }),
    )
    .sort((a, b) => (a.percent ?? 0) - (b.percent ?? 0));
}
