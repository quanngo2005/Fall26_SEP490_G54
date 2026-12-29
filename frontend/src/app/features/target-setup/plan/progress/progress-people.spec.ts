import { PlanEmployee, PlanKpi, YearPlan } from '../../../../core/target-plan.models';
import { Clock } from './plan-forecast';
import { peopleOf, secondaryOf, sharesOf } from './progress-people';

const END_OF_SEPTEMBER: Clock = { done: 9, share: 0 };
const months = (n: number, monthly: number | null) =>
  Array.from({ length: 12 }, (_, i) => (i < n ? monthly : null));

function employee(id: string, monthly: number | null, change: Partial<PlanEmployee> = {}) {
  return {
    kpiId: 'k',
    departmentId: 'd1',
    employeeId: id,
    employeeName: id,
    target: 120,
    targetQuarters: [30, 30, 30, 30],
    targetMonths: months(12, 10),
    actualMonths: months(9, monthly),
    secondary: null,
    ...change,
  } satisfies PlanEmployee;
}

const kpi = {
  kpiId: 'k',
  name: 'Mở thẻ',
  unit: 'thẻ',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  // the plan of the first department
  departments: [
    {
      departmentId: 'd1',
      year: { value: 240, source: null },
      quarters: [60, 60, 60, 60].map((value) => ({ value, source: null })),
      months: Array.from({ length: 12 }, () => ({ value: 20, source: null })),
    },
  ],
} as unknown as PlanKpi;
const plan = {
  year: 2026,
  kpis: [kpi],
  departments: [
    { id: 'd1', code: 'D1', name: 'Phòng 1' },
    { id: 'd2', code: 'D2', name: 'Phòng 2' },
  ],
} as YearPlan;
const people = (rows: PlanEmployee[], scope: 0 | 1 | 4 = 0, clock = END_OF_SEPTEMBER) =>
  peopleOf(plan, rows, scope, clock);

describe('people behind the plan', () => {
  it('forecasts an employee like a department and counts no result as 0', () => {
    const [an, binh] = people([employee('An', 8), employee('Bình', null)]);
    expect([an.forecast.actual, an.forecast.value, an.forecast.speed]).toEqual([72, 96, 8]);
    expect([binh.forecast.actual, binh.forecast.value, binh.forecast.percent]).toEqual([0, 0, 0]);
    expect(people([employee('An', 8)], 0, { done: 0, share: 0 })[0].forecast.value).toBeNull();
  });

  it('forecasts by the plan of the department, so an own target makes no difference', () => {
    const less = employee('An', 8, {
      target: 60,
      targetQuarters: [15, 15, 15, 15],
      targetMonths: months(12, 5),
    });
    const [an] = people([less]);
    expect([an.forecast.value, an.forecast.percent]).toEqual([96, 160]);
  });

  it('takes the last balance of each employee, and no 0 where none was read', () => {
    const loans = { ...plan, kpis: [{ ...kpi, aggregationType: 'BALANCE' }] } as YearPlan;
    const own = {
      target: 100,
      targetQuarters: months(4, 100).slice(0, 4),
      targetMonths: months(12, 100),
    };
    const [an, binh] = peopleOf(
      loans,
      [
        employee('An', 80, { ...own, actualMonths: [70, 75, 80, ...months(9, null)] }),
        employee('Bình', null, own),
      ],
      0,
      END_OF_SEPTEMBER,
    );
    expect([an.forecast.actual, an.forecast.value]).toEqual([80, 80]);
    expect([binh.forecast.actual, binh.forecast.value]).toEqual([null, null]);
  });

  it('leaves out a KPI that is not in the plan', () => {
    expect(people([employee('An', 8, { kpiId: 'other' })])).toEqual([]);
  });

  it('splits the actual in parts that add up to 100%', () => {
    const shares = sharesOf(people([employee('An', 1), employee('Bình', 1), employee('Chi', 1)]));
    expect(shares.map((s) => s.percent)).toEqual([33.4, 33.3, 33.3]);
    const [first, second] = sharesOf(people([employee('An', 1), employee('Bình', 3)]));
    expect([first.name, first.percent, second.percent]).toEqual(['Bình', 75, 25]);
    expect(sharesOf(people([employee('An', null)]))[0].percent).toBeNull();
  });
});

describe('secondary targets', () => {
  const given = (year: number) => ({ year, quarters: [0, 0, 0, year] });

  it('counts only what an employee does over the own target', () => {
    // An has 135 of 120: 15 over; Bình is still on the way to the target and Chi does not get there
    const [line, ...rest] = secondaryOf(
      plan,
      people([
        employee('An', 15, { secondary: given(20) }),
        employee('Bình', 11, { secondary: given(10) }),
        employee('Chi', 5, { secondary: given(10) }),
        employee('Dung', 30),
      ]),
    );
    expect(rest).toEqual([]);
    expect([line.target, line.done, line.expected]).toEqual([40, 15, 30]);
    expect([line.percent, line.level]).toEqual([75, 'far']);
    expect(line.people.map((p) => [p.name, p.done, p.target])).toEqual([
      ['An', 15, 20],
      ['Bình', 0, 10],
      ['Chi', 0, 10],
    ]);
  });

  it('takes the numbers of the quarter, and all of them without a primary target', () => {
    const rows = [
      employee('An', 15, { secondary: given(20) }),
      employee('Bình', 2, {
        departmentId: 'd2',
        target: null,
        targetQuarters: [null, null, null, null],
        targetMonths: months(12, null),
        secondary: { year: 20, quarters: [5, 5, 5, 5] },
      }),
    ];
    expect(secondaryOf(plan, people(rows, 1)).map((l) => [l.departmentId, l.done])).toEqual([
      ['d2', 5],
    ]);
    const year = secondaryOf(plan, people(rows));
    expect(year.map((l) => [l.departmentId, l.done, l.level])).toEqual([
      ['d1', 15, 'met'],
      ['d2', 18, 'met'],
    ]);
  });

  it('has a target but no rate before the year starts or before the first result', () => {
    const none = [employee('An', null, { secondary: given(20) })];
    for (const clock of [
      { done: 0, share: 0 },
      { done: 0, share: 0.1 },
    ]) {
      expect(secondaryOf(plan, people(none, 0, clock))[0]).toEqual(
        jasmine.objectContaining({
          target: 20,
          done: 0,
          expected: null,
          percent: null,
          level: null,
        }),
      );
    }
  });

  it('is met when both numbers look the same', () => {
    const near = people([employee('An', 11.99, { secondary: given(23.9) })]);
    expect(secondaryOf(plan, near)[0].percent).toBe(100);
  });
});
