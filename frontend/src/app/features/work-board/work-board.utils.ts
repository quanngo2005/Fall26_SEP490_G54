const BUSINESS_TIME_ZONE = 'Asia/Ho_Chi_Minh';
const MS_PER_DAY = 86_400_000;

export interface BusinessClock {
  /** Business-day date `YYYY-MM-DD` in Vietnam time (UTC+7), like the overdue job on the server. */
  date: string;
  minutesOfDay: number;
}

export function businessClock(now: Date): BusinessClock {
  const parts = new Intl.DateTimeFormat('en-GB', {
    timeZone: BUSINESS_TIME_ZONE,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(now);
  const part = (type: Intl.DateTimeFormatPartTypes): string =>
    parts.find((candidate) => candidate.type === type)?.value ?? '00';
  return {
    date: `${part('year')}-${part('month')}-${part('day')}`,
    minutesOfDay: Number(part('hour')) * 60 + Number(part('minute')),
  };
}

/** Whole days since the epoch for a `YYYY-MM-DD` date. */
function dayNumber(date: string): number {
  const [year, month, day] = date.split('-').map(Number);
  return Math.floor(Date.UTC(year, month - 1, day) / MS_PER_DAY);
}

/** Days past `plannedEndDate` as of `today`; 0 when not late or without a deadline. */
export function daysOverdue(plannedEndDate: string | null, today: string): number {
  return plannedEndDate ? Math.max(0, dayNumber(today) - dayNumber(plannedEndDate)) : 0;
}

/** Local `Date` for a date-only value, so it formats without a time zone shift. */
export function dateOnly(value: string): Date {
  const [year, month, day] = value.split('-').map(Number);
  return new Date(year, month - 1, day);
}
