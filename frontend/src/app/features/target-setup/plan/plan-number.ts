/**
 * Numbers typed on the year plan: money is typed in the unit the BM picked (D6) and stored in VND; a cell also takes a
 * formula (`=TT26*1,1`, `=CN*30%`, `+10%`). Vietnamese grouping: "." thousands, "," decimals.
 */
import { isMoneyUnit } from './plan-engine';

export type MoneyUnit = 'dong' | 'nghin' | 'trieu' | 'ty';

export const MONEY_UNITS: readonly MoneyUnit[] = ['dong', 'nghin', 'trieu', 'ty'];
export const MONEY_FACTOR: Readonly<Record<MoneyUnit, number>> = {
  dong: 1,
  nghin: 1e3,
  trieu: 1e6,
  ty: 1e9,
};
export const ROUND_STEPS: readonly number[] = [1e6, 1e7, 1e8, 1e9];

/** Raw units per typed unit for a KPI: the money factor for VND, 1 otherwise. */
export const scaleOf = (unit: string, money: MoneyUnit): number =>
  isMoneyUnit(unit) ? MONEY_FACTOR[money] : 1;

const grouping = (digits: number) =>
  new Intl.NumberFormat('vi-VN', { maximumFractionDigits: digits, minimumFractionDigits: 0 });

/** Decimals that hold every VND in the unit the money is typed in. */
const MONEY_DIGITS: Readonly<Record<MoneyUnit, number>> = { dong: 0, nghin: 3, trieu: 6, ty: 9 };

/** The stored value as it is typed in a cell (no unit, never rounded), e.g. 2.681.855 or 4,6. Empty for null. */
export function toInput(value: number | null, unit: string, money: MoneyUnit): string {
  if (value === null) {
    return '';
  }
  return grouping(isMoneyUnit(unit) ? MONEY_DIGITS[money] : 4).format(value / scaleOf(unit, money));
}

/** Decimals shown for a value: tỷ 2, other money and counts 0, points 2, a percentage 1 (2 when under 10). */
export function shownDigits(value: number, unit: string, money: MoneyUnit): number {
  if (isMoneyUnit(unit)) {
    return money === 'ty' ? 2 : 0;
  }
  return unit.includes('%') ? (Math.abs(value) < 10 ? 2 : 1) : /điểm|\//i.test(unit) ? 2 : 0;
}

/** Value as shown in a table (no unit): rounded for reading, but a number that is not 0 never reads "0". */
export function toShown(value: number | null, unit: string, money: MoneyUnit): string {
  if (value === null) {
    return '';
  }
  const text = grouping(shownDigits(value, unit, money)).format(value / scaleOf(unit, money));
  return value !== 0 && /^-?0$/.test(text) ? toInput(value, unit, money) : text;
}

/** The number behind what `toShown` shows, in the unit of the value. */
export function shownValue(value: number, unit: string, money: MoneyUnit): number {
  const scale = scaleOf(unit, money);
  const f = 10 ** shownDigits(value, unit, money);
  return (Math.round((value / scale) * f) / f) * scale;
}

/** Catalogue units written in full, by their key in `targetPlan.units`. */
const UNIT_KEYS = {
  TK: 'accounts',
  KH: 'customers',
  HĐ: 'contracts',
  QR: 'qrCodes',
  'điểm/5': 'pointsOf5',
  điểm: 'points',
  'SP/KH': 'productsPerCustomer',
  thẻ: 'cards',
  vụ: 'cases',
} as const;

/** The unit in words: "triệu đồng" for money, "tài khoản" for TK; any other unit as the catalogue has it. */
export function unitName(
  unit: string,
  money: MoneyUnit,
  text: {
    money: Record<MoneyUnit, string>;
    units: Record<(typeof UNIT_KEYS)[keyof typeof UNIT_KEYS], string>;
  },
): string {
  if (isMoneyUnit(unit)) {
    return text.money[money];
  }
  const key = (UNIT_KEYS as Partial<Record<string, (typeof UNIT_KEYS)[keyof typeof UNIT_KEYS]>>)[
    unit.trim()
  ];
  return key ? text.units[key] : unit;
}

/** Accounts, cards, customers...: things that are counted, never by halves. */
const isCounted = (unit: string): boolean => !isMoneyUnit(unit) && !shownDigits(1, unit, 'trieu');

/** What a formula gives, as a whole number where things are counted. */
export const wholeNumber = (value: number, unit: string): number =>
  isCounted(unit) ? Math.round(value) : value;

/**
 * Typed text to a raw value: null when empty, undefined when unreadable, negative or half a thing that is counted.
 * "4.5" cannot be grouped thousands: it is 4,5 where decimals are shown and unreadable elsewhere, never 45.
 */
export function fromInput(text: string, unit: string, money: MoneyUnit): number | null | undefined {
  const typed = text.trim();
  if (typed === '') {
    return null;
  }
  const decimalPoint = /^\d*\.\d{1,2}$/.test(typed);
  if (decimalPoint && !shownDigits(1, unit, money)) {
    return undefined;
  }
  const n = Number(decimalPoint ? typed : typed.replace(/\./g, '').replace(',', '.'));
  if (!Number.isFinite(n) || n < 0 || (isCounted(unit) && !Number.isInteger(n))) {
    return undefined;
  }
  const scaled = n * scaleOf(unit, money);
  return isMoneyUnit(unit) ? Math.round(scaled) : Math.round(scaled * 1e4) / 1e4;
}

const MAX_OF_UNIT: Readonly<Partial<Record<string, number>>> = { '%': 100, 'điểm/5': 5 };

/** The highest target the unit allows when the value is above it, else null. */
export function maxExceeded(value: number | null, unit: string): number | null {
  const max = MAX_OF_UNIT[unit.trim()];
  return max !== undefined && value !== null && value > max ? max : null;
}

export const isFormula = (text: string): boolean =>
  /^\s*=/.test(text) || /^\s*[+-]\s*\d+([.,]\d+)?\s*%\s*$/.test(text);

export type FormulaResult =
  | { value: number }
  | { error: 'unknownName' | 'missingValue' | 'syntax' | 'invalid'; name?: string };

/**
 * Evaluates a formula. Names (`TT26`, `MT26`, `CN`, `NAM`…) come from `vars` in raw units and are converted to the
 * typed unit, so `=TT26+500` adds 500 triệu when money is typed in triệu. `+10%` is `=TT26*(1+10%)`.
 */
export function evaluate(
  text: string,
  vars: Readonly<Record<string, number | null>>,
  scale: number,
): FormulaResult {
  let expr = text.trim();
  if (!expr.startsWith('=')) {
    expr = `=TT26*(1${expr.replace(/\s/g, '')})`;
  }
  expr = expr.slice(1).toUpperCase().replace(/,/g, '.');
  const state: { failure: FormulaResult | null } = { failure: null };
  expr = expr.replace(/[A-Z][A-Z0-9]*/g, (name) => {
    if (!(name in vars)) {
      state.failure ??= { error: 'unknownName', name };
      return '0';
    }
    const value = vars[name];
    if (value === null || value === undefined) {
      state.failure ??= { error: 'missingValue', name };
      return '0';
    }
    return `(${(value / scale).toFixed(8)})`;
  });
  expr = expr.replace(/(\d+(?:\.\d+)?)\s*%/g, '($1/100)');
  if (state.failure) {
    return state.failure;
  }
  const result = calculate(expr);
  if (result === null) {
    return { error: 'syntax' };
  }
  if (!Number.isFinite(result) || result < 0) {
    return { error: 'invalid' };
  }
  const shown = Math.round(result * 1e4) / 1e4;
  return { value: scale > 1 ? Math.round(shown * scale) : shown };
}

/** Arithmetic only (+ - * / and brackets), parsed by hand: no `eval` / `Function`. */
function calculate(expr: string): number | null {
  const tokens = expr.match(/\d+(?:\.\d+)?|[()+\-*/]/g);
  if (!tokens || tokens.join('') !== expr.replace(/\s/g, '')) {
    return null;
  }
  let i = 0;
  const peek = () => tokens[i];
  const factor = (): number | null => {
    const t = tokens[i++];
    if (t === '-') {
      const v = factor();
      return v === null ? null : -v;
    }
    if (t === '(') {
      const v = additive();
      return tokens[i++] === ')' ? v : null;
    }
    return t !== undefined && /^\d/.test(t) ? Number(t) : null;
  };
  const term = (): number | null => {
    let v = factor();
    while (v !== null && (peek() === '*' || peek() === '/')) {
      const op = tokens[i++];
      const r = factor();
      if (r === null) {
        return null;
      }
      v = op === '*' ? v * r : v / r;
    }
    return v;
  };
  const additive = (): number | null => {
    let v = term();
    while (v !== null && (peek() === '+' || peek() === '-')) {
      const op = tokens[i++];
      const r = term();
      if (r === null) {
        return null;
      }
      v = op === '+' ? v + r : v - r;
    }
    return v;
  };
  const value = additive();
  return i === tokens.length ? value : null;
}

/** Change of `now` against `base` in percent; null without a positive base. */
export const pctOf = (now: number | null, base: number | null): number | null =>
  now === null || base === null || !(base > 0) ? null : (now / base - 1) * 100;

const percentNumber = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 1 });

/** A percentage with at most one decimal, "—" without a number. */
export const percentText = (value: number | null): string =>
  value === null ? '—' : `${percentNumber.format(value)}%`;

/** Name of a period code: "Quý 4/2026" for 2026-Q4, "Tháng 3/2026" for 2026-M03, a year as it is. */
export function periodName(code: string, names: { quarterN: string; monthN: string }): string {
  const [, year, quarter, month] = /^(\d{4})(?:-Q(\d)|-M?(\d{1,2}))?$/.exec(code) ?? [];
  if (!quarter && !month) {
    return code;
  }
  return `${quarter ? names.quarterN.replace('{n}', quarter) : names.monthN.replace('{n}', `${+month}`)}/${year}`;
}
