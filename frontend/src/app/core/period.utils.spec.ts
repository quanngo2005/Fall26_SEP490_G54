import { of } from 'rxjs';
import { EvaluationPeriodOption } from './evaluation.models';
import { PagedResult } from './paged-result.model';
import {
  fetchAllPages,
  findQuarterPeriod,
  findYearPeriod,
  periodQuarter,
  periodYear,
} from './period.utils';

const period = (periodType: string, startDate: string): EvaluationPeriodOption =>
  ({ id: `${periodType}-${startDate}`, periodType, startDate }) as EvaluationPeriodOption;

describe('period utils', () => {
  it('finds the year and quarter periods of a year', () => {
    const periods = [
      period('YEAR', '2026-01-01'),
      period('QUARTER', '2026-04-01'),
      period('QUARTER', '2027-04-01'),
    ];
    expect(periodYear(periods[1])).toBe(2026);
    expect(periodQuarter(periods[1])).toBe(2);
    expect(findYearPeriod(periods, 2026)).toBe(periods[0]);
    expect(findYearPeriod(periods, 2027)).toBeUndefined();
    expect(findQuarterPeriod(periods, 2027, 2)).toBe(periods[2]);
    expect(findQuarterPeriod(periods, 2026, 1)).toBeUndefined();
  });

  it('loads every page of a paged endpoint', () => {
    const pages: Record<number, PagedResult<number>> = {
      1: { items: [1, 2], page: 1, pageSize: 2, totalCount: 3 } as PagedResult<number>,
      2: { items: [3], page: 2, pageSize: 2, totalCount: 3 } as PagedResult<number>,
    };
    let all: number[] = [];
    fetchAllPages((page) => of(pages[page])).subscribe((items) => (all = items));
    expect(all).toEqual([1, 2, 3]);
  });
});
