import { PlanHistory } from '../../../core/target-plan.models';
import {
  defaultPlanYear,
  DeptBasis,
  distribute,
  shares,
  splitDepartments,
  splitMonths,
  matchQuarters,
  splitQuarters,
  suggestBranch,
} from './plan-engine';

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

  it('keeps the level of an average KPI, never worse than last year', () => {
    const level = (target: number | null, actual: number | null, lower = false) =>
      suggestBranch(
        [h(2026, target, actual)],
        2026,
        'PCT_ACTUAL',
        10,
        lower ? 'LOWER_BETTER' : 'HIGHER_BETTER',
        1,
        'AVG',
      );
    expect(level(98, 92.2)).toBe(98);
    expect(level(2.8, 2.844)).toBe(2.85);
    expect(level(null, 4.45)).toBe(4.45);
    expect(level(3.5, 3.65, true)).toBe(3.5);
    expect(level(3.5, 3.219, true)).toBe(3.21);
    expect(level(null, null)).toBeNull();
    // one number for the whole branch still grows
    const count = [h(2026, 100, 120)];
    expect(suggestBranch(count, 2026, 'PCT_ACTUAL', 10, 'HIGHER_BETTER', 1, 'NO_AGGREGATION')).toBe(
      132,
    );
  });

  it('splits quarters by last year shape, else 1:2:3:4', () => {
    expect(splitQuarters(100, [h(2026, null, 10, [1, 1, 1, 1])], 2026, 'SEASON_PREV', 1)).toEqual([
      25, 25, 25, 25,
    ]);
    expect(splitQuarters(100, [], 2026, 'SEASON_PREV', 1)).toEqual([10, 20, 30, 40]);
    expect(splitQuarters(100, [], 2026, 'EVEN', 1)).toEqual([25, 25, 25, 25]);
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
  it('matches the quarters of several rows to the column totals without touching typed cells', () => {
    const typed = [false, false, false, false];
    const open = [true, true, true, true];
    const totals = [20, 20, 20, 20];
    const rows = [
      [6, 5, 5, 4],
      [10, 10, 10, 10],
      [5, 5, 5, 5],
    ];
    const matched = matchQuarters([rows[0], rows[1], [5, 5, 5, 5]], [typed, open, open], totals, 1);
    expect(matched[0]).toEqual(rows[0]);
    expect(matched.map((r) => r.reduce((s, v) => s + v, 0))).toEqual([20, 40, 20]);
    expect([0, 1, 2, 3].map((i) => matched.reduce((s, r) => s + r[i], 0))).toEqual(totals);

    // rows that do not add up to the totals yet stay as they are
    expect(matchQuarters([rows[0]], [open], totals, 1)).toEqual([rows[0]]);
  });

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

  it('opens next year from October and the current year before', () => {
    expect(defaultPlanYear(new Date(2026, 11, 2))).toBe(2027);
    expect(defaultPlanYear(new Date(2026, 9, 1))).toBe(2027);
    expect(defaultPlanYear(new Date(2027, 2, 15))).toBe(2027);
  });

  it('gives whole percentages that add up to 100, or none without a total', () => {
    expect(shares([1, 1, 1, null])).toEqual([34, 33, 33, 0]);
    expect(shares([30, 33, 35, 42])).toEqual([21, 24, 25, 30]);
    expect(shares([null, 0])).toEqual([null, null]);
  });
});
