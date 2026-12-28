import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { of } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanDepartmentCell,
  PlanKpi,
  PlanValue,
  PlanVersionDetail,
  VersionRow,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { isSplit, straightLine, wholeOf } from './plan-engine';
import { PlanGridComponent } from './plan-grid.component';
import { PlanMonthComponent } from './plan-month.component';
import { PlanQuarterComponent } from './plan-quarter.component';
import { TargetPlanStore } from './target-plan.store';

type Row = (number | null)[];
const values = (row: Row): PlanValue[] =>
  row.map((value) => ({ value, source: value === null ? null : 'USER' }));
const EMPTY: Row = [null, null, null, null];

/** Loans were 960 at the end of 2026: 560 in the first department, 400 in the second. */
const history = (closing: number) => [
  {
    year: 2026,
    target: null,
    actual: closing,
    actualQuarters: [null, null, null, closing],
    targetQuarters: EMPTY,
  },
];
const department = (
  departmentId: string,
  year: number,
  closing: number,
  quarters: Row,
): PlanDepartmentCell => ({
  departmentId,
  eligible: true,
  headcount: 3,
  deptYearId: `y-${departmentId}`,
  year: { value: year, source: 'USER' },
  quarters: values(quarters),
  months: values(Array.from({ length: 12 }, () => null)),
  history: history(closing),
});

function loans(first: Row, second: Row): YearPlan {
  const total = (i: number) =>
    first[i] === null && second[i] === null ? null : (first[i] ?? 0) + (second[i] ?? 0);
  const kpi: PlanKpi = {
    kpiId: 'k',
    code: 'KPI_LOAN_OUTSTANDING',
    name: 'Dư nợ cuối kỳ',
    unit: 'KH',
    aggregationType: 'BALANCE',
    direction: 'HIGHER_BETTER',
    groupCode: 'G',
    groupName: 'Kinh doanh',
    branchYearId: 'by',
    status: 'DRAFT',
    year: { value: 1000, source: 'USER' },
    quarters: values([0, 1, 2, 3].map(total)),
    months: values(Array.from({ length: 12 }, () => null)),
    history: history(960),
    departments: [department('d1', 600, 560, first), department('d2', 400, 400, second)],
  };
  return {
    branchId: 'br1',
    branchCode: 'CN',
    year: 2027,
    hasYearPeriod: true,
    status: 'DRAFT',
    historyYears: [2026],
    departments: [
      { id: 'd1', code: 'P1', name: 'Phòng Một' },
      { id: 'd2', code: 'P2', name: 'Phòng Hai' },
    ],
    kpis: [kpi],
    catalog: [],
  };
}

describe('a balance in the plan of the branch', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let store: TargetPlanStore;
  let page: HTMLElement;

  function open(plan: YearPlan): void {
    localStorage.removeItem('bpms_target_plan_prefs');
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'saveQuarters',
      'saveMonths',
      'saveVersionCells',
    ]);
    api.saveQuarters.and.returnValue(of(plan));
    api.saveMonths.and.returnValue(of(plan));
    TestBed.configureTestingModule({
      providers: [TargetPlanStore, { provide: TargetPlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    store = TestBed.inject(TargetPlanStore);
    store.branchId.set('br1');
    store.setPlan(plan);
  }

  function render(
    step: typeof PlanQuarterComponent | typeof PlanMonthComponent,
  ): ComponentFixture<PlanQuarterComponent | PlanMonthComponent> {
    const fixture = TestBed.createComponent<PlanQuarterComponent | PlanMonthComponent>(step);
    fixture.componentInstance.expandAll();
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
    return fixture;
  }

  const cell = (row: string, heading: string): HTMLElement => {
    const headings = [...page.querySelectorAll('thead tr:last-child th')].map((th) =>
      th.textContent!.trim(),
    );
    return page.querySelector(`tr[data-row="${row}"]`)!.children[
      headings.lastIndexOf(heading)
    ] as HTMLElement;
  };
  const textOf = (row: string, heading: string) =>
    [...cell(row, heading).querySelectorAll('.was, .cell-text, .given, em')]
      .map((e) => e.textContent!.trim())
      .filter(Boolean)
      .join(' ');
  const isLinked = (row: string, heading: string) =>
    !!cell(row, heading).querySelector('.cell-link');
  const button = (label: string) =>
    [...page.querySelectorAll('button')].find((b) => b.textContent?.includes(label));
  const sent = () => api.saveQuarters.calls.mostRecent().args[2];

  it('is shared out like a total, but ends on its last period', () => {
    const balance = { aggregationType: 'BALANCE' } as const;
    expect(isSplit(balance)).toBeTrue();
    expect(isSplit({ aggregationType: 'AVG' })).toBeFalse();
    expect(wholeOf(balance, [1, 2, 3, 9])).toBe(9);
    expect(wholeOf(balance, [1, 2, 3, null])).toBeNull();
    expect(wholeOf({ aggregationType: 'SUM' }, [1, 2, null, 9])).toBe(12);
  });

  it('grows in a straight line between the numbers there are', () => {
    expect(straightLine(560, [null, null, null, 600], 1)).toEqual([570, 580, 590, 600]);
    expect(straightLine(560, [null, 600, null, 640], 1)).toEqual([580, 600, 620, 640]);
    // nothing is known of last year
    expect(straightLine(null, [null, null, 640], 1)).toEqual([640, 640, 640]);
    // money goes in steps, less than a step in whole numbers
    expect(straightLine(0, [null, null, 100], 10)).toEqual([30, 70, 100]);
    expect(straightLine(0, [null, null, 6], 10)).toEqual([2, 4, 6]);
  });

  it('shows where the last quarter comes from, and where it differs from the year', () => {
    open(loans([570, 580, 590, 600], [400, 400, null, 430]));
    render(PlanQuarterComponent);

    expect(page.querySelector('.linked')?.textContent).toContain(
      'Tự lấy theo cả năm, vẫn sửa được',
    );
    expect(isLinked('k|d1', 'Quý 4')).toBeTrue();
    expect(cell('k|d1', 'Quý 4').classList).toContain('ed');
    expect(textOf('k|d1', 'Đã chia')).toBe('4/4 quý');
    expect(isLinked('k|d2', 'Quý 4')).toBeFalse();
    expect(cell('k|d2', 'Quý 4').classList).toContain('tone-off');
    expect(textOf('k|d2', 'Đã chia')).toBe('3/4 quý vượt 30');
    // the branch is the total of the departments, quarter by quarter
    expect(textOf('k', 'Quý 1')).toBe('970');
    expect(isLinked('k', 'Quý 4')).toBeFalse();
    expect(textOf('k', 'Đã chia')).toBe('1/2 phòng vượt 30');
    expect(store.quarterDone(store.kpis()[0], 'd1')).toBeTrue();
    // no shares and no chart: they say nothing about a balance
    expect(page.querySelector('[data-row="k||share"]')).toBeNull();
    expect(page.querySelector('app-plan-period-chart')).toBeNull();
  });

  it('fills the quarters up to the year and empties them again', () => {
    open(loans([null, null, null, 600], [410, null, null, 400]));
    render(PlanQuarterComponent);

    button('Tăng đều đến cuối năm')!.click();
    expect(sent().map((r) => r.quarters)).toEqual([
      [570, 580, 590, 600],
      [410, 407, 403, 400],
    ]);
    expect(sent()[0].sources).toEqual(['SUGGESTED', 'SUGGESTED', 'SUGGESTED', 'USER']);

    button('Xoá số đã chia')!.click();
    expect(sent().map((r) => r.quarters)).toEqual([
      [null, null, null, 600],
      [null, null, null, 400],
    ]);
  });

  it('ends every quarter on its last month', () => {
    open(loans([570, 580, 590, 600], [400, 400, 400, 400]));
    const fixture = render(PlanMonthComponent);
    expect(textOf('k|d1', 'Tháng 1')).toBe('');
    expect(textOf('k|d1', 'Tháng 3')).toBe('570');
    expect(isLinked('k|d1', 'Tháng 3')).toBeTrue();
    expect(textOf('k|d1', 'Đã chia')).toBe('1/3 tháng thiếu 2');

    const grid = fixture.debugElement.query(By.directive(PlanGridComponent));
    grid.triggerEventHandler('commit', [
      { rowId: 'k|d1', colKey: 'plan-0-0', value: 562 },
      { rowId: 'k|d1', colKey: 'plan-0-1', value: 566 },
    ]);
    expect(api.saveMonths.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k', departmentId: 'd1', quarter: 1, months: [562, 566, 570] },
    ]);

    // another number at the end of the quarter waits on screen
    api.saveMonths.calls.reset();
    grid.triggerEventHandler('commit', [
      { rowId: 'k|d2', colKey: 'plan-0-0', value: 400 },
      { rowId: 'k|d2', colKey: 'plan-0-1', value: 400 },
      { rowId: 'k|d2', colKey: 'plan-0-2', value: 410 },
    ]);
    fixture.detectChanges();
    expect(api.saveMonths).not.toHaveBeenCalled();
    expect(textOf('k|d2', 'Đã chia')).toBe('3/3 tháng vượt 10');

    store.fillEmptyMonths(store.kpis()[0]);
    const line = api.saveMonths.calls.mostRecent().args[2];
    expect(line.slice(0, 2).map((r) => r.months)).toEqual([
      [563, 567, 570],
      [573, 577, 580],
    ]);
  });

  it('moves the year of a version with the last quarter, and goes back to the numbers in effect', () => {
    const row = (departmentId: string | null, applied: number[], last: number): VersionRow => {
      const value = (v: number, before: number) => ({ value: v, applied: before, editable: true });
      return {
        departmentId,
        year: value(last, applied[3]),
        quarters: applied.map((v, i) => value(i === 3 ? last : v, v)),
        months: Array.from({ length: 12 }, () => ({
          value: null,
          applied: null,
          editable: false,
        })),
      };
    };
    const plan = loans([570, 580, 590, 600], [400, 400, 400, 400]);
    const version = {
      id: 'v2',
      number: 2,
      name: 'Tăng dư nợ',
      status: 'DRAFT',
      year: 2027,
      periods: [],
      kpis: [
        {
          kpiId: 'k',
          code: 'KPI_LOAN_OUTSTANDING',
          name: 'Dư nợ cuối kỳ',
          unit: 'KH',
          aggregationType: 'BALANCE',
          branch: row(null, [970, 980, 990, 1000], 1030),
          departments: [row('d1', [570, 580, 590, 600], 600), row('d2', [400, 400, 400, 400], 430)],
        },
      ],
    } as unknown as PlanVersionDetail;
    open({ ...plan, status: 'ACTIVE' });
    api.saveVersionCells.and.returnValue(of(version));
    store.openPlanVersion(version);
    render(PlanQuarterComponent);

    expect(page.querySelector('.linked')?.textContent).toContain('Tự đổi theo quý 4');
    expect(textOf('k', 'Cả năm')).toBe('1.000 → 1.030');
    expect(textOf('k|d2', 'Cả năm')).toBe('400 → 430');
    expect(isLinked('k|d2', 'Cả năm')).toBeTrue();
    expect(textOf('k|d1', 'Cả năm')).toBe('600');
    expect(isLinked('k|d2', 'Quý 4')).toBeFalse();
    expect(textOf('k|d2', 'Đã chia')).toBe('4/4 quý');
    expect(button('Tăng đều')).toBeUndefined();

    button('Trả về số đang áp dụng')!.click();
    expect(api.saveVersionCells).toHaveBeenCalledOnceWith(
      'v2',
      [1, 2, 3, 4].map((index) => ({
        kpiId: 'k',
        departmentId: 'd2',
        periodType: 'QUARTER',
        index,
        value: 400,
      })),
    );
  });
});
