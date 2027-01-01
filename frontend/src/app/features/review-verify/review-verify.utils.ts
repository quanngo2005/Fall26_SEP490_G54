import { SubmissionDetail } from '../../core/result-submission.models';
import { VerificationDossier, VerificationQueueItem } from '../../core/verification.models';
import { daysUntil } from '../my-work/my-work.utils';
import { businessClock } from '../work-board/work-board.utils';

/** Everything the right panel shows about one submission. */
export interface ReviewRecord {
  dossier: VerificationDossier;
  submission: SubmissionDetail;
  /** Newest first. */
  earlier: SubmissionDetail[];
}

export function reviewRecord(
  dossier: VerificationDossier,
  submissions: readonly SubmissionDetail[],
): ReviewRecord {
  const submission = submissions.find((item) => item.id === dossier.submissionId);
  if (!submission) throw new Error('The submission is missing from its work');
  return {
    dossier,
    submission,
    earlier: submissions
      .filter((item) => item.submissionNo < submission.submissionNo)
      .sort((a, b) => b.submissionNo - a.submissionNo),
  };
}

/** Whole business days a submission has waited. */
export function waitingDays(submittedAt: string, today: string): number {
  return Math.max(0, -daysUntil(businessClock(new Date(submittedAt)).date, today));
}

/** The submission to open after `id`: the one behind it, else the first that is left. */
export function nextAfter(queue: readonly VerificationQueueItem[], id: string): string | null {
  const index = queue.findIndex((item) => item.submissionId === id);
  const next = queue[index + 1] ?? queue.find((item) => item.submissionId !== id);
  return next?.submissionId ?? null;
}

/** "Customer · service · code". */
export function dossierLabel(dossier: VerificationDossier): string {
  return [
    dossier.work.customerName ?? dossier.workTitle,
    dossier.work.workTypeName,
    dossier.workCode,
  ]
    .filter((part, index, list) => !!part && list.indexOf(part) === index)
    .join(' · ');
}

export const hasKpi = (dossier: VerificationDossier): boolean =>
  !!dossier.work.kpi && dossier.work.kpi.status !== 'NOT_APPLICABLE';
