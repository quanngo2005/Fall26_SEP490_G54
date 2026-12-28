/**
 * Numbers are typed the way they are shown, rounded. What the rounding hides (a balance half way through a quarter) must
 * not keep them from adding up: it is no gap on screen, and goes to the largest part when they are saved.
 */
import { shownValue } from '../plan/plan-number';
import { total } from './outlook';

/** Decimals the server keeps. */
const EXACT = 1e4;
const EPSILON = 1e-6;

const hidden = (values: readonly number[], unit: string): number =>
  total(values.map((v) => Math.abs(v - shownValue(v, unit, 'trieu'))));

/** `wholes` less their `parts`: below 0 when too much is given, 0 when only rounding is between them. */
export function leftOf(wholes: readonly number[], parts: readonly number[], unit: string): number {
  const left = total(wholes) - total(parts);
  return Math.abs(left) <= hidden([...wholes, ...parts], unit) + EPSILON ? 0 : left;
}

/** The parts of `whole` as they are saved: to the decimals of the server, what rounding left over on the largest. */
export function settled(whole: number, parts: readonly number[]): number[] {
  const exact = parts.map((v) => Math.round(v * EXACT));
  const largest = exact.indexOf(Math.max(...exact));
  const rest = Math.round(whole * EXACT) - total(exact);
  return exact.map((v, i) => (i === largest ? v + rest : v) / EXACT);
}
