import { PlanHistory, PlanKpi, PlanValue, YearPlan } from '../../../../core/target-plan.models';
import {
  clockOf,
  Clock,
  forecast,
  isOver,
  monthPlan,
  monthResult,
  percentOf,
  rowsOf,
  shownGap,
} from './plan-forecast';

const v = (value: number | null): PlanValue => ({ value, source: null });
const END_OF_SEPTEMBER: Clock = { done: 9, share: 0 };

function progress(actualMonths: (number | null)[], average = false): PlanHistory {
  const total = (values: (number | null)[]) => {
    const known = values.filter((x): x is number => x !== null);
    const all = known.reduce((a, b) => a + b, 0);
    return known.length ? (average ? all / known.length : all) : null;
  };
  const months = Array.from({ length: 12 }, (_, i) => actualMonths[i] ?? null);
  return {
    year: 2026,
    target: null,
    actual: total(months),
    actualQuarters: [0, 1, 2, 3].map((q) => total(months.slice(q * 3, q * 3 + 3))),
    targetQuarters: [null, null, null, null],
    actualMonths: months,
  };
}

function kpi(change: Partial<PlanKpi> = {}): PlanKpi {
  return {
    kpiId: 'k',
    code: 'K',
    name: 'Mở thẻ',
    unit: 'thẻ',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupCode: 'G',
    groupName: 'Kinh doanh',
    branchYearId: 'b',
    status: 'ACTIVE',
    year: v(1200),
    quarters: [v(240), v(300), v(300), v(360)],
    months: Array.from({ length: 12 }, (_, i) => v([80, 100, 100, 120][Math.floor(i / 3)])),
    history: [],
    departments: [],
    progress: progress([80, 80, 80, 90, 90, 90, 90, 90, 90]),
    ...change,
  };
}

describe('clockOf', () => {
  it('counts the finished months and the part of the running one', () => {
    expect(clockOf(2026, new Date(2026, 8, 30))).toEqual({ done: 9, share: 0 });
    expect(clockOf(2026, new Date(2026, 11, 24))).toEqual({ done: 11, share: 24 / 31 });
    expect(clockOf(2026, new Date(2027, 0, 5))).toEqual({ done: 12, share: 0 });
    expect(clockOf(2026, new Date(2025, 5, 5))).toEqual({ done: 0, share: 0 });
  });
});

describe('monthPlan', () => {
  it('takes the months of the plan, or spreads a quarter without months over its days', () => {
    expect(monthPlan(kpi(), kpi(), 2026).slice(9)).toEqual([120, 120, 120]);
    const row = kpi({
      months: Array.from({ length: 12 }, () => v(null)),
      quarters: [v(90), v(91), v(92), v(null)],
    });
    expect(monthPlan(row, row, 2026)).toEqual([
      31,
      28,
      31,
      30,
      31,
      30,
      31,
      31,
      30,
      null,
      null,
      null,
    ]);
  });

  it('keeps the same level in every month for an average', () => {
    const row = kpi({
      aggregationType: 'AVG',
      year: v(98),
      quarters: [v(98), v(98), v(98), v(null)],
    });
    expect(monthPlan(row, row, 2026)).toEqual(Array.from({ length: 12 }, () => 98));
  });
});

describe('forecast', () => {
  it('runs the last 3 months on against the rest of the plan', () => {
    const f = forecast(kpi(), kpi(), 2026, 0, END_OF_SEPTEMBER);
    // 780 done, the last 3 months reached 90% of their plan, 360 of the plan are left
    expect(f.actual).toBe(780);
    expect(f.value).toBeCloseTo(780 + 0.9 * 360);
    expect(f.gap).toBe(-96);
    expect(f.percent).toBeCloseTo(92);
    expect(f.level).toBe('short');
    expect(f.needed).toBe(140);
    expect(f.months[8]).toEqual(jasmine.objectContaining({ state: 'done', actual: 90 }));
    expect(f.months[9].expected).toBeCloseTo(108);
  });

  it('measures the speed of the last 3 months against the 3 before them', () => {
    const row = kpi({ progress: progress([80, 80, 80, 100, 100, 100, 100, 110, 120]) });
    const f = forecast(row, row, 2026, 0, END_OF_SEPTEMBER);
    expect(f.speed).toBe(110);
    expect(f.speedChange).toBeCloseTo(10);
    // a month without a result slows a total down; there is nothing to compare with before 6 months are over
    const early = kpi({ progress: progress([80, null, 100]) });
    const first = forecast(early, early, 2026, 0, { done: 3, share: 0 });
    expect(first.speed).toBe(60);
    expect(first.speedChange).toBeNull();
  });

  it('counts the running month for the days that are left', () => {
    const row = kpi({ progress: progress([80, 80, 80, 90, 90, 90, 90, 90, 90, 60]) });
    const f = forecast(row, row, 2026, 0, { done: 9, share: 0.5 });
    expect(f.value).toBeCloseTo(840 + 0.9 * 300);
    expect(f.months[9].state).toBe('running');
    expect(f.months[9].expected).toBeCloseTo(60 + 0.9 * 60);
    // the running month is not over: it does not count for the speed
    expect(f.speed).toBe(90);
  });

  it('gives the result itself once the period is over', () => {
    const f = forecast(kpi(), kpi(), 2026, 1, END_OF_SEPTEMBER);
    expect([f.target, f.actual, f.value, f.gap, f.level]).toEqual([240, 240, 240, 0, 'met']);
    expect([f.speed, f.speedChange]).toEqual([null, null]);
    expect(isOver(f)).toBeTrue();
    expect(f.months.length).toBe(3);
  });

  it('forecasts a quarter that has not started from the months before it', () => {
    const f = forecast(kpi(), kpi(), 2026, 4, END_OF_SEPTEMBER);
    expect(f.actual).toBeNull();
    expect(f.value).toBeCloseTo(324);
    expect(f.gap).toBe(-36);
  });

  it('has nothing to say before the year starts or without a result', () => {
    expect(forecast(kpi(), kpi(), 2026, 0, { done: 0, share: 0 }).level).toBeNull();
    const none = kpi({ progress: progress([]) });
    expect(forecast(none, none, 2026, 0, END_OF_SEPTEMBER).value).toBeNull();
  });

  it('starts from the first days of the year', () => {
    const row = kpi({ progress: progress([20]) });
    const f = forecast(row, row, 2026, 0, { done: 0, share: 0.5 });
    expect(f.value).toBeCloseTo(600);
    expect(f.speed).toBeNull();
  });

  it('moves an average with the months still to come', () => {
    const row = kpi({
      aggregationType: 'AVG',
      unit: '%',
      year: v(98),
      quarters: [v(98), v(98), v(98), v(98)],
      progress: progress([90, 90, 90, 90, 90, 90, 96, 96, 96], true),
    });
    const f = forecast(row, row, 2026, 0, END_OF_SEPTEMBER);
    expect(f.actual).toBe(92);
    expect(f.value).toBe(93);
    expect(f.gap).toBe(-5);
    expect([f.speed, f.needed]).toEqual([96, null]);
    expect(f.speedChange).toBeCloseTo((6 / 90) * 100);
    expect(forecast(row, row, 2026, 3, END_OF_SEPTEMBER).value).toBe(96);
  });

  it('keeps a level where it was last seen', () => {
    const row = kpi({
      aggregationType: 'NO_AGGREGATION',
      year: v(100),
      progress: { ...progress([80, 85, 90, 95, 97, 99, 101, 102, 104], true), actual: 104 },
    });
    expect(forecast(row, row, 2026, 0, END_OF_SEPTEMBER).value).toBe(104);
  });

  it('lets a balance grow with its plan, as far from it as it is now', () => {
    const row = kpi({
      aggregationType: 'BALANCE',
      year: v(120),
      quarters: [v(103), v(106), v(110), v(120)],
      months: [101, 102, 103, 104, 105, 106, 107, 108, 110, 112, 116, 120].map(v),
      progress: {
        ...progress([90, 91, 92, 93, 94, 95, 96, 97, 99], true),
        actual: 99,
        actualQuarters: [92, 95, 99, null],
      },
    });
    const f = forecast(row, row, 2026, 0, END_OF_SEPTEMBER);
    // 99 of 110 in September: 90% of the way at the end of the year too
    expect([f.actual, f.target, f.needed]).toEqual([99, 120, null]);
    expect(f.value).toBeCloseTo(108);
    expect(f.percent).toBeCloseTo(90);
    expect(f.months[9].expected).toBeCloseTo(100.8);
    expect(forecast(row, row, 2026, 3, END_OF_SEPTEMBER).value).toBe(99);
    // without months the quarter is the level of each of them
    expect(monthPlan({ ...row, months: [], progress: null }, row, 2026).slice(2, 5)).toEqual([
      103, 106, 106,
    ]);
    const none = { ...row, progress: progress([]) };
    expect(forecast(none, row, 2026, 0, END_OF_SEPTEMBER).value).toBeNull();
  });

  it('reads "lower is better" the other way round', () => {
    const churn = kpi({
      aggregationType: 'AVG',
      direction: 'LOWER_BETTER',
      unit: '%',
      year: v(3.5),
      quarters: [v(3.5), v(3.5), v(3.5), v(3.5)],
      progress: progress([3.6, 3.6, 3.6, 3.6, 3.6, 3.6, 3.6, 3.6, 3.6], true),
    });
    const f = forecast(churn, churn, 2026, 0, END_OF_SEPTEMBER);
    expect(f.gap).toBe(0.1);
    expect(f.percent).toBeCloseTo((3.5 / 3.6) * 100);
    expect(f.level).toBe('short');
  });

  it('counts events against a target of 0 and never asks for more of them', () => {
    const events = (months: number[]) =>
      kpi({
        direction: 'LOWER_BETTER',
        unit: 'vụ',
        year: v(0),
        quarters: [v(0), v(0), v(0), v(0)],
        months: Array.from({ length: 12 }, () => v(0)),
        progress: progress(months),
      });
    const clean = events([0, 0, 0, 0, 0, 0, 0, 0, 0]);
    expect(forecast(clean, clean, 2026, 0, END_OF_SEPTEMBER).level).toBe('met');
    const three = events([0, 0, 0, 0, 0, 0, 1, 1, 1]);
    const f = forecast(three, three, 2026, 0, END_OF_SEPTEMBER);
    expect(f.value).toBe(6);
    expect([f.level, f.needed]).toEqual(['far', null]);
  });
});

describe('monthResult', () => {
  it('compares a month with its own target', () => {
    const { months } = forecast(kpi(), kpi(), 2026, 0, END_OF_SEPTEMBER);
    expect(monthResult(kpi(), months[0])).toEqual({ gap: 0, percent: 100, level: 'met' });
    expect(monthResult(kpi(), months[3])).toEqual({ gap: -10, percent: 90, level: 'short' });
    expect(monthResult(kpi(), { ...months[0], plan: null }).level).toBeNull();
  });
});

describe('percent and gap', () => {
  it('compares in the direction of the KPI', () => {
    expect(percentOf('HIGHER_BETTER', 200, 150)).toBe(75);
    expect(percentOf('HIGHER_BETTER', 0, 5)).toBe(100);
    expect(percentOf('LOWER_BETTER', 2, 4)).toBe(50);
    expect(percentOf('LOWER_BETTER', 0, 0)).toBe(100);
    expect(percentOf('LOWER_BETTER', 0, 1)).toBe(0);
    expect(percentOf('LOWER_BETTER', 2, 1)).toBe(100);
    expect(percentOf('ON_TARGET', 100, 110)).toBe(90);
    expect(percentOf('ON_TARGET', 0, 1)).toBeNull();
  });

  it('subtracts the numbers as they are shown', () => {
    expect(shownGap(17_860_600_000, 20_480_000_000, 'VND')).toBe(-2_619_000_000);
    expect(shownGap(92.18, 98, '%')).toBe(-5.8);
    expect(shownGap(306.8, 307, 'thẻ')).toBe(0);
  });
});

describe('rowsOf', () => {
  const plan = {
    year: 2026,
    kpis: [
      kpi({ kpiId: 'good', progress: progress([200, 200, 200, 200, 200, 200, 200, 200, 200]) }),
      kpi({
        kpiId: 'weak',
        departments: [
          {
            departmentId: 'd1',
            eligible: true,
            headcount: 2,
            deptYearId: 'x',
            year: v(600),
            quarters: [v(120), v(150), v(150), v(180)],
            history: [],
            progress: progress([40, 40, 40, 50, 50, 50, 50, 50, 50]),
          },
        ],
      }),
      kpi({ kpiId: 'empty', year: v(null) }),
    ],
  } as unknown as YearPlan;

  it('lists the KPIs with a target, the worst forecast first', () => {
    const rows = rowsOf(plan, null, 0, END_OF_SEPTEMBER);
    expect(rows.map((r) => r.kpi.kpiId)).toEqual(['weak', 'good']);
    expect(rows[1].forecast.level).toBe('high');
  });

  it('gives a department its own numbers', () => {
    const [row, ...rest] = rowsOf(plan, 'd1', 0, END_OF_SEPTEMBER);
    expect(rest).toEqual([]);
    expect(row.forecast.target).toBe(600);
    expect(row.forecast.level).toBe('met');
  });
});
