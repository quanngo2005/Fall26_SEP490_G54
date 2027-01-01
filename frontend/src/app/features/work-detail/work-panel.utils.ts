import { HttpErrorResponse } from '@angular/common/http';
import { SubmissionDetail } from '../../core/result-submission.models';
import {
  OPEN_WORK_STATUSES,
  WorkDetail,
  WorkDetailTransaction,
  WorkKpiStatus,
} from '../../core/work.models';
import { StatusBadgeTone } from '../../shared/ui';
import { WorkStateKey } from '../my-work/my-work.utils';

/** The one full-width button of the work panel. */
export type PanelStep = 'start' | 'submit' | 'fix' | 'resubmit' | 'close' | 'reopen' | 'review';

/** The one reminder above the facts: the most important thing first. */
export type PanelReminder =
  | 'returned'
  | 'wrongCode'
  | 'overdue'
  | 'stopped'
  | 'partial'
  | 'submitted'
  | 'waitingCore'
  | 'note';

const FIXABLE: readonly string[] = ['PRODUCT_MISMATCH', 'CUSTOMER_MISMATCH'];
const HANDOVER_STATUSES: readonly string[] = ['NEW', 'IN_PROGRESS'];
const CIF_LOCKED: readonly string[] = ['VERIFIED', 'DONE', 'CANCELLED'];
const MISTAKE = 'ENTERED_BY_MISTAKE';

export const isOpen = (work: Pick<WorkDetail, 'status'>): boolean =>
  OPEN_WORK_STATUSES.includes(work.status);

/** Stopped, or finished without a sale. */
export const isStopped = (work: WorkDetail): boolean =>
  !isOpen(work) && (work.status === 'CANCELLED' || (!!work.outcome && work.outcome !== 'SUCCESS'));

export const isMistake = (code: WorkDetailTransaction): boolean => code.reason === MISTAKE;

/** Codes typed by mistake stay as history only. */
export const liveCodes = (work: Pick<WorkDetail, 'transactions'>): WorkDetailTransaction[] =>
  (work.transactions ?? []).filter((code) => !isMistake(code));

export const waitingCodes = (work: WorkDetail): WorkDetailTransaction[] =>
  liveCodes(work).filter((code) => code.status === 'IN_REVIEW');

export const hasMatchedCode = (work: WorkDetail): boolean =>
  liveCodes(work).some((code) => code.status === 'MATCHED');

/** Codes of an open work that the assignee can replace alone. */
export const wrongCodes = (
  work: Pick<WorkDetail, 'status' | 'transactions'>,
): WorkDetailTransaction[] =>
  isOpen(work)
    ? liveCodes(work).filter(
        (code) => code.status === 'NOT_MATCHED' && FIXABLE.includes(code.reason ?? ''),
      )
    : [];

export function latestSubmission(list: readonly SubmissionDetail[]): SubmissionDetail | null {
  return list.reduce<SubmissionDetail | null>(
    (latest, item) => (!latest || item.submissionNo > latest.submissionNo ? item : latest),
    null,
  );
}

export const isReturned = (work: WorkDetail, latest: SubmissionDetail | null): boolean =>
  isOpen(work) && work.status !== 'SUBMITTED' && latest?.status === 'UNDER_REVIEW';

export function panelState(
  work: Pick<WorkDetail, 'status' | 'transactions' | 'effectiveDeadline'>,
  today: string,
): WorkStateKey {
  if (work.status === 'DONE') return 'done';
  if (work.status === 'VERIFIED') return 'verified';
  if (work.status === 'CANCELLED') return 'stopped';
  if (work.status !== 'SUBMITTED' && !!work.effectiveDeadline && work.effectiveDeadline < today) {
    return 'late';
  }
  if (work.status === 'REJECTED' || wrongCodes(work).length > 0) return 'fix';
  if (work.status === 'SUBMITTED') return 'review';
  return work.status === 'NEW' || work.status === 'HANDED_OVER' ? 'new' : 'doing';
}

export function reminderOf(
  work: WorkDetail,
  latest: SubmissionDetail | null,
  today: string,
): PanelReminder | null {
  if (isReturned(work, latest)) return 'returned';
  if (wrongCodes(work).length > 0) return 'wrongCode';
  if (panelState(work, today) === 'late') return 'overdue';
  if (isStopped(work)) return 'stopped';
  if (work.kpi?.status === 'PARTIAL') return 'partial';
  if (work.status === 'SUBMITTED') return 'submitted';
  if (!isOpen(work)) return waitingCodes(work).length > 0 ? 'waitingCore' : null;
  return work.completedAt ? 'note' : null;
}

export function stepOf(
  work: WorkDetail,
  latest: SubmissionDetail | null,
  isAssignee: boolean,
): PanelStep | null {
  if (!isAssignee) {
    return work.status === 'SUBMITTED' && latest?.status === 'SUBMITTED' ? 'review' : null;
  }
  if (wrongCodes(work).length > 0) return 'fix';
  if (isReturned(work, latest)) return 'resubmit';
  if (work.status === 'SUBMITTED') return null;
  // A stopped work has its button next to the reason it stopped.
  if (!isOpen(work)) return work.canReopen && !isStopped(work) ? 'reopen' : null;
  // Reopened: for a note only, or a campaign work that already had its result.
  const reopened =
    !!work.completedAt || (!!work.businessCampaignId && latest?.status !== 'WITHDRAWN');
  if (work.canClose && reopened) return 'close';
  if (work.status === 'HANDED_OVER') return 'start';
  return work.status === 'NEW' && !work.businessCampaignId ? 'start' : 'submit';
}

export const canHandOver = (work: WorkDetail): boolean =>
  !work.businessCampaignId && HANDOVER_STATUSES.includes(work.status);

/** A mistyped CIF can be corrected until the work is confirmed or one of its codes has matched. */
export const canCorrectCif = (work: WorkDetail): boolean =>
  !!work.customerCif && !CIF_LOCKED.includes(work.status) && !hasMatchedCode(work);

export const SUBMISSION_TONE: Readonly<Record<string, StatusBadgeTone>> = {
  SUBMITTED: 'warning',
  UNDER_REVIEW: 'danger',
  REJECTED: 'danger',
  APPROVED: 'success',
  WITHDRAWN: 'neutral',
};

/** Nothing for Core to confirm: the KPI is then plain text, not a badge. */
export const hasKpiToShow = (kpi: WorkKpiStatus | undefined): kpi is WorkKpiStatus =>
  !!kpi && !(kpi.status === 'WAITING_CORE' && kpi.totalCount === 0);

/** "Customer · service · code", for dialogs and notices. */
export function workLabel(work: WorkDetail): string {
  return [work.customerName || work.title, work.workTypeName, work.code]
    .filter((part, index, list) => !!part && list.indexOf(part) === index)
    .join(' · ');
}

/** One sentence for a refused action; the server's own text is not localized for the reader. */
export function failureText(
  error: unknown,
  text: { generic: string; stale: string; denied: string },
): string {
  const status = error instanceof HttpErrorResponse ? error.status : 0;
  return status === 409 ? text.stale : status === 403 ? text.denied : text.generic;
}
