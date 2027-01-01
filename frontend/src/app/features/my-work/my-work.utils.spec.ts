import { work, submission, TODAY } from './my-work.testing';
import { actionOf, daysUntil, periodKeys, periodRange, stateOf, timingOf } from './my-work.utils';

describe('my-work utils', () => {
  it('gives the assignee the one button the work needs', () => {
    const wrongCode = { transactionCode: 'GD1', reason: 'PRODUCT_MISMATCH' };
    expect(actionOf(work(), 'e1')).toBe('submit');
    expect(actionOf(work({ group: 'FIX', wrongCode }), 'e1')).toBe('fix');
    expect(actionOf(work({ group: 'FIX' }), 'e1')).toBe('resubmit');
    expect(actionOf(work({ column: 'REVIEW', status: 'SUBMITTED' }), 'e1')).toBe('view');
    expect(actionOf(work({ column: 'NEW', status: 'NEW' }), 'e1')).toBe('view');
    expect(actionOf(work({ column: 'NEW', status: 'NEW', businessCampaignId: 'c1' }), 'e1')).toBe(
      'submit',
    );
    expect(actionOf(work({ column: 'CLOSED', status: 'DONE' }), 'e1')).toBe('view');
  });

  it('lets a manager review what was sent and transfer the rest', () => {
    const sent = work({ status: 'SUBMITTED', latestSubmission: submission('SUBMITTED') });
    expect(actionOf(sent, 'm1')).toBe('review');
    expect(actionOf(work(), 'm1')).toBe('transfer');
    expect(actionOf(work({ column: 'CLOSED' }), 'm1')).toBe('view');
    expect(actionOf(work({ businessCampaignId: 'c1' }), 'm1')).toBe('view');
    expect(actionOf(work({ status: 'OVERDUE' }), 'm1')).toBe('view');
  });

  it('names the state: ended first, then late, to correct and progress', () => {
    const late = { effectiveDeadline: '2027-01-10' };
    const key = (extra: Parameters<typeof work>[0]) => stateOf(work(extra), TODAY).key;
    expect(key({ status: 'DONE', ...late })).toBe('done');
    expect(key({ status: 'VERIFIED' })).toBe('verified');
    expect(key({ status: 'CANCELLED' })).toBe('stopped');
    expect(key({ group: 'FIX', ...late })).toBe('late');
    expect(key({ status: 'SUBMITTED', column: 'REVIEW', ...late })).toBe('review');
    expect(key({ group: 'FIX' })).toBe('fix');
    expect(key({ column: 'NEW' })).toBe('new');
    expect(key({})).toBe('doing');
  });

  it('compares the deadline with the business day', () => {
    const timing = (effectiveDeadline: string | null) =>
      timingOf(work({ effectiveDeadline }), TODAY);
    expect(timing('2027-01-17')).toBe('late');
    expect(timing(TODAY)).toBe('today');
    expect(timing('2027-01-19')).toBe('next');
    expect(timing(null)).toBe('none');
    expect(daysUntil('2027-02-01', TODAY)).toBe(14);
  });

  it('offers four months and two quarters, across the new year', () => {
    expect(periodKeys(TODAY)).toEqual([
      '2027-01',
      '2026-12',
      '2026-11',
      '2026-10',
      '2027-Q1',
      '2026-Q4',
    ]);
  });

  it('turns a period into its first and last day', () => {
    expect(periodRange('2028-02')).toEqual({ from: '2028-02-01', to: '2028-02-29' });
    expect(periodRange('2026-Q4')).toEqual({ from: '2026-10-01', to: '2026-12-31' });
  });
});
