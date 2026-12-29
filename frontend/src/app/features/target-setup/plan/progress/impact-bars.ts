import { ForecastRow, Level } from './plan-forecast';

/** The % achieved of a KPI as a column that starts at 100%; positions in % of the plot height. */
export interface ImpactBar {
  readonly row: ForecastRow;
  readonly level: Level | null;
  /** % achieved minus 100, null without a forecast. */
  readonly over: number | null;
  readonly top: number;
  readonly height: number;
  readonly up: boolean;
  /** Taller than the plot: drawn cut. */
  readonly cut: boolean;
}

export interface ImpactScale {
  readonly up: number;
  readonly down: number;
}

const LEAST_DOWN = 8;
const MOST_DOWN = 30;
const HEADROOM = 1.15;

/** One scale for both directions, so a column that is twice as long is twice as far off. */
export function impactScale(rows: readonly ForecastRow[], up: number): ImpactScale {
  const worst = Math.max(0, ...rows.map((r) => 100 - (r.forecast.percent ?? 100)));
  return { up, down: Math.min(MOST_DOWN, Math.max(LEAST_DOWN, worst * HEADROOM)) };
}

export const heightOf = (value: number, scale: ImpactScale): number =>
  (value / (scale.up + scale.down)) * 100;

/** Best forecast first, worst last. */
export function impactBars(rows: readonly ForecastRow[], scale: ImpactScale): ImpactBar[] {
  const zero = heightOf(scale.up, scale);
  return [...rows].reverse().map((row) => {
    const { percent, level } = row.forecast;
    const over = percent === null ? null : percent - 100;
    const limit = over !== null && over < 0 ? scale.down : scale.up;
    const height = heightOf(Math.min(Math.abs(over ?? 0), limit), scale);
    const up = (over ?? 0) >= 0;
    return {
      row,
      level,
      over,
      up,
      height,
      top: up ? zero - height : zero,
      cut: Math.abs(over ?? 0) > limit,
    };
  });
}
