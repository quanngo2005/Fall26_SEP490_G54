import { EmployeePeriodInfo } from '../../../core/employee-plan.models';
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
  it('counts the days gone by, today included, as the standard progress', () => {
    expect(clockOf(december, '2026-12-09')).toEqual({ day: 9, days: 31, standard: 29, left: 22 });
    expect(clockOf(december, '2027-01-05').day).toBe(31);
    expect(clockOf(december, '2026-11-20').day).toBe(0);
  });

  it('rates progress against the standard like my targets', () => {
    const clock = clockOf(december, '2026-12-09');
    expect(progressOf(63, 63, clock, 'CURRENT', true).status).toBe('DONE');
    expect(progressOf(10, 3, clock, 'CURRENT', true)).toEqual({
      pct: 30,
      gap: 1,
      status: 'ON_TRACK',
    });
    expect(progressOf(63, 16, clock, 'CURRENT', true)).toEqual({
      pct: 25,
      gap: -4,
      status: 'SLOW',
    });
    expect(progressOf(6, 0, clock, 'CURRENT', true).status).toBe('AT_RISK');
    expect(progressOf(72, 67, clock, 'ENDED', true)).toEqual({
      pct: 93,
      gap: null,
      status: 'MISSED',
    });
    expect(progressOf(10, 5, clock, 'CURRENT', false).status).toBe('NONE');
    expect(progressOf(null, 5, clock, 'CURRENT', true).pct).toBeNull();
    expect(onTrack('ON_TRACK')).toBeTrue();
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
