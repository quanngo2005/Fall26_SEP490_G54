import { PlanHistory } from '../../../core/target-plan.models';
import {
  defaultPlanYear,
  DeptBasis,
  distribute,
  splitDepartments,
  splitMonths,
  splitQuarters,
  suggestAverage,
  suggestBranch,
} from './plan-engine';
import { evaluate, fromInput, isFormula, toInput } from './plan-number';

const h = (
  year: number,
  target: number | null,
  actual: number | null,
  q: (number | null)[] = [null, null, null, null],
): PlanHistory => ({
  year,
  target,
  actual,
  actualQuarters: q,
  targetQuarters: [null, null, null, null],
});
const total = (parts: number[]) => parts.reduce((s, v) => s + v, 0);

describe('plan-engine', () => {
  it('distributes exactly, even when the step does not divide the total', () => {
    const parts = distribute(1_005_000_000, [1, 1, 1], 10_000_000);
    expect(total(parts)).toBe(1_005_000_000);
  });

  it('suggests the branch number from last year actual + x%', () => {
    const history = [h(2025, 80, 90), h(2026, 100, 120)];
    expect(suggestBranch(history, 2026, 'PCT_ACTUAL', 10, 'HIGHER_BETTER', 1)).toBe(132);
    expect(suggestBranch(history, 2026, 'PCT_TARGET', 10, 'HIGHER_BETTER', 1)).toBe(110);
    expect(suggestBranch(history, 2026, 'PCT_ACTUAL', 10, 'LOWER_BETTER', 1)).toBe(108);
    expect(suggestBranch(history, 2026, 'MANUAL', 10, 'HIGHER_BETTER', 1)).toBeNull();
  });

  it('keeps every department at or above its own last-year actual with MOMENTUM_FLOOR', () => {
    const depts: DeptBasis[] = [
      { departmentId: 'a', headcount: 3, history: [h(2025, null, 100), h(2026, 120, 200)] },
      { departmentId: 'b', headcount: 3, history: [h(2025, null, 300), h(2026, 300, 310)] },
    ];
    const parts = splitDepartments(550, depts, 'MOMENTUM_FLOOR', 2026, 1);
    expect(total(parts)).toBe(550);
    expect(parts[0]).toBeGreaterThanOrEqual(200);
    expect(parts[1]).toBeGreaterThanOrEqual(310);
  });

  it('falls back to headcount when no department has history', () => {
    const depts: DeptBasis[] = [
      { departmentId: 'a', headcount: 1, history: [] },
      { departmentId: 'b', headcount: 3, history: [] },
    ];
    expect(splitDepartments(400, depts, 'MOMENTUM', 2026, 1)).toEqual([100, 300]);
  });

  it('gives an average KPI the department last-year target, else the branch number', () => {
    expect(
      suggestAverage(4.5, { departmentId: 'a', headcount: 1, history: [h(2026, 4.7, 4.6)] }, 2026),
    ).toBe(4.7);
    expect(suggestAverage(4.5, { departmentId: 'b', headcount: 1, history: [] }, 2026)).toBe(4.5);
  });

  it('splits quarters by last year shape, else 1:2:3:4', () => {
    expect(splitQuarters(100, [h(2026, null, 10, [1, 1, 1, 1])], 2026, 'SEASON_PREV', 1)).toEqual([
      25, 25, 25, 25,
    ]);
    expect(splitQuarters(100, [], 2026, 'SEASON_PREV', 1)).toEqual([10, 20, 30, 40]);
    expect(splitQuarters(100, [], 2026, 'EVEN', 1)).toEqual([25, 25, 25, 25]);
  });
});

describe('plan-number', () => {
  it('types money in the chosen unit and stores VND', () => {
    expect(toInput(2_681_855_000_000, 'VND', 'trieu')).toBe('2.681.855');
    expect(fromInput('2.681.855', 'VND', 'trieu')).toBe(2_681_855_000_000);
    expect(fromInput('2,5', 'VND', 'ty')).toBe(2_500_000_000);
    expect(fromInput('4,6', 'điểm', 'trieu')).toBe(4.6);
    expect(fromInput('', 'VND', 'trieu')).toBeNull();
    expect(fromInput('-1', 'VND', 'trieu')).toBeUndefined();
    expect(fromInput('abc', 'VND', 'trieu')).toBeUndefined();
  });

  it('evaluates formulas against the row values', () => {
    const vars = { TT26: 2_438_050_000_000, CN: 2_681_855_000_000 };
    expect(isFormula('=TT26*1,1')).toBeTrue();
    expect(isFormula('+10%')).toBeTrue();
    expect(isFormula('123')).toBeFalse();
    expect(evaluate('=TT26*1,1', vars, 1e6)).toEqual({ value: 2_681_855_000_000 });
    expect(evaluate('=CN*25%', vars, 1e6)).toEqual({ value: 670_463_750_000 });
    expect(evaluate('+10%', vars, 1e6)).toEqual({ value: 2_681_855_000_000 });
    expect(evaluate('=(TT26+CN)/2', { TT26: 10, CN: 20 }, 1)).toEqual({ value: 15 });
  });

  it('reports unknown names, missing values and bad syntax', () => {
    expect(evaluate('=TT99', { TT26: 1 }, 1)).toEqual({ error: 'unknownName', name: 'TT99' });
    expect(evaluate('=MT26', { MT26: null }, 1)).toEqual({ error: 'missingValue', name: 'MT26' });
    expect(evaluate('=TT26*(', { TT26: 1 }, 1)).toEqual({ error: 'syntax' });
    expect(evaluate('=TT26-5', { TT26: 1 }, 1)).toEqual({ error: 'invalid' });
  });

  it('opens next year from October and the current year before', () => {
    expect(defaultPlanYear(new Date(2026, 11, 2))).toBe(2027);
    expect(defaultPlanYear(new Date(2026, 9, 1))).toBe(2027);
    expect(defaultPlanYear(new Date(2027, 2, 15))).toBe(2027);
  });
});

const ramp = Array.from({ length: 12 }, (_, i) => i + 1);

function history(
  year: number,
  target: number | null,
  actualMonths: (number | null)[],
): PlanHistory {
  const quarters = [0, 1, 2, 3].map((q) =>
    actualMonths.slice(q * 3, q * 3 + 3).reduce<number>((s, x) => s + (x ?? 0), 0),
  );
  return {
    year,
    target,
    actual: quarters.reduce((s, x) => s + x, 0),
    actualQuarters: quarters,
    targetQuarters:
      target === null ? [null, null, null, null] : [target / 4, target / 4, target / 4, target / 4],
    actualMonths,
    targetMonths: Array.from({ length: 12 }, () => (target === null ? null : target / 12)),
  };
}

describe('plan engine additions', () => {
  it("suggests the branch from the two-year average and splits by last year's quarter targets", () => {
    const h = [
      history(
        2025,
        600,
        ramp.map(() => 50),
      ),
      history(2026, 780, ramp),
    ];
    expect(suggestBranch(h, 2026, 'AVG2', 10, 'HIGHER_BETTER', 1)).toBe(
      Math.round(((600 + 78) / 2) * 1.1),
    );
    expect(splitQuarters(400, [history(2026, 400, ramp)], 2026, 'TARGET_PREV', 1)).toEqual([
      100, 100, 100, 100,
    ]);
  });

  it('splits a quarter into months by the same months last year, or not at all without history', () => {
    expect(splitMonths(60, 1, [history(2026, null, ramp)], 2026, 'MONTH_PREV', 1)).toEqual([
      10, 20, 30,
    ]);
    expect(splitMonths(60, 1, [history(2026, 120, ramp)], 2026, 'MONTH_TARGET_PREV', 1)).toEqual([
      20, 20, 20,
    ]);
    const twoYears = [
      history(
        2025,
        null,
        ramp.map(() => 5),
      ),
      history(2026, null, ramp),
    ];
    expect(splitMonths(60, 1, twoYears, 2026, 'MONTH_AVG', 1)!.reduce((s, x) => s + x, 0)).toBe(60);
    expect(splitMonths(60, 1, [], 2026, 'MONTH_PREV', 1)).toBeNull();
  });
});
