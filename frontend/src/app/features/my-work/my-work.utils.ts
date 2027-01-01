import { WorkKpiStatus, WorkListItem } from '../../core/work.models';
import { StatusBadgeTone } from '../../shared/ui';

/** The one button of a work, in the list and on the board. */
export type WorkAction = 'fix' | 'resubmit' | 'submit' | 'review' | 'transfer' | 'view';

export interface WorkActionEvent {
  work: WorkListItem;
  action: WorkAction;
}

export const ACTION_ICON: Readonly<Record<WorkAction, string>> = {
  fix: 'pen',
  resubmit: 'send',
  submit: 'send',
  review: 'check',
  transfer: 'swap',
  view: 'eye',
};

export type WorkStateKey =
  'done' | 'verified' | 'stopped' | 'late' | 'fix' | 'new' | 'doing' | 'review';

export const STATE_TONE: Readonly<Record<WorkStateKey, StatusBadgeTone>> = {
  done: 'success',
  verified: 'info',
  stopped: 'neutral',
  late: 'danger',
  fix: 'warning',
  new: 'neutral',
  doing: 'info',
  review: 'warning',
};

export function isClosed(work: WorkListItem): boolean {
  return work.column === 'CLOSED';
}

/** What the signed-in employee can do next with this work; everything else lives in the work panel. */
export function actionOf(work: WorkListItem, me: string | null): WorkAction {
  if (isClosed(work)) return 'view';
  if (work.assigneeEmployeeId !== me) {
    if (work.status === 'SUBMITTED' && work.latestSubmission?.status === 'SUBMITTED')
      return 'review';
    // The server hands over only these; campaign work follows its customer.
    return !work.businessCampaignId && ['NEW', 'IN_PROGRESS'].includes(work.status)
      ? 'transfer'
      : 'view';
  }
  if (work.wrongCode) return 'fix';
  if (work.group === 'FIX') return 'resubmit';
  if (work.column === 'REVIEW') return 'view';
  return work.column === 'NEW' && !work.businessCampaignId ? 'view' : 'submit';
}

/** One label per work: ended, late, to correct, then its progress. */
export function stateOf(
  work: WorkListItem,
  today: string,
): { key: WorkStateKey; tone: StatusBadgeTone } {
  const key = stateKey(work, today);
  return { key, tone: STATE_TONE[key] };
}

function stateKey(work: WorkListItem, today: string): WorkStateKey {
  if (work.status === 'DONE') return 'done';
  if (work.status === 'VERIFIED') return 'verified';
  if (work.status === 'CANCELLED') return 'stopped';
  if (work.status !== 'SUBMITTED' && !!work.effectiveDeadline && work.effectiveDeadline < today) {
    return 'late';
  }
  if (work.group === 'FIX') return 'fix';
  return work.column === 'NEW' ? 'new' : work.column === 'REVIEW' ? 'review' : 'doing';
}

export const KPI_TONE: Readonly<Record<WorkKpiStatus['status'], StatusBadgeTone>> = {
  NOT_APPLICABLE: 'neutral',
  NEEDS_REVIEW: 'warning',
  CONFIRMED: 'success',
  PARTIAL: 'info',
  WAITING_CORE: 'warning',
};

/** Whole days from `today` to `day`; negative once the day has passed. Both are `YYYY-MM-DD`. */
export function daysUntil(day: string, today: string): number {
  return Math.round((Date.parse(day) - Date.parse(today)) / 86_400_000);
}

export type Timing = 'late' | 'today' | 'next' | 'none';

export function timingOf(work: WorkListItem, today: string): Timing {
  const day = work.effectiveDeadline;
  return !day ? 'none' : day < today ? 'late' : day === today ? 'today' : 'next';
}

/** A month (`2026-12`) or a quarter (`2026-Q4`). */
export type PeriodKey = string;

const pad = (n: number): string => String(n).padStart(2, '0');

/** The current and three earlier months, then the current and the previous quarter. */
export function periodKeys(today: string): PeriodKey[] {
  const year = Number(today.slice(0, 4));
  const month = Number(today.slice(5, 7));
  const back = (count: number): string => {
    const index = year * 12 + month - 1 - count;
    return `${Math.floor(index / 12)}-${pad((index % 12) + 1)}`;
  };
  const quarter = year * 4 + Math.floor((month - 1) / 3);
  const quarterKey = (index: number): string => `${Math.floor(index / 4)}-Q${(index % 4) + 1}`;
  return [back(0), back(1), back(2), back(3), quarterKey(quarter), quarterKey(quarter - 1)];
}

/** First and last day of a period, `YYYY-MM-DD`. */
export function periodRange(key: PeriodKey): { from: string; to: string } {
  const year = Number(key.slice(0, 4));
  const isQuarter = key[5] === 'Q';
  const last = isQuarter ? Number(key[6]) * 3 : Number(key.slice(5, 7));
  const first = isQuarter ? last - 2 : last;
  const days = new Date(Date.UTC(year, last, 0)).getUTCDate();
  return { from: `${year}-${pad(first)}-01`, to: `${year}-${pad(last)}-${pad(days)}` };
}
