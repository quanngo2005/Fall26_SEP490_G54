/**
 * Where a person ends up on a KPI before and after targets move. The forecast stays what they can do now: it does not
 * grow because their target does.
 */
import { EmployeeNumbers } from '../../../core/target-change.models';
import { PlanDirection } from '../../../core/target-plan.models';
import { Clock, forecast, Level, monthResult, Scope } from '../plan/progress/plan-forecast';
import { rowOf } from '../plan/progress/progress-people';

export interface Outlook {
  readonly target: number;
  readonly actual: number;
  /** At the end of the period; null for someone without a result yet. */
  readonly value: number | null;
  /** Average of the last 3 finished months. */
  readonly speed: number | null;
}

export interface Rate {
  readonly percent: number | null;
  readonly level: Level | null;
}

interface KpiKind {
  readonly unit: string;
  readonly direction: PlanDirection;
}

export const total = (values: readonly (number | null)[]): number =>
  values.reduce<number>((sum, v) => sum + (v ?? 0), 0);

export function outlookOf(
  kpi: KpiKind,
  person: EmployeeNumbers | undefined,
  year: number,
  scope: Scope,
  clock: Clock,
): Outlook {
  if (!person || person.year === null) {
    return { target: 0, actual: 0, value: null, speed: null };
  }
  const row = rowOf(
    {
      target: person.year,
      targetQuarters: person.quarters,
      targetMonths: person.months,
      actualMonths: person.actuals,
    },
    year,
    clock.done + (clock.share > 0 ? 1 : 0),
  );
  const f = forecast(row, { ...kpi, aggregationType: 'SUM' }, year, scope, clock);
  // someone new has no finished month to judge by
  const judged =
    total(person.actuals) > 0 || person.months.slice(0, clock.done).some((v) => (v ?? 0) > 0);
  return {
    target: f.target ?? 0,
    actual: f.actual ?? 0,
    value: judged ? f.value : null,
    speed: judged ? f.speed : null,
  };
}

export function addUp(people: readonly Outlook[]): Outlook {
  const known = people.filter((p) => p.value !== null);
  return {
    target: total(people.map((p) => p.target)),
    actual: total(people.map((p) => p.actual)),
    value: known.length ? total(known.map((p) => p.value)) : null,
    // no month is finished in January, so nobody has a speed yet
    speed: known.some((p) => p.speed !== null) ? total(known.map((p) => p.speed)) : null,
  };
}

/** The forecast against a target, with the levels of the progress page. */
export function rateOf(kpi: KpiKind, target: number, value: number | null): Rate {
  if (value === null || target <= 0) {
    return { percent: null, level: null };
  }
  const { percent, level } = monthResult(
    { ...kpi, aggregationType: 'SUM' },
    { month: 0, state: 'ahead', plan: target, actual: null, expected: value },
  );
  return { percent, level };
}

/** Asks less than `than`: lower where more is better, higher where less is better. */
export const isEasier = (direction: PlanDirection, value: number, than: number): boolean =>
  direction === 'HIGHER_BETTER' ? value < than : direction === 'LOWER_BETTER' && value > than;

export const isMet = (rate: Rate): boolean => rate.level === 'met' || rate.level === 'high';
