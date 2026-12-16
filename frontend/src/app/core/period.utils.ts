import { expand, Observable, reduce } from 'rxjs';
import { EvaluationPeriodOption } from './evaluation.models';
import { PagedResult } from './paged-result.model';

const MAX_PAGE_SIZE = 100;

/** Loads every page of a paged endpoint (the API clamps the page size to 100). */
export function fetchAllPages<T>(
  load: (page: number, pageSize: number) => Observable<PagedResult<T>>,
): Observable<T[]> {
  return load(1, MAX_PAGE_SIZE).pipe(
    expand((result) =>
      result.page * result.pageSize < result.totalCount ? load(result.page + 1, MAX_PAGE_SIZE) : [],
    ),
    reduce((all, result) => [...all, ...result.items], [] as T[]),
  );
}

export function periodYear(period: EvaluationPeriodOption): number {
  return Number(period.startDate.slice(0, 4));
}

export function periodQuarter(period: EvaluationPeriodOption): number {
  return Math.floor((Number(period.startDate.slice(5, 7)) - 1) / 3) + 1;
}

export function findYearPeriod(
  periods: readonly EvaluationPeriodOption[],
  year: number,
): EvaluationPeriodOption | undefined {
  return periods.find((p) => p.periodType === 'YEAR' && periodYear(p) === year);
}

export function findQuarterPeriod(
  periods: readonly EvaluationPeriodOption[],
  year: number,
  quarter: number,
): EvaluationPeriodOption | undefined {
  return periods.find(
    (p) => p.periodType === 'QUARTER' && periodYear(p) === year && periodQuarter(p) === quarter,
  );
}
