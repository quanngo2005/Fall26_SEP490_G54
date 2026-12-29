/** Geometry of the monthly chart of one KPI: x and y in % of the plot, y from the top. */
import { scaleOf, shownDigits } from '../plan-number';
import { Forecast, isAdditive, ForecastRow, MonthPoint } from './plan-forecast';

export interface ChartPoint {
  readonly x: number;
  readonly y: number;
}

export type TagKind = 'target' | 'forecast';

export interface ProgressChart {
  readonly grid: readonly { readonly value: number; readonly y: number }[];
  /** Lines of the monthly target, of the results and of the forecast that runs on from them. */
  readonly target: string;
  readonly actual: string;
  readonly forecast: string;
  readonly actualArea: string;
  readonly forecastArea: string;
  readonly dots: readonly (ChartPoint & { readonly ahead: boolean })[];
  /** The last finished month; null before the first and once the period is over. */
  readonly today: number | null;
  /** Where the lines end on the right; empty names are not drawn. */
  readonly tags: readonly { readonly kind: TagKind; readonly y: number }[];
  /** Where the tags stand. */
  readonly end: number;
}

const GRID_LINES = 6;
const ROOM_BELOW = 0.45;
const ROOM_ABOVE = 0.22;
/** Least distance of two tags. */
const TAG_GAP = 10;

const line = (points: readonly ChartPoint[]): string =>
  points.map((p, i) => `${i ? 'L' : 'M'}${p.x.toFixed(2)} ${p.y.toFixed(2)}`).join('');

const area = (points: readonly ChartPoint[]): string =>
  points.length > 1
    ? `${line(points)}L${points[points.length - 1].x.toFixed(2)} 100L${points[0].x.toFixed(2)} 100Z`
    : '';

/** A round step that gives at most 6 lines and no label twice. */
function gridStep(range: number, least: number): number {
  const power = 10 ** Math.floor(Math.log10(range / GRID_LINES));
  const step = [1, 2, 2.5, 5, 10].map((f) => f * power).find((s) => range / s <= GRID_LINES);
  return Math.max(step ?? range, least);
}

export function progressChart(row: ForecastRow): ProgressChart | null {
  const { months, value }: Forecast = row.forecast;
  if (value === null) {
    return null;
  }
  const adds = isAdditive(row.kpi);
  const x = (i: number) => ((i + 0.5) / months.length) * 100;
  // a month without a result adds nothing to a total, but is no level of 0
  const reached = (m: MonthPoint) => m.expected ?? (adds ? 0 : null);
  const all = months.flatMap((m) => [m.plan, reached(m)]).filter((v): v is number => v !== null);
  const top = Math.max(...all);
  const bottom = Math.min(...all);
  const spread = top - bottom || Math.abs(top) || 1;
  const low = Math.max(0, bottom - spread * ROOM_BELOW);
  const high = top + spread * ROOM_ABOVE;
  const y = (v: number) => (1 - (v - low) / (high - low)) * 100;

  const points = months.flatMap((m, i) => {
    const v = reached(m);
    return v === null ? [] : [{ x: x(i), y: y(v), ahead: m.state !== 'done' }];
  });
  const plan = months.flatMap((m, i) => (m.plan === null ? [] : [{ x: x(i), y: y(m.plan) }]));
  const done = points.filter((p) => !p.ahead);
  const last = done[done.length - 1];
  const ahead = points.filter((p) => p.ahead);
  const onwards = ahead.length && last ? [last, ...ahead] : ahead;
  const finish = points[points.length - 1];

  const { unit } = row.kpi;
  const step = gridStep(high - low, scaleOf(unit, 'trieu') / 10 ** shownDigits(top, unit, 'trieu'));
  const from = Math.ceil(low / step - 1e-9);
  return {
    grid: Array.from({ length: Math.floor(high / step) - from + 1 }, (_, i) => ({
      value: (from + i) * step,
      y: y((from + i) * step),
    })),
    target: line(plan),
    actual: line(done),
    forecast: line(onwards),
    actualArea: area(done),
    forecastArea: area(onwards),
    dots: points,
    today: last && ahead.length ? last.x : null,
    tags: apart([
      ...(plan.length ? [{ kind: 'target' as const, y: plan[plan.length - 1].y }] : []),
      ...(finish ? [{ kind: 'forecast' as const, y: finish.y }] : []),
    ]),
    end: x(months.length - 1),
  };
}

/** Moves two tags that would cover each other apart, inside the plot. */
function apart(
  tags: readonly { readonly kind: TagKind; readonly y: number }[],
): ProgressChart['tags'] {
  const [a, b] = [...tags].sort((s, t) => s.y - t.y);
  if (!b || b.y - a.y >= TAG_GAP) {
    return tags;
  }
  const middle = Math.min((a.y + b.y) / 2, 100 - TAG_GAP);
  return [
    { ...a, y: middle - TAG_GAP / 2 },
    { ...b, y: middle + TAG_GAP / 2 },
  ];
}
