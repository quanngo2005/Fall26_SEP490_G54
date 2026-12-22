/** Geometry of the two charts of the plan completion panel (plain SVG). */

export interface Point {
  x: number;
  y: number;
}

/** Drawing area of the running-total chart, in its own SVG units. */
export const TREND = {
  width: 706,
  height: 206,
  left: 42,
  right: 694,
  top: 10,
  bottom: 178,
} as const;
const TREND_MAX = 104;

/** Where the end of a month sits when the chart shows `months` months. */
export const trendX = (month: number, months: number): number =>
  TREND.left + ((TREND.right - TREND.left) * month) / months;

export const trendY = (percent: number): number =>
  TREND.bottom - ((TREND.bottom - TREND.top) * percent) / TREND_MAX;

const n = (value: number): string => `${Math.round(value * 100) / 100}`;

/** Smooth line through the points that never goes past one of them (monotone cubic); x must increase. */
export function smoothPath(points: readonly Point[]): string {
  if (points.length < 2) {
    return '';
  }
  const slopes = points.slice(1).map((p, i) => (p.y - points[i].y) / (p.x - points[i].x));
  const tangents = points.map((_, i) => {
    const before = slopes[i - 1];
    const after = slopes[i];
    if (before === undefined || after === undefined) {
      return before ?? after;
    }
    return before * after <= 0 ? 0 : (2 * before * after) / (before + after);
  });
  return points.slice(1).reduce(
    (path, p, i) => {
      const from = points[i];
      const third = (p.x - from.x) / 3;
      return (
        path +
        `C${n(from.x + third)} ${n(from.y + tangents[i] * third)}` +
        ` ${n(p.x - third)} ${n(p.y - tangents[i + 1] * third)} ${n(p.x)} ${n(p.y)}`
      );
    },
    `M${n(points[0].x)} ${n(points[0].y)}`,
  );
}

const CENTER = 84;
const OUTER = 84;
const INNER = 65;
/** Half of the gap between two slices. */
const GAP = 1.5;

/** One ring path per value, in order from the top; an empty string for a zero. */
export function ringPaths(values: readonly number[]): string[] {
  const total = values.reduce((sum, v) => sum + v, 0);
  const at = (radius: number, angle: number): string =>
    `${n(CENTER + radius * Math.cos(angle))} ${n(CENTER + radius * Math.sin(angle))}`;
  let start = -Math.PI / 2;
  return values.map((value) => {
    if (value <= 0) {
      return '';
    }
    if (value === total) {
      // a full circle needs two arcs each way
      const circle = (r: number): string =>
        `M${CENTER} ${CENTER - r}A${r} ${r} 0 1 1 ${CENTER} ${CENTER + r}A${r} ${r} 0 1 1 ${CENTER} ${CENTER - r}Z`;
      return circle(OUTER) + circle(INNER);
    }
    const from = start;
    const to = start + (2 * Math.PI * value) / total;
    start = to;
    // measured without the gap: a slice of exactly one half is drawn as the short way round
    const large = to - from - (2 * GAP) / OUTER > Math.PI ? 1 : 0;
    return (
      `M${at(OUTER, from + GAP / OUTER)}` +
      `A${OUTER} ${OUTER} 0 ${large} 1 ${at(OUTER, to - GAP / OUTER)}` +
      `L${at(INNER, to - GAP / INNER)}` +
      `A${INNER} ${INNER} 0 ${large} 0 ${at(INNER, from + GAP / INNER)}Z`
    );
  });
}
