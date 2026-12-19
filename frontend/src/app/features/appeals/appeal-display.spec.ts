import { HttpErrorResponse } from '@angular/common/http';
import {
  APPEAL_STATUS_TONE,
  appealCode,
  appealErrorKey,
  appealSubject,
  OPEN_STATUSES,
  RESOLVED_STATUSES,
} from './appeal-display';

describe('appeal display helpers', () => {
  it('maps API error codes and fallback HTTP statuses to localization keys', () => {
    const withCode = (errorCode: string, status = 409) =>
      new HttpErrorResponse({ status, error: { errorCode } });

    expect(appealErrorKey(withCode('APPEAL_WINDOW_EXPIRED', 422))).toBe(
      'appeals.errors.windowExpired',
    );
    expect(appealErrorKey(withCode('APPEAL_ALREADY_OPEN'))).toBe('appeals.errors.alreadyOpen');
    expect(appealErrorKey(withCode('APPEAL_INVALID_STATE'))).toBe('appeals.errors.invalidState');
    expect(appealErrorKey(withCode('PERIOD_LOCKED'))).toBe('appeals.errors.periodLocked');
    expect(appealErrorKey(withCode('MAKER_CANNOT_BE_CHECKER', 422))).toBe(
      'appeals.errors.makerChecker',
    );
    expect(appealErrorKey(withCode('VALIDATION_ERROR', 400))).toBe('appeals.errors.validation');
    expect(appealErrorKey(new HttpErrorResponse({ status: 403 }))).toBe('appeals.errors.forbidden');
    expect(appealErrorKey(new HttpErrorResponse({ status: 404 }))).toBe('appeals.errors.notFound');
    expect(appealErrorKey(new Error('network'))).toBe('appeals.errors.generic');
  });

  it('builds code and subject for WORK and RISK_EVENT appeals', () => {
    expect(appealCode('ab12cd34-5678-90ef')).toBe('AB12CD34');
    expect(
      appealSubject({
        appealType: 'WORK',
        workCode: 'WK-01',
        workTitle: 'Mở thẻ',
        riskEventCode: null,
        riskEventType: null,
        evaluationPeriodName: 'Tháng 10/2026',
      }),
    ).toBe('WK-01 · Mở thẻ');
    expect(
      appealSubject({
        appealType: 'RISK_EVENT',
        workCode: null,
        workTitle: null,
        riskEventCode: 'RE-01',
        riskEventType: 'COMPLIANCE',
        evaluationPeriodName: 'Tháng 10/2026',
      }),
    ).toBe('RE-01 · COMPLIANCE');
  });

  it('partitions 2-level appeal statuses into open and resolved with tones', () => {
    expect(OPEN_STATUSES).toEqual(['OPEN', 'UNDER_REVIEW', 'FORWARDED_TO_BM', 'FORWARDED_TO_QA']);
    expect(RESOLVED_STATUSES).toEqual(['RETURNED', 'ACCEPTED', 'REJECTED', 'WITHDRAWN']);
    for (const status of [...OPEN_STATUSES, ...RESOLVED_STATUSES]) {
      expect(APPEAL_STATUS_TONE[status]).toBeTruthy();
    }
  });
});
