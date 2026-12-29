import { EmployeeNumbers } from '../../../core/target-change.models';
import { addUp, Outlook, outlookOf, paceOf, total } from './outlook';

describe('addUp', () => {
  const person = (more: Partial<Outlook>): Outlook => ({
    target: 10,
    actual: 1,
    value: 4,
    speed: 2,
    ...more,
  });

  it('adds the people who have a forecast', () => {
    const nothingYet = person({ actual: 0, value: null, speed: null });
    expect(addUp([person({}), person({}), nothingYet])).toEqual({
      target: 30,
      actual: 2,
      value: 8,
      speed: 4,
    });
  });

  it('has no speed while nobody has a finished month', () => {
    expect(addUp([person({ speed: null }), person({ speed: null })]).speed).toBeNull();
    expect(addUp([]).value).toBeNull();
  });
});

describe('outlookOf', () => {
  const kpi = { unit: 'TK', direction: 'HIGHER_BETTER' as const };
  /** 18 January: one account opened by An. */
  const clock = { done: 0, share: 18 / 31 };
  const person = (id: string, january: number, actual: number): EmployeeNumbers => {
    const months = [january, ...Array.from({ length: 11 }, () => 12)];
    return {
      employeeId: id,
      year: total(months),
      quarters: [0, 3, 6, 9].map((from) => total(months.slice(from, from + 3))),
      months,
      actuals: [actual, ...Array.from({ length: 11 }, () => null)],
      quarterActuals: [actual, null, null, null],
      yearActual: actual,
      secondary: [0, 0, 0, 0],
    };
  };
  const forecasts = (people: EmployeeNumbers[]) =>
    people.map((p) => outlookOf(kpi, p, 2027, 0, clock, paceOf(people)).value);

  it("keeps everybody's forecast when targets move between them", () => {
    const before = forecasts([person('an', 10, 1), person('binh', 9, 2)]);
    expect(forecasts([person('an', 7, 1), person('binh', 12, 2)])).toEqual(before);
    expect(before[1]).toBeCloseTo(2 * before[0]!, 6);
  });

  it('counts only the months somebody still works in the department', () => {
    const people = [person('an', 10, 1), person('binh', 9, 2)];
    const all = outlookOf(kpi, people[0], 2027, 0, clock, paceOf(people)).value!;
    const january = outlookOf(kpi, people[0], 2027, 0, clock, paceOf(people, 1)).value!;
    expect(january).toBeLessThan(all);
    expect(january).toBeCloseTo(31 / 18, 6);
  });
});
