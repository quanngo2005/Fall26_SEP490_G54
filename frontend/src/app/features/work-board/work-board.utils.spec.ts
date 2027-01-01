import { businessClock, daysOverdue } from './work-board.utils';

describe('work board helpers', () => {
  it('derives the Vietnam business day', () => {
    // 2026-10-27T17:30Z is 00:30 on 28/10 in UTC+7.
    const clock = businessClock(new Date('2026-10-27T17:30:00Z'));
    expect(clock.date).toBe('2026-10-28');
    expect(clock.minutesOfDay).toBe(30);
  });

  it('counts days overdue and never goes negative', () => {
    expect(daysOverdue('2026-10-23', '2026-10-24')).toBe(1);
    expect(daysOverdue('2026-10-30', '2026-10-24')).toBe(0);
    expect(daysOverdue(null, '2026-10-24')).toBe(0);
    expect(daysOverdue('2026-12-31', '2027-01-02')).toBe(2);
  });
});
