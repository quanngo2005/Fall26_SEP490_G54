import { AdjustCell } from './adjust-grid.component';

export const MINUS = '−';
/** Room behind the longest bar, in % of the track. */
const TRACK = 97;

type TextTone = Extract<AdjustCell, { kind: 'text' }>['tone'];

export const textCell = (text: string, tone?: TextTone): AdjustCell => ({
  kind: 'text',
  text,
  tone,
});

export interface BarValues {
  readonly actual: number;
  /** Null draws no bars: there is nothing to compare yet. */
  readonly forecast: number | null;
  readonly target: number;
  /** The target in effect, marked when it changes. */
  readonly before?: number | null;
  /** The secondary target, drawn behind the primary one. */
  readonly extra?: number;
  /** The longest value of the rows compared with each other. */
  readonly longest: number;
}

export function barsCell(v: BarValues): AdjustCell | undefined {
  const track = Math.max(v.longest, v.forecast ?? 0);
  const width = (value: number) => (track > 0 ? (Math.max(0, value) / track) * TRACK : 0);
  return v.forecast === null
    ? undefined
    : {
        kind: 'bars',
        actual: width(v.actual),
        forecast: width(v.forecast),
        target: width(v.target),
        before: v.before === null || v.before === undefined ? null : width(v.before),
        ...(v.extra ? { extra: width(v.extra) } : {}),
      };
}
