import {
  EmployeePeriod,
  EmployeePeriodInfo,
  EmployeePeriodResult,
} from '../../../core/employee-plan.models';
import { SalesKpiStatus } from '../../../core/sales-dashboard.models';

export interface Progress {
  /** Actual ÷ plan, in %, or null without a plan. */
  readonly pct: number | null;
  /** (Actual − expected) ÷ plan at the closed cutoff, in points, or null. */
  readonly gap: number | null;
}

export interface PeriodClock {
  /** Working days that are over; today is never one of them. */
  readonly day: number;
  readonly days: number;
  /** Standard progress (tiến độ chuẩn): day ÷ days, in %. */
  readonly standard: number;
  readonly left: number;
}

export function dateOf(iso: string): Date {
  return new Date(`${iso}T00:00:00`);
}

export function clockOf({ closedDays: day, workingDays: days }: EmployeePeriod): PeriodClock {
  return { day, days, standard: days ? Math.round((day / days) * 100) : 0, left: days - day };
}

/** Percentages of a row; its status comes from the API, so every screen shows the same one. */
export function progressOf(
  target: number | null,
  actual: number | null,
  result?: EmployeePeriodResult,
): Progress {
  if (!target) {
    return { pct: null, gap: null };
  }
  const closed = result?.closedActual ?? null;
  const expected = result?.expected ?? null;
  return {
    pct: actual === null ? null : Math.round((actual / target) * 100),
    gap:
      closed === null || expected === null
        ? null
        : Math.round(((closed - expected) / target) * 100),
  };
}

/** True when the status counts as "on track" for the employee count of a KPI row. */
export function onTrack(status: SalesKpiStatus): boolean {
  return status === 'MET' || status === 'ON_TRACK';
}

/** Position of today on a chart of `count` points (months of a year or quarter, weeks of a month), or null. */
export function todayPosition(
  period: EmployeePeriodInfo,
  today: string,
  count: number,
): number | null {
  const now = dateOf(today);
  const start = dateOf(period.startDate);
  if (now < start || now > dateOf(period.endDate)) {
    return null;
  }
  if (period.code.startsWith('M')) {
    return Math.min(count, (now.getDate() - 1) / 7);
  }
  const month = now.getMonth() - start.getMonth();
  const daysInMonth = new Date(now.getFullYear(), now.getMonth() + 1, 0).getDate();
  return month + now.getDate() / daysInMonth;
}

/** Code, start and end of a quarter (Q1..Q4) or month (M1..M12) of a year. */
export function periodRange(year: number, code: string): { start: string; end: string } {
  const n = Number(code.slice(1));
  const first = code.startsWith('Q') ? (n - 1) * 3 : n - 1;
  const last = code.startsWith('Q') ? first + 2 : first;
  const pad = (v: number) => `${v}`.padStart(2, '0');
  const endDay = new Date(year, last + 1, 0).getDate();
  return { start: `${year}-${pad(first + 1)}-01`, end: `${year}-${pad(last + 1)}-${pad(endDay)}` };
}

export function stateOf(start: string, end: string, today: string): EmployeePeriodInfo['state'] {
  return today > end ? 'ENDED' : today < start ? 'UPCOMING' : 'CURRENT';
}
