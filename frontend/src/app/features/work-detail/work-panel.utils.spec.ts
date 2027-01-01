import { HttpErrorResponse } from '@angular/common/http';
import { code, detail, submitted, TODAY } from './work-panel.testing';
import {
  canCorrectCif,
  canHandOver,
  failureText,
  latestSubmission,
  panelState,
  reminderOf,
  stepOf,
  workLabel,
} from './work-panel.utils';

const WRONG = code('BAD', 'NOT_MATCHED', 'PRODUCT_MISMATCH');
const RETURNED = submitted({ status: 'UNDER_REVIEW' });

describe('work panel rules', () => {
  it('picks one next step for the assignee', () => {
    const step = (...args: Parameters<typeof detail>): unknown =>
      stepOf(detail(...args), null, true);
    expect(step({ status: 'NEW' })).toBe('start');
    expect(step({ status: 'NEW', businessCampaignId: 'c1', canClose: false })).toBe('submit');
    expect(step()).toBe('submit');
    expect(step({ transactions: [WRONG] })).toBe('fix');
    expect(step({ status: 'SUBMITTED' })).toBeNull();
    expect(step({ completedAt: '2027-01-10T00:00:00Z' })).toBe('close');
    expect(step({ businessCampaignId: 'c1' })).toBe('close');
    expect(step({ status: 'DONE', outcome: 'SUCCESS', canReopen: true })).toBe('reopen');
    expect(step({ status: 'CANCELLED', canReopen: true })).toBeNull();
    expect(stepOf(detail({ status: 'REJECTED' }), RETURNED, true)).toBe('resubmit');
  });

  it('lets a campaign result be sent again after it was withdrawn', () => {
    const work = detail({ businessCampaignId: 'c1', transactions: [code('FT1')] });
    expect(stepOf(work, submitted({ status: 'WITHDRAWN' }), true)).toBe('submit');
  });

  it('gives a manager only the review', () => {
    expect(stepOf(detail({ status: 'SUBMITTED' }), submitted(), false)).toBe('review');
    expect(stepOf(detail({ transactions: [WRONG] }), null, false)).toBeNull();
  });

  it('shows the most important reminder', () => {
    const late = { effectiveDeadline: '2027-01-10' };
    const remind = (extra = {}, latest = submitted()): unknown =>
      reminderOf(detail(extra), latest, TODAY);
    expect(remind({ ...late, status: 'REJECTED', transactions: [WRONG] }, RETURNED)).toBe(
      'returned',
    );
    expect(remind({ ...late, transactions: [WRONG] })).toBe('wrongCode');
    expect(remind(late)).toBe('overdue');
    expect(remind({ status: 'DONE', outcome: 'REFUSED' })).toBe('stopped');
    expect(remind({ status: 'SUBMITTED' })).toBe('submitted');
    expect(remind({ status: 'DONE', outcome: 'SUCCESS', transactions: [code('FT1')] })).toBe(
      'waitingCore',
    );
    expect(remind({ completedAt: '2027-01-10T00:00:00Z' })).toBe('note');
    expect(remind()).toBeNull();
  });

  it('names the state of the work like the list does', () => {
    expect(panelState(detail({ status: 'HANDED_OVER' }), TODAY)).toBe('new');
    expect(
      panelState(detail({ status: 'SUBMITTED', effectiveDeadline: '2027-01-01' }), TODAY),
    ).toBe('review');
    expect(panelState(detail({ transactions: [WRONG] }), TODAY)).toBe('fix');
  });

  it('guards the CIF, the handover and the versions', () => {
    expect(canCorrectCif(detail())).toBeTrue();
    expect(canCorrectCif(detail({ transactions: [code('FT1', 'MATCHED')] }))).toBeFalse();
    expect(canHandOver(detail())).toBeTrue();
    expect(canHandOver(detail({ businessCampaignId: 'c1' }))).toBeFalse();
    expect(canHandOver(detail({ status: 'OVERDUE' }))).toBeFalse();
    expect(latestSubmission([submitted(), submitted({ id: 's2', submissionNo: 2 })])?.id).toBe(
      's2',
    );
  });

  it('labels a work once and explains a refusal', () => {
    expect(workLabel(detail())).toBe('Trần Thị B · Mở thẻ tín dụng Gold · WRK-1');
    expect(workLabel(detail({ customerName: null }))).toBe('Mở thẻ tín dụng Gold · WRK-1');
    const text = { generic: 'g', stale: 's', denied: 'd' };
    expect(failureText(new HttpErrorResponse({ status: 409 }), text)).toBe('s');
    expect(failureText(new HttpErrorResponse({ status: 403 }), text)).toBe('d');
    expect(failureText(new Error(), text)).toBe('g');
  });
});
