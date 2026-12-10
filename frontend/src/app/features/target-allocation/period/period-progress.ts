import { EmployeePeriodInfo, EmployeePeriodKpi } from '../../../core/employee-plan.models';

/** Same rule as "my targets" (MyTargetsService): % of the plan reached against the share of the period gone by. */
export type PeriodStatus = 'DONE' | 'ON_TRACK' | 'SLOW' | 'AT_RISK' | 'MISSED' | 'NONE';

export interface Progress {
  /** Actual ÷ plan, in %, or null without a plan. */
  readonly pct: number | null;
  /** pct − standard, in points, or null. */
  readonly gap: number | null;
  readonly status: PeriodStatus;
}

export interface PeriodClock {
  /** Days gone by, today included (0 before the start, all days once ended). */
  readonly day: number;
  readonly days: number;
  /** Standard progress (tiến độ chuẩn): day ÷ days, in %. */
  readonly standard: number;
  readonly left: number;
}

const DAY = 86_400_000;

export function dateOf(iso: string): Date {
  return new Date(`${iso}T00:00:00`);
}

export function clockOf(period: EmployeePeriodInfo, today: string): PeriodClock {
  const start = dateOf(period.startDate).getTime();
  const end = dateOf(period.endDate).getTime();
  const now = dateOf(today).getTime();
  const days = Math.round((end - start) / DAY) + 1;
  const day = Math.min(days, Math.max(0, Math.round((now - start) / DAY) + 1));
  return { day, days, standard: Math.round((day / days) * 100), left: days - day };
}

/** Progress is tracked for additive KPIs where more is better; the others only show the plan and the actual. */
export function tracked(kpi: EmployeePeriodKpi): boolean {
  return kpi.aggregationType === 'SUM' && kpi.direction === 'HIGHER_BETTER';
}

export function progressOf(
  target: number | null,
  actual: number | null,
  clock: PeriodClock,
  state: EmployeePeriodInfo['state'],
  isTracked: boolean,
): Progress {
  const pct = target ? Math.round(((actual ?? 0) / target) * 100) : null;
  if (pct === null || !isTracked || state === 'UPCOMING') {
    return { pct, gap: null, status: 'NONE' };
  }
  if (state === 'ENDED') {
    return { pct, gap: null, status: pct >= 100 ? 'DONE' : 'MISSED' };
  }
  const gap = pct - clock.standard;
  const status = pct >= 100 ? 'DONE' : gap >= 0 ? 'ON_TRACK' : gap >= -10 ? 'SLOW' : 'AT_RISK';
  return { pct, gap, status };
}

/** True when the status counts as "on track" for the employee count of a KPI row. */
export function onTrack(status: PeriodStatus): boolean {
  return status === 'DONE' || status === 'ON_TRACK';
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
