import { EmployeePeriod, EmployeePeriodInfo } from '../../../core/employee-plan.models';
import {
  clockOf,
  onTrack,
  periodRange,
  progressOf,
  stateOf,
  todayPosition,
} from './period-progress';

const december: EmployeePeriodInfo = {
  code: 'M12',
  name: 'Tháng 12/2026',
  startDate: '2026-12-01',
  endDate: '2026-12-31',
  state: 'CURRENT',
};

describe('period-progress', () => {
  it('takes the closed working days of the API as the standard progress', () => {
    const at = (closedDays: number, workingDays: number) =>
      clockOf({ closedDays, workingDays } as EmployeePeriod);
    expect(at(6, 23)).toEqual({ day: 6, days: 23, standard: 26, left: 17 });
    expect(at(0, 0).standard).toBe(0);
  });

  it('measures the gap on the closed day, not on the latest total', () => {
    const result = {
      status: 'SLOW',
      statusReason: null,
      closedActual: 14,
      expected: 16,
    } as const;
    expect(progressOf(50, 25, result)).toEqual({ pct: 50, gap: -4 });
    expect(progressOf(50, 25, { ...result, expected: null }).gap).toBeNull();
    expect(progressOf(50, 25)).toEqual({ pct: 50, gap: null });
    expect(progressOf(50, null).pct).toBeNull();
    expect(progressOf(null, 5).pct).toBeNull();
    expect(onTrack('MET')).toBeTrue();
    expect(onTrack('SLOW')).toBeFalse();
  });

  it('places today on the weeks of a month and the months of a year', () => {
    expect(todayPosition(december, '2026-12-09', 5)).toBeCloseTo(8 / 7);
    const year = { ...december, code: 'YEAR', startDate: '2026-01-01', endDate: '2026-12-31' };
    expect(todayPosition(year, '2026-12-09', 12)).toBeCloseTo(11 + 9 / 31);
    expect(todayPosition(december, '2027-01-02', 5)).toBeNull();
  });

  it('builds quarter and month ranges and their state', () => {
    expect(periodRange(2026, 'Q4')).toEqual({ start: '2026-10-01', end: '2026-12-31' });
    expect(periodRange(2026, 'M2')).toEqual({ start: '2026-02-01', end: '2026-02-28' });
    expect(stateOf('2026-10-01', '2026-10-31', '2026-12-09')).toBe('ENDED');
    expect(stateOf('2026-12-01', '2026-12-31', '2026-12-09')).toBe('CURRENT');
    expect(stateOf('2027-01-01', '2027-01-31', '2026-12-09')).toBe('UPCOMING');
  });
});
