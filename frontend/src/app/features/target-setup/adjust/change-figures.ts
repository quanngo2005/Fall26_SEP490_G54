/** What a change of targets does to the people of a KPI: numbers and rates before and after, never stored. */
import { AdjustKpi, TargetChangeKind } from '../../../core/target-change.models';
import { Clock, percentOf, Scope } from '../plan/progress/plan-forecast';
import { leftOf } from './rounding';
import { addUp, isEasier, Outlook, outlookOf, paceOf, Rate, rateOf, total } from './outlook';

/** The period changed: `index` is a month (0-11) for `MONTH`, a quarter (0-3) otherwise. */
export interface ChangeScope {
  readonly kind: TargetChangeKind;
  readonly index: number;
  readonly year: number;
  readonly clock: Clock;
}

export interface ChangeLine {
  readonly id: string;
  readonly from: number;
  readonly to: number;
}

export interface Figures {
  readonly from: number;
  readonly to: number;
  /** Done in the period so far; null before it starts. */
  readonly actual: number | null;
  /** The period against the old and the new number. */
  readonly before: Rate;
  readonly after: Rate;
  /** The year of someone whose month changes; the primary target of the quarter behind a secondary one. */
  readonly outlook: Outlook;
  /** How much of the new secondary target the forecast reaches; null without a forecast. */
  readonly covered: number | null;
  /** Gets the level of an average or ratio KPI for the first time: there is no number before it. */
  readonly first?: boolean;
}

const NOTHING: Outlook = { target: 0, actual: 0, value: null, speed: null };
const NO_RATE: Rate = { percent: null, level: null };

export function figuresOf(scope: ChangeScope, kpi: AdjustKpi, line: ChangeLine): Figures {
  const person = kpi.people.find((p) => p.employeeId === line.id);
  if (scope.kind === 'SECONDARY') {
    const quarter = (scope.index + 1) as Scope;
    const outlook = outlookOf(kpi, person, scope.year, quarter, scope.clock, paceOf(kpi.people));
    return secondary(kpi, line, outlook, coveredBy(line.to, outlook));
  }
  const actual =
    (scope.kind === 'MONTH' ? person?.actuals : person?.quarterActuals)?.[scope.index] ?? null;
  const outlook =
    scope.kind === 'MONTH'
      ? outlookOf(kpi, person, scope.year, 0, scope.clock, paceOf(kpi.people))
      : NOTHING;
  const figures = { ...rates(kpi, line, actual), outlook, covered: null };
  return scope.kind === 'RATIO' && isFirst(kpi, line)
    ? { ...figures, before: NO_RATE, after: line.to ? figures.after : NO_RATE, first: true }
    : figures;
}

/** Someone new has no level of an average or ratio yet, only 0. */
export function isFirst(kpi: AdjustKpi, line: ChangeLine): boolean {
  const person = kpi.people.find((p) => p.employeeId === line.id);
  return line.from === 0 && (kpi.direction === 'HIGHER_BETTER' || (person?.year ?? null) === null);
}

/** The new level is easier than the department's, and was not so before: the branch manager decides. */
export function needsBranch(kpi: AdjustKpi, line: ChangeLine, quarter: number): boolean {
  return (
    line.to !== line.from &&
    isEasier(kpi.direction, line.to, levelOf(kpi, quarter)) &&
    (isFirst(kpi, line) || isEasier(kpi.direction, line.to, line.from))
  );
}

/** The department: the sum of its people, or its own level for an average or ratio. */
export function totalOf(scope: ChangeScope, kpi: AdjustKpi, people: readonly Figures[]): Figures {
  const known = people.flatMap((p) => (p.actual === null ? [] : [p.actual]));
  if (scope.kind === 'RATIO') {
    const level = levelOf(kpi, scope.index);
    const mean = known.length ? total(known) / known.length : null;
    return { ...rates(kpi, { from: level, to: level }, mean), outlook: NOTHING, covered: null };
  }
  const line = { from: total(people.map((p) => p.from)), to: total(people.map((p) => p.to)) };
  const outlook = addUp(people.map((p) => p.outlook));
  if (scope.kind === 'SECONDARY') {
    const covered = people.some((p) => p.covered !== null) ? people.map((p) => p.covered) : null;
    return secondary(kpi, line, outlook, covered && total(covered));
  }
  return { ...rates(kpi, line, known.length ? total(known) : null), outlook, covered: null };
}

/** What moves between people and is not taken yet, or taken too much (below 0). */
export function leftOver(kpi: AdjustKpi, lines: readonly ChangeLine[]): number {
  const changed = lines.filter((l) => l.from !== l.to);
  return leftOf(
    changed.map((l) => l.from),
    changed.map((l) => l.to),
    kpi.unit,
  );
}

/** The level the department has to reach in a quarter. */
export const levelOf = (kpi: AdjustKpi, quarter: number): number =>
  kpi.quarters[quarter] ?? kpi.year ?? 0;

const coveredBy = (target: number, outlook: Outlook): number | null =>
  outlook.value === null ? null : Math.min(target, Math.max(0, outlook.value - outlook.target));

function secondary(
  kpi: AdjustKpi,
  line: Pick<ChangeLine, 'from' | 'to'>,
  outlook: Outlook,
  covered: number | null,
): Figures {
  const rate = rateOf(kpi, outlook.target, outlook.value);
  return {
    from: line.from,
    to: line.to,
    actual: outlook.actual,
    before: rate,
    after: rate,
    outlook,
    covered,
  };
}

function rates(
  kpi: AdjustKpi,
  line: Pick<ChangeLine, 'from' | 'to'>,
  actual: number | null,
): Omit<Figures, 'outlook' | 'covered'> {
  return {
    from: line.from,
    to: line.to,
    actual,
    before: rateOf(kpi, line.from, actual),
    after: rateOf(kpi, line.to, actual),
  };
}

/** Points between two rates as they are shown (one decimal). */
export function pointsBetween(before: Rate, after: Rate): number | null {
  const shown = (v: number) => Math.floor(v * 10 + 1e-6) / 10;
  return before.percent === null || after.percent === null
    ? null
    : Math.round((shown(after.percent) - shown(before.percent)) * 10) / 10;
}

/** The secondary target the forecast reaches, in %. */
export const coveredRate = (f: Figures): number | null =>
  f.covered === null || f.to <= 0 ? null : percentOf('HIGHER_BETTER', f.to, f.covered);
