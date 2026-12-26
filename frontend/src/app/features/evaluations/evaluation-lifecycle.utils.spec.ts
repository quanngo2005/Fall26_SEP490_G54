import {
  allowedCalibrationTiers,
  calibrationRefusal,
  compareNullableScore,
  compareOfficialRank,
  formatOffsetDateTime,
  penaltySourceKind,
} from './evaluation-lifecycle.utils';

describe('evaluation lifecycle utils', () => {
  it('allows one step around the system tier', () => {
    expect(allowedCalibrationTiers('A3', null)).toEqual(['A2', 'A3', 'B']);
    expect(allowedCalibrationTiers('A1', null)).toEqual(['A1', 'A2']);
    expect(allowedCalibrationTiers('C', null)).toEqual(['B', 'C']);
  });

  it('never allows a tier above the cap', () => {
    expect(allowedCalibrationTiers('A3', 'A3')).toEqual(['A3', 'B']);
    expect(allowedCalibrationTiers('B', 'B')).toEqual(['B', 'C']);
  });

  it('allows nothing without a system tier', () => {
    expect(allowedCalibrationTiers(null, 'A1')).toEqual([]);
  });

  it('puts a missing rank last and keeps ties', () => {
    const ranks = [null, 2, 1, 2, 4].sort(compareOfficialRank);
    expect(ranks).toEqual([1, 2, 2, 4, null]);
  });

  it('puts a missing score last in both directions', () => {
    expect([null, 5, 9].sort((a, b) => compareNullableScore(a, b, -1))).toEqual([9, 5, null]);
    expect([null, 5, 9].sort((a, b) => compareNullableScore(a, b, 1))).toEqual([5, 9, null]);
  });

  it('reads the kind of a penalty source', () => {
    expect(penaltySourceKind('EVENT')).toBe('EVENT');
    expect(penaltySourceKind('PARAM:riskPenaltyLow@2026-11-01T00:00:00.000000Z')).toBe('PARAM');
    expect(penaltySourceKind('DEFAULT:riskPenaltyHigh')).toBe('DEFAULT');
    expect(penaltySourceKind('LEGACY')).toBe('LEGACY');
    expect(penaltySourceKind(null)).toBeNull();
    expect(penaltySourceKind('OTHER')).toBeNull();
  });

  it('formats an offset time as written', () => {
    expect(formatOffsetDateTime('2027-02-12T17:00:00+07:00')).toBe('12/02/2027 17:00');
    expect(formatOffsetDateTime('not a date')).toBe('not a date');
  });

  it('passes a refused calibration message through unchanged', () => {
    const message = 'NV001: loại A1 lệch quá một bậc so với loại hệ thống A3';
    expect(calibrationRefusal({ error: { errorCode: 'CALIBRATION_NOT_ALLOWED', message } })).toBe(
      message,
    );
    expect(calibrationRefusal({ error: { errorCode: 'PERIOD_LOCKED', message } })).toBeNull();
    expect(calibrationRefusal({})).toBeNull();
  });
});
