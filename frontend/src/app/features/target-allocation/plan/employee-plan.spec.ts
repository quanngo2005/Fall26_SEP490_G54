import { Component } from '@angular/core';
import { ComponentFixture, fakeAsync, flush, TestBed, tick } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { BehaviorSubject, NEVER, of, Subject, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { EmployeeService } from '../../../core/employee.service';
import { MyTargetsService } from '../../../core/my-targets.service';
import { EmployeeDetail } from '../../../core/employee.models';
import {
  EmployeePlan,
  EmployeePlanCell,
  EmployeePlanKpi,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { GridNotice } from '../../target-setup/plan/plan-grid.component';
import { PlanRowPickerComponent } from '../../target-setup/plan/plan-row-picker.component';
import { EmployeePlanCardsComponent } from './employee-plan-cards.component';
import { EmployeePlanPageComponent } from './employee-plan-page.component';
import { EmployeePlanReviewComponent } from './employee-plan-review.component';
import { EmployeePlanStore } from './employee-plan.store';
import { EmployeeSecondaryModalComponent } from './employee-secondary-modal.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const hist = (
  year: number,
  actual: number | null,
  quarters: (number | null)[] = [null, null, null, null],
) => ({
  year,
  target: actual,
  actual,
  actualQuarters: quarters,
  targetQuarters: [null, null, null, null],
});

function cell(
  employeeId: string,
  year: number | null,
  actual: number | null,
  quarters: (number | null)[] = [null, null, null, null],
): EmployeePlanCell {
  return {
    employeeId,
    year: { value: year, source: year === null ? null : 'USER' },
    quarters: quarters.map((v) => ({ value: v, source: v === null ? null : 'USER' })),
    history: [hist(2025, actual), hist(2026, actual, [10, 10, 10, 10])],
    responsible: true,
  };
}

function sumKpi(
  cells: EmployeePlanCell[],
  overrides: Partial<EmployeePlanKpi> = {},
): EmployeePlanKpi {
  return {
    kpiId: 'k1',
    code: 'KPI_ACC',
    name: 'Mở tài khoản',
    unit: 'TK',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupCode: 'KD',
    groupName: 'Kinh doanh',
    deptYearId: 'dy1',
    departmentStatus: 'ACTIVE',
    status: 'DRAFT',
    department: { year: 100, quarters: [20, 25, 25, 30], previousValue: null, changedAt: null },
    history: [hist(2025, 80), hist(2026, 90, [20, 20, 25, 25])],
    employees: cells,
    ...overrides,
  };
}

function avgKpi(cells: EmployeePlanCell[]): EmployeePlanKpi {
  return sumKpi(cells, {
    kpiId: 'k2',
    code: 'KPI_CSAT',
    name: 'Hài lòng',
    unit: 'điểm',
    aggregationType: 'AVG',
    deptYearId: 'dy2',
    groupName: 'Dịch vụ',
    department: { year: 4, quarters: [4, 4, 4, 4], previousValue: null, changedAt: null },
  });
}

function plan(kpis: EmployeePlanKpi[], overrides: Partial<EmployeePlan> = {}): EmployeePlan {
  return {
    departmentId: 'd1',
    departmentCode: 'D1',
    departmentName: 'Phòng Kinh doanh',
    year: 2027,
    departmentStatus: 'ACTIVE',
    status: 'DRAFT',
    anchorDeptYearId: 'dy1',
    historyYears: [2025, 2026],
    employees: [
      { id: 'e1', code: 'NV001', name: 'Nguyễn An', jobPositionName: 'RM', ackStatus: null },
      { id: 'e2', code: 'NV002', name: 'Trần Bình', jobPositionName: 'RM', ackStatus: null },
    ],
    kpis,
    ...overrides,
  };
}

const emptyPlan = () =>
  plan([
    sumKpi([cell('e1', null, 40), cell('e2', null, 60)]),
    avgKpi([cell('e1', null, 4.5), cell('e2', null, 3)]),
  ]);

function planApi(initial: EmployeePlan): jasmine.SpyObj<EmployeePlanService> {
  const api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
    'list',
    'get',
    'saveCells',
    'saveQuarters',
    'saveSecondary',
    'deleteYear',
    'publish',
    'adjust',
    'listDrafts',
    'getDraft',
    'createDraft',
    'updateDraft',
    'deleteDraft',
  ]);
  api.get.and.returnValue(of(initial));
  api.saveCells.and.returnValue(of(initial));
  api.saveQuarters.and.returnValue(of(initial));
  api.saveSecondary.and.returnValue(of(initial));
  api.publish.and.returnValue(of(undefined));
  api.adjust.and.returnValue(of(undefined));
  api.listDrafts.and.returnValue(
    of([{ id: 'v1', name: 'Bản A', updatedAt: '2026-12-08T03:00:00Z', updatedByName: 'DM' }]),
  );
  api.createDraft.and.returnValue(
    of({
      id: 'v2',
      name: 'Bản B',
      updatedAt: '',
      updatedByName: null,
      departmentId: 'd1',
      year: 2027,
      payload: '{}',
    }),
  );
  api.updateDraft.and.returnValue(
    of({
      id: 'v1',
      name: 'Bản A',
      updatedAt: '',
      updatedByName: null,
      departmentId: 'd1',
      year: 2027,
      payload: '{}',
    }),
  );
  return api;
}

describe('EmployeePlanStore', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let store: EmployeePlanStore;

  beforeEach(() => {
    localStorage.removeItem('bpms_employee_plan_prefs');
    api = planApi(emptyPlan());
    TestBed.configureTestingModule({
      providers: [EmployeePlanStore, { provide: EmployeePlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    store = TestBed.inject(EmployeePlanStore);
    store.load('d1', 2027).subscribe();
  });

  it('loads the plan and counts what is left', () => {
    expect(api.get).toHaveBeenCalledWith('d1', 2027);
    expect(store.counts()).toEqual(jasmine.objectContaining({ kpis: 2, yearDone: 0 }));
    expect(store.employeeName('e2')).toBe('Trần Bình');
    expect(store.kpisOf('e1').length).toBe(2);
  });

  it('flags a short or over SUM KPI without blocking and matches when the total is right', () => {
    const k = sumKpi([cell('e1', 30, 40), cell('e2', 50, 60)]);
    expect(store.gap(k)).toBe(-20);
    expect(store.yearDone(k)).toBeFalse();
    const matched = sumKpi([
      cell('e1', 40, 40, [10, 10, 10, 10]),
      cell('e2', 60, 60, [15, 15, 15, 15]),
    ]);
    expect(store.yearDone(matched)).toBeTrue();
    expect(store.quarterDone(matched)).toBeTrue();
    expect(store.quarterColumnGaps(matched)).toEqual([5, 0, 0, -5]);
  });

  it('suggests a SUM split that adds up and AVG numbers from the department or a better own actual', () => {
    const [sum, avg] = store.kpis();
    const parts = store.splitChanges(sum);
    expect(parts.reduce((s, c) => s + (c.value ?? 0), 0)).toBe(100);
    expect(parts.every((c) => c.source === 'SUGGESTED')).toBeTrue();
    expect(store.splitChanges(avg).map((c) => c.value)).toEqual([4.5, 4]);
  });

  it('saves a draft cell through the API before sending', () => {
    store.saveCells([{ kpiId: 'k1', employeeId: 'e1', value: 5, source: 'USER' }]);
    expect(api.saveCells).toHaveBeenCalledWith('d1', 2027, [
      { kpiId: 'k1', employeeId: 'e1', value: 5, source: 'USER' },
    ]);
  });

  it('keeps every quarter of a row typed faster than it is saved', () => {
    const answers = [new Subject<EmployeePlan>(), new Subject<EmployeePlan>()];
    const withQuarters = (...quarters: (number | null)[]) =>
      plan([sumKpi([cell('e1', 40, 40, quarters)])]);
    const shown = () => store.kpis()[0].employees[0].quarters.map((q) => q.value);
    const type = (index: number, value: number) =>
      store.saveQuarters([
        {
          kpiId: 'k1',
          employeeId: 'e1',
          quarters: shown().map((v, i) => (i === index ? value : v)),
          sources: null,
        },
      ]);
    store.setPlan(withQuarters(null, null, null, null));
    api.saveQuarters.and.returnValues(...answers);

    type(0, 8);
    type(1, 10);

    // the second save waits for the first and carries the first quarter along
    expect(api.saveQuarters.calls.mostRecent().args[2][0].quarters).toEqual([8, 10, null, null]);
    expect(answers.map((a) => a.observed)).toEqual([true, false]);
    answers[0].next(withQuarters(8, null, null, null));
    expect(shown()).toEqual([8, 10, null, null]);
    expect(store.saving()).toBeTrue();
    answers[1].next(withQuarters(8, 10, null, null));
    expect(shown()).toEqual([8, 10, null, null]);
    expect(store.saving()).toBeFalse();
  });

  it('puts the old number back when it was not saved', () => {
    api.saveCells.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    store.saveCells([{ kpiId: 'k1', employeeId: 'e1', value: 5, source: 'USER' }]);
    expect(store.kpis()[0].employees[0].year.value).toBeNull();
    expect(store.message()?.kind).toBe('error');
  });

  it('fills empty quarters in the department quarter shape and clears them again', () => {
    store.setPlan(plan([sumKpi([cell('e1', 40, 40), cell('e2', null, 60)])]));
    expect(store.fillEmptyQuarters()).toBe(4);
    const rows = api.saveQuarters.calls.mostRecent().args[2];
    expect(rows[0].quarters).toEqual([8, 10, 10, 12]);
    expect(rows[0].sources).toEqual(['SUGGESTED', 'SUGGESTED', 'SUGGESTED', 'SUGGESTED']);

    store.setPlan(plan([sumKpi([cell('e1', 40, 40, [8, 10, 10, 12])])]));
    expect(store.clearQuarters(() => true, true, 'x')).toBe(1);
    expect(api.saveQuarters.calls.mostRecent().args[2][0].quarters).toEqual([
      null,
      null,
      null,
      null,
    ]);
  });

  it('re-splits a changed department number in current proportions and can undo it', fakeAsync(() => {
    store.setPlan(
      plan([
        sumKpi([cell('e1', 30, 40), cell('e2', 50, 60)], {
          department: {
            year: 160,
            quarters: [40, 40, 40, 40],
            previousValue: 80,
            changedAt: '2026-12-08',
          },
        }),
      ]),
    );
    expect(store.changedKpis().length).toBe(1);
    expect(store.splitDifference(store.kpis()[0])).toBe(2);
    expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.value)).toEqual([60, 100]);
    expect(store.canUndo()).toBeTrue();
    store.undo();
    expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.value)).toEqual([30, 50]);
    flush();
  }));

  it('fills quarters that add up to every department quarter, whatever the rounding', () => {
    const years = [114, 119, 112, 114];
    const cells = years.map((y, i) => cell(`e${i}`, y, 40));
    const department = {
      year: 459,
      quarters: [104, 109, 113, 133],
      previousValue: null,
      changedAt: null,
    };
    store.setPlan(plan([sumKpi(cells, { department })]));
    store.fillEmptyQuarters();

    const rows = api.saveQuarters.calls.mostRecent().args[2].map((r) => r.quarters.map((v) => v!));
    expect(rows.map((r) => r.reduce((s, v) => s + v, 0))).toEqual(years);
    expect([0, 1, 2, 3].map((i) => rows.reduce((s, r) => s + r[i], 0))).toEqual(
      department.quarters,
    );
  });

  it('balances an over KPI to exactly the department number, three ways, quarters following', () => {
    const sug = (c: ReturnType<typeof cell>) => ({
      ...c,
      year: { ...c.year, source: 'SUGGESTED' as const },
    });
    store.setPlan(
      plan([
        sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), sug(cell('e2', 80, 60, [20, 20, 20, 20]))]),
      ]),
    );
    const k = store.kpis()[0];
    expect(store.gap(k)).toBe(20);
    const total = (cells: { employeeId: string; value: number | null }[] | null) =>
      k.employees.reduce(
        (t, e) =>
          t + (cells?.find((c) => c.employeeId === e.employeeId)?.value ?? e.year.value ?? 0),
        0,
      );
    expect(store.balanceChanges(k, 'KEEP_OWN')).toEqual([
      { kpiId: 'k1', employeeId: 'e2', value: 60, source: 'SUGGESTED' },
    ]);
    expect(total(store.balanceChanges(k, 'PROPORTIONAL'))).toBe(100);
    expect(total(store.balanceChanges(k, 'PREV_ACTUAL'))).toBe(100);
    expect(store.balance(k, 'KEEP_OWN')).toBe(1);
    expect(
      api.saveQuarters.calls.mostRecent().args[2][0].quarters.reduce((a, b) => a! + b!, 0),
    ).toBe(60);
    // suggest uses the same rule: an over KPI is brought back to the department number
    expect(total(store.splitChanges(k))).toBe(100);
  });

  it('shares what is left with who has no number yet, but not with the manager or who was set to 0', () => {
    const manager = cell('e3', null, null);
    const k = sumKpi([cell('e1', 40, 40), cell('e2', null, 60), manager]);
    store.setPlan(plan([k]));
    expect(store.splitChanges(k).map((c) => [c.employeeId, c.value])).toEqual([['e2', 60]]);
    expect(store.balanceChanges(k, 'EVEN')?.map((c) => [c.employeeId, c.value])).toEqual([
      ['e1', 50],
      ['e2', 50],
    ]);
    // these keep to who has a number
    expect(store.balanceChanges(k, 'PROPORTIONAL')?.map((c) => c.employeeId)).toEqual(['e1']);

    const none = sumKpi([cell('e1', 40, 40), cell('e2', 0, 60), manager]);
    expect(store.balanceChanges(none, 'KEEP_OWN')).toBeNull();
  });

  it('treats an empty or 0 employee as not assigned', () => {
    store.setPlan(
      plan([
        sumKpi([cell('e1', 100, 40, [20, 25, 25, 30]), cell('e2', null, 60), cell('e3', 0, 10)]),
      ]),
    );
    const k = store.kpis()[0];
    expect(store.assigned(k).map((e) => e.employeeId)).toEqual(['e1']);
    expect(store.yearDone(k)).toBeTrue();
    expect(store.quarterDone(k)).toBeTrue();
    expect(['e1', 'e2', 'e3'].every((e) => store.employeeDone(e, 'quarter'))).toBeTrue();
    // matched KPI: suggesting changes nothing, the unassigned people stay out
    expect(store.splitChanges(k)).toEqual([]);
  });

  it('needs no number for the quarters before somebody received the KPI, once the year is sent', () => {
    const kpis = [
      sumKpi([cell('e1', 90, 40, [20, 25, 25, 20]), cell('e2', 10, 0, [null, null, null, 10])]),
    ];
    store.setPlan(plan(kpis));
    expect(store.quarterDone(store.kpis()[0])).toBeFalse();
    store.setPlan(plan(kpis, { status: 'SENT' }));
    expect(store.quarterDone(store.kpis()[0])).toBeTrue();
  });

  it('takes a level that differs by quarter as split, once the year is sent', () => {
    const kpis = [
      sumKpi([cell('e1', 90, 80, [80, 80, 90, 90])], { aggregationType: 'RATIO', unit: '%' }),
    ];
    store.setPlan(plan(kpis));
    expect(store.quarterDone(store.kpis()[0])).toBeFalse();
    store.setPlan(plan(kpis, { status: 'SENT' }));
    expect(store.quarterDone(store.kpis()[0])).toBeTrue();
  });

  it('keeps 0 as a real target on a lower-is-better KPI', () => {
    store.setPlan(
      plan([
        sumKpi([cell('e1', 0, 0, [0, 0, 0, 0]), cell('e2', 0, 1, [0, 0, 0, 0])], {
          direction: 'LOWER_BETTER',
          department: { year: 0, quarters: [0, 0, 0, 0], previousValue: null, changedAt: null },
        }),
      ]),
    );
    const k = store.kpis()[0];
    expect(store.assigned(k).length).toBe(2);
    expect(store.quarterDone(k)).toBeTrue();
  });

  it('cannot balance when the typed numbers alone exceed the department number', () => {
    store.setPlan(plan([sumKpi([cell('e1', 70, 40), cell('e2', 50, 60)])]));
    expect(store.balanceChanges(store.kpis()[0], 'KEEP_OWN')).toBeNull();
    expect(store.balance(store.kpis()[0], 'KEEP_OWN')).toBeNull();
  });

  it('clears suggested year numbers only', () => {
    store.setPlan(
      plan([
        sumKpi([
          { ...cell('e1', 30, 40), year: { value: 30, source: 'SUGGESTED' } },
          cell('e2', 50, 60),
        ]),
      ]),
    );
    expect(store.clearSuggestedYear()).toBe(1);
    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', employeeId: 'e1', value: null, source: null },
    ]);
  });

  it('keeps changes on screen after sending and sends them again with a reason', () => {
    store.setPlan(
      plan(
        [
          sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), cell('e2', 60, 60, [15, 15, 15, 15])], {
            status: 'ACTIVE',
          }),
        ],
        { status: 'SENT' },
      ),
    );
    store.saveCells([{ kpiId: 'k1', employeeId: 'e1', value: 50, source: 'USER' }]);
    expect(api.saveCells).not.toHaveBeenCalled();
    expect(store.yearOf(store.kpis()[0], 'e1')).toBe(50);
    expect(store.dirty().has('k1')).toBeTrue();

    store.sendAgain('BM tăng số').subscribe();
    expect(api.adjust).toHaveBeenCalledWith(
      'dy1',
      [
        { employeeId: 'e1', year: 50, q1: 10, q2: 10, q3: 10, q4: 10 },
        { employeeId: 'e2', year: 60, q1: 15, q2: 15, q3: 15, q4: 15 },
      ],
      'BM tăng số',
    );
    expect(api.get).toHaveBeenCalledTimes(2);
  });

  it('leaves the numbers of someone who left alone, and counts them', () => {
    const left = { ...cell('e2', 40, 60, [10, 10, 10, 10]), responsible: false };
    const kpi = () => store.kpis()[0];
    store.setPlan(
      plan([sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), left], { status: 'ACTIVE' })], {
        status: 'SENT',
      }),
    );
    // the department has 100: everything missing goes to the one who stays
    expect(store.balance(kpi(), 'PROPORTIONAL')).toBe(1);
    expect([store.yearOf(kpi(), 'e1'), store.yearOf(kpi(), 'e2')]).toEqual([60, 40]);
    expect(store.splitDifference(kpi())).toBe(1);
    expect([store.yearOf(kpi(), 'e1'), store.yearOf(kpi(), 'e2')]).toEqual([60, 40]);

    store.saveCells([{ kpiId: 'k1', employeeId: 'e2', value: 5, source: 'USER' }]);
    store.clearQuarters(() => true, true, 'x');
    expect(store.yearOf(kpi(), 'e2')).toBe(40);
    expect(store.cell(kpi(), 'e2')!.quarters.map((q) => q.value)).toEqual([10, 10, 10, 10]);

    store.removeAllEmployeesFromKpi('k1');
    expect(kpi().employees.map((e) => e.employeeId)).toEqual(['e2']);
  });

  it('publishes through the anchor department year', () => {
    store.publish().subscribe();
    expect(api.publish).toHaveBeenCalledWith('dy1');
  });

  it('saves versions and puts a saved version back on screen', fakeAsync(() => {
    store.loadDrafts();
    expect(store.drafts().length).toBe(1);
    store.saveVersion(false);
    expect(api.createDraft).toHaveBeenCalled();
    expect(store.activeDraftId()).toBe('v2');
    store.saveVersion(true);
    expect(api.updateDraft).toHaveBeenCalledWith(
      'v2',
      jasmine.objectContaining({ payload: jasmine.any(String) }),
    );

    api.getDraft.and.returnValue(
      of({
        id: 'v1',
        name: 'Bản A',
        updatedAt: '',
        updatedByName: null,
        departmentId: 'd1',
        year: 2027,
        payload: JSON.stringify({
          version: 1,
          cells: [{ kpiId: 'k1', employeeId: 'e1', value: 70, source: 'USER' }],
          quarters: [{ kpiId: 'k1', employeeId: 'e1', quarters: [10, 20, 20, 20], sources: null }],
        }),
      }),
    );
    store.openVersion('v1');
    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', employeeId: 'e1', value: 70, source: 'USER' },
    ]);
    expect(api.saveQuarters).toHaveBeenCalled();
    expect(store.activeDraftId()).toBe('v1');
    flush();
  }));

  it('reads numbers, formulas and errors in the chosen money unit', () => {
    const k = sumKpi([cell('e1', null, 40)], {
      unit: 'VND',
      department: {
        year: 100_000_000,
        quarters: [0, 0, 0, 0],
        previousValue: null,
        changedAt: null,
      },
    });
    expect(store.read('2', k, 'e1')).toEqual({ value: 2_000_000 });
    expect(store.read('=PB*0,5', k, 'e1')).toEqual({ value: 50_000_000 });
    expect('error' in store.read('abc', k, 'e1')).toBeTrue();
    expect('error' in store.read('=XYZ', k, 'e1')).toBeTrue();
    store.setPrefs({ money: 'ty' });
    expect(store.unitLabel('VND')).toBe('tỷ đồng');
  });

  it('shows rounded numbers with the unit in words and keeps the full number to type', () => {
    expect(store.format(12_345_600_000, 'VND')).toBe('12.346');
    expect(store.raw(12_345_600_000, 'VND')).toBe('12.345,6');
    expect(store.withUnit(12_345_600_000, 'VND')).toBe('12.346 triệu đồng');
    expect(store.withUnit(12, 'TK')).toBe('12 tài khoản');
  });

  it('lets a done message go after 5 seconds and keeps an error', fakeAsync(() => {
    store.notify('ok', 'Đã lưu');
    tick(4999);
    expect(store.message()?.text).toBe('Đã lưu');
    tick(1);
    expect(store.message()).toBeNull();

    store.notify('ok', 'Đã lưu');
    store.notify('error', 'Hỏng');
    tick(5000);
    expect(store.message()).toEqual({ kind: 'error', text: 'Hỏng' });
  }));

  it('reports a failed save', () => {
    api.saveCells.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({ status: 422, error: { message: 'Sai', errors: ['chi tiết'] } }),
      ),
    );
    store.saveCells([{ kpiId: 'k1', employeeId: 'e1', value: 5, source: 'USER' }]);
    expect(store.message()).toEqual({ kind: 'error', text: 'Sai chi tiết' });
  });
});

describe('EmployeePlanPageComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let fixture: ComponentFixture<EmployeePlanPageComponent>;
  let page: HTMLElement;
  let navigate: jasmine.Spy;
  const params = new BehaviorSubject(convertToParamMap({ year: '2027' }));

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      (b.getAttribute('aria-label') ?? b.textContent)?.includes(text),
    ) as HTMLButtonElement;

  function create(initial: EmployeePlan, step: string | null = null): void {
    api = planApi(initial);
    const employees = jasmine.createSpyObj<EmployeeService>('EmployeeService', ['me']);
    employees.me.and.returnValue(
      of({ departmentId: 'd1', departmentName: 'Phòng Kinh doanh' } as EmployeeDetail),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: EmployeeService, useValue: employees },
        { provide: EmployeePlanService, useValue: api },
        { provide: MyTargetsService, useValue: { received: () => of([]) } },
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: params,
            snapshot: { queryParamMap: convertToParamMap(step ? { step } : {}) },
          },
        },
      ],
    }).overrideComponent(EmployeePlanPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeePlanPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  it('loads the DM department plan with the three steps and the KPI table', () => {
    create(emptyPlan());
    expect(api.get).toHaveBeenCalledWith('d1', 2027);
    expect(page.querySelector('.breadcrumb')?.textContent).toContain('Giao chỉ tiêu cho nhân viên');
    expect(page.querySelector('.breadcrumb')?.textContent).toContain('Phòng Kinh doanh');
    expect(page.querySelector('h1')?.textContent).toBe('2027');
    expect(page.querySelectorAll('.step').length).toBe(3);
    expect(page.textContent).toContain('KPI_ACC');
    expect(page.textContent).toContain('KPI_CSAT');
  });

  it('adds secondary targets on top of the primary split from the dialog', () => {
    const withPrimary = plan([
      sumKpi([
        { ...cell('e1', 40, 40), secondary: { year: 5, quarters: [1, 1, 1, 2] } },
        cell('e2', 60, 60),
      ]),
      sumKpi([cell('e1', null, 3), cell('e2', 50, 50)], {
        kpiId: 'k3',
        code: 'KPI_NEW',
        deptYearId: 'dy3',
        department: { year: 50, quarters: [10, 10, 15, 15], previousValue: null, changedAt: null },
      }),
      avgKpi([cell('e1', 4, 4.5)]),
    ]);
    create(withPrimary);
    buttonWith('Chỉ tiêu phụ').click();
    fixture.detectChanges();
    const dialog = fixture.debugElement.query(By.directive(EmployeeSecondaryModalComponent))
      .nativeElement as HTMLElement;
    expect(dialog.textContent).toContain(
      'Chỉ tiêu chính 100 / phòng 100 · Chỉ tiêu phụ 5 · Tổng 105 (105% chỉ tiêu phòng)',
    );
    expect(dialog.querySelectorAll('select option').length).toBe(2);

    const inputs = dialog.querySelectorAll<HTMLInputElement>('td input');
    inputs[1].value = '1.000';
    inputs[1].dispatchEvent(new Event('change'));
    inputs[1].value = '-3';
    inputs[1].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(inputs[1].value).toBe('1.000');
    expect(dialog.querySelector('[role=alert]')?.textContent).toBe('Giá trị không hợp lệ.');
    expect(dialog.textContent).toContain('Chỉ tiêu phụ 1.005');

    Array.from(dialog.querySelectorAll('button'))
      .find((b) => b.textContent?.includes('Áp dụng'))!
      .click();
    fixture.detectChanges();
    expect(dialog.textContent).toContain('Chỉ tiêu phụ 10 ');

    // another KPI: someone without a primary target gets one, and the first KPI's edits are kept
    const select = dialog.querySelector('select') as HTMLSelectElement;
    select.value = 'k3';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(dialog.textContent).toContain('Nguyễn An');
    const first = dialog.querySelector<HTMLInputElement>('td input')!;
    first.value = '7';
    first.dispatchEvent(new Event('change'));
    select.value = 'k1';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(dialog.textContent).toContain('Chỉ tiêu phụ 10 ');
    Array.from(dialog.querySelectorAll('button'))
      .find((b) => b.textContent?.includes('Lưu chỉ tiêu phụ'))!
      .click();
    fixture.detectChanges();
    expect(api.saveSecondary).toHaveBeenCalledWith('d1', 2027, [
      { kpiId: 'k1', employeeId: 'e2', year: 6, quarters: null },
      { kpiId: 'k1', employeeId: 'e1', year: 4, quarters: null },
      { kpiId: 'k3', employeeId: 'e1', year: 7, quarters: null },
    ]);
    expect(page.querySelector('app-employee-secondary-modal')).toBeNull();

    buttonWith('Chỉ tiêu phụ').click();
    fixture.detectChanges();
    (page.querySelector('.modal-backdrop') as HTMLElement).click();
    fixture.detectChanges();
    expect(page.querySelector('app-employee-secondary-modal')).toBeNull();
  });

  it('fills empty cells from the suggest menu and moves between steps', fakeAsync(() => {
    create(emptyPlan());
    buttonWith('Gợi ý').click();
    fixture.detectChanges();
    buttonWith('Điền ô trống').click();
    fixture.detectChanges();
    expect(api.saveCells).toHaveBeenCalled();
    expect(page.querySelector('.message')?.textContent).toContain('Đã điền 4 số gợi ý.');

    buttonWith('Chia quý').click();
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledWith(
      [],
      jasmine.objectContaining({ queryParams: { step: 'quarter' } }),
    );
    expect(page.querySelector('tr[data-row="k1"]')).not.toBeNull();
    expect(page.querySelector('tr[data-row="k2"]')).toBeNull();

    buttonWith('Theo nhân viên').click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Nguyễn An');
    flush();
  }));

  it('clears the suggested numbers of the step from the toolbar', fakeAsync(() => {
    create(
      plan([
        sumKpi([
          { ...cell('e1', 30, 40), year: { value: 30, source: 'SUGGESTED' } },
          cell('e2', 50, 60),
        ]),
      ]),
    );
    expect(buttonWith('Xoá gợi ý').title).toBe('Xoá gợi ý (1)');
    buttonWith('Xoá gợi ý').click();
    fixture.detectChanges();
    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', employeeId: 'e1', value: null, source: null },
    ]);
    expect(page.querySelector('.message')?.textContent).toContain('Đã xoá 1 số gợi ý.');
    flush();
  }));

  it('saves a new version from the header', fakeAsync(() => {
    create(emptyPlan());
    buttonWith('Lưu phiên bản').click();
    fixture.detectChanges();
    buttonWith('Lưu thành phiên bản mới').click();
    expect(api.createDraft).toHaveBeenCalledWith('d1', 2027, null, jasmine.any(String));
    flush();
  }));

  it('waits for the branch when the department numbers are not published', () => {
    create(plan([], { departmentStatus: 'DRAFT' }));
    expect(page.textContent).toContain('Chỉ tiêu năm 2027 của phòng chưa được phát hành.');
  });

  it('says when the branch changed a number and splits the difference', fakeAsync(() => {
    create(
      plan([
        sumKpi([cell('e1', 30, 40), cell('e2', 50, 60)], {
          department: {
            year: 160,
            quarters: [40, 40, 40, 40],
            previousValue: 80,
            changedAt: '2026-12-08',
          },
        }),
      ]),
    );
    expect(page.querySelector('.banner')?.textContent).toContain(
      'Chi nhánh đã đổi chỉ tiêu KPI_ACC của phòng',
    );
    expect(page.querySelector('.banner')?.textContent).toContain('80 → 160');
    buttonWith('Chia phần chênh').click();
    expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.value)).toEqual([60, 100]);
    flush();
  }));

  it('filters by group and employee and counts what each status leaves', () => {
    create(emptyPlan());
    fixture.detectChanges();
    const choose = (dropdown: string, option: string) => {
      page.querySelector<HTMLElement>(`[role="combobox"][aria-label="${dropdown}"]`)!.click();
      fixture.detectChanges();
      [...page.querySelectorAll<HTMLElement>('[role="option"]')]
        .find((o) => o.textContent?.includes(option))!
        .click();
      fixture.detectChanges();
    };
    const rows = () =>
      [...page.querySelectorAll('tr[data-row]')].map((r) => r.getAttribute('data-row'));
    const counts = () =>
      [...page.querySelectorAll('app-plan-filters [role="radio"] .n')].map((n) => n.textContent);
    expect(counts()).toEqual(['2', '2', '0']);

    choose('Nhóm', 'Kinh doanh');
    expect(counts()).toEqual(['1', '1', '0']);
    expect(page.querySelector('.result')?.textContent).toBe('1/2 KPI');

    choose('Nhân viên', 'Trần Bình');
    expect(rows()).toContain('k1|e2');
    expect(rows()).not.toContain('k1|e1');
    expect(buttonWith('Xoá số · Trần Bình')).toBeDefined();
    expect(buttonWith('Xoá số đã chia')).toBeUndefined();

    buttonWith('Theo nhân viên').click();
    fixture.detectChanges();
    expect(page.querySelectorAll('.scope').length).toBe(1);
    expect(page.querySelector('.result')?.textContent).toBe('1/2 nhân viên');

    buttonWith('Bỏ lọc').click();
    fixture.detectChanges();
    expect(page.querySelectorAll('.scope').length).toBe(2);
  });

  it('opens the first KPI with something left, and every KPI on demand', () => {
    create(emptyPlan());
    fixture.detectChanges();
    const open = () =>
      Array.from(page.querySelectorAll('tr[aria-expanded="true"]')).map((r) =>
        r.getAttribute('data-row'),
      );
    expect(open()).toEqual(['k1']);
    buttonWith('Hiển thị').click();
    fixture.detectChanges();
    buttonWith('Mở tất cả').click();
    fixture.detectChanges();
    expect(open()).toEqual(['k1', 'k2']);
  });

  describe('review step', () => {
    it('blocks publishing until every KPI matches', () => {
      create(emptyPlan(), 'review');
      expect(
        fixture.debugElement.query(
          (d) => d.componentInstance instanceof EmployeePlanReviewComponent,
        ),
      ).not.toBeNull();
      expect(page.textContent).toContain('KPI cần xử lý');
      expect(page.textContent).toContain('Chưa gửi được');
      expect(buttonWith('Gửi cho').disabled).toBeTrue();
      expect(api.publish).not.toHaveBeenCalled();
    });

    it('blocks an average easier than the department until the year is sent', () => {
      const kpis = [avgKpi([cell('e1', 3.5, null, [3.5, 3.5, 3.5, 3.5])])];
      create(plan(kpis), 'review');
      expect(page.textContent).toContain('1 nhân viên được giao dễ hơn chỉ tiêu phòng 4');
      expect(buttonWith('Gửi cho').disabled).toBeTrue();
      const store = fixture.debugElement.injector.get(EmployeePlanStore);
      store.plan.set(plan(kpis, { status: 'SENT' }));
      expect(store.yearDone(store.kpis()[0])).toBeTrue();
    });

    it('publishes after the confirm when everything matches', () => {
      const ready = plan([
        sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), cell('e2', 60, 60, [15, 15, 15, 15])]),
      ]);
      create(ready, 'review');
      expect(page.textContent).not.toContain('KPI cần xử lý');
      expect(page.textContent).toContain('1 KPI đã giao đủ');
      expect(buttonWith('Gửi cho 2 nhân viên').disabled).toBeFalse();
      buttonWith('Gửi cho').click();
      fixture.detectChanges();
      expect(page.querySelector('.confirm-dialog')).not.toBeNull();
      api.publish.and.returnValue(NEVER);
      const send = page.querySelector('.confirm-dialog .button-primary') as HTMLButtonElement;
      send.click();
      send.click();
      expect(api.publish).toHaveBeenCalledOnceWith('dy1');
    });

    it('balances an over KPI from the review and opens a KPI to fix', () => {
      create(
        plan([
          sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), cell('e2', 80, 60, [20, 20, 20, 20])]),
        ]),
        'review',
      );
      expect(page.textContent).toContain('Vượt số phòng 20');
      buttonWith('Mở sửa').click();
      fixture.detectChanges();
      expect(page.querySelector<HTMLInputElement>('.search input')?.value).toBe('KPI_ACC');
    });

    it('opens the transfer of a sent year, for everyone or one employee, and shows its result', fakeAsync(() => {
      const sent = plan(
        [
          sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), cell('e2', 60, 60, [15, 15, 15, 15])], {
            status: 'ACTIVE',
          }),
        ],
        { status: 'SENT' },
      );
      history.replaceState({ notice: 'Đã chuyển chỉ tiêu của NV1.' }, '');
      create(sent);
      expect(page.textContent).toContain('Đã chuyển chỉ tiêu của NV1.');
      history.replaceState(null, '');

      buttonWith('Chuyển chỉ tiêu…').click();
      expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2027, 'transfer'], {
        queryParams: {},
      });
      page.querySelector<HTMLButtonElement>('.step')!.click();
      fixture.detectChanges();
      buttonWith('Theo nhân viên').click();
      fixture.detectChanges();
      const [employee] = Array.from(page.querySelectorAll('.scope'));
      expect(employee.textContent).toContain('Nguyễn An');
      employee.querySelector<HTMLButtonElement>('.act')!.click();
      expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2027, 'transfer'], {
        queryParams: { from: 'e1' },
      });
      flush();
    }));

    it('needs a reason to send changes again after publishing', () => {
      const sent = plan(
        [
          sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), cell('e2', 60, 60, [15, 15, 15, 15])], {
            status: 'ACTIVE',
          }),
        ],
        { status: 'SENT' },
      );
      create(sent, 'review');
      const store = fixture.debugElement.injector.get(EmployeePlanStore);
      store.saveCells([{ kpiId: 'k1', employeeId: 'e1', value: 45, source: 'USER' }]);
      fixture.detectChanges();
      expect(page.textContent?.match(/Đã sửa/g)?.length).toBe(1);
      buttonWith('Gửi lại cho nhân viên').click();
      fixture.detectChanges();
      expect(page.textContent).toContain('Nhập lý do');
      const input = page.querySelector('.reason input') as HTMLInputElement;
      input.value = 'Điều chỉnh giữa kỳ';
      input.dispatchEvent(new Event('input'));
      buttonWith('Gửi lại cho nhân viên').click();
      expect(api.adjust).toHaveBeenCalledWith('dy1', jasmine.any(Array), 'Điều chỉnh giữa kỳ');
    });
  });
});

describe('EmployeePlanCardsComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let store: EmployeePlanStore;
  let fixture: ComponentFixture<EmployeePlanCardsComponent>;
  let host: HTMLElement;
  let notices: GridNotice[];

  function create(initial: EmployeePlan, inputs: Record<string, string> = {}): void {
    localStorage.removeItem('bpms_employee_plan_prefs');
    api = planApi(initial);
    TestBed.configureTestingModule({
      providers: [EmployeePlanStore, { provide: EmployeePlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    store = TestBed.inject(EmployeePlanStore);
    store.load('d1', 2027).subscribe();
    notices = [];
    fixture = TestBed.createComponent(EmployeePlanCardsComponent);
    fixture.componentInstance.notify.subscribe((n) => notices.push(n));
    set(inputs);
    host = fixture.nativeElement as HTMLElement;
  }

  function set(inputs: Record<string, string>): void {
    Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
    fixture.detectChanges();
  }

  function openAll(): void {
    fixture.componentInstance.expandAll();
    fixture.detectChanges();
  }

  const rowIds = () =>
    Array.from(host.querySelectorAll('tr[data-row]')).map((r) => r.getAttribute('data-row'));
  const text = (el: Element | null | undefined) => el?.textContent?.replace(/\s+/g, ' ').trim();
  const buttonWith = (label: string) =>
    Array.from(host.querySelectorAll('button')).find((b) =>
      (b.getAttribute('aria-label') ?? b.textContent)?.includes(label),
    )!;

  /** Cell of a row under a heading; `last` takes the last column of that name (the plan, not last year). */
  function at(rowId: string, heading: string, last = false): HTMLElement {
    const headings = Array.from(host.querySelectorAll('thead tr:last-child th')).map(text);
    const c = last ? headings.lastIndexOf(heading) : headings.indexOf(heading);
    return host.querySelector(`tr[data-row="${rowId}"] td[data-c="${c}"]`) as HTMLElement;
  }

  function click(cell: HTMLElement): void {
    cell.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 1 }));
    fixture.detectChanges();
  }

  function startEdit(cell: HTMLElement): HTMLInputElement | null {
    click(cell);
    cell.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
    fixture.detectChanges();
    return cell.querySelector('input.grid-editor');
  }

  function type(cell: HTMLElement, value: string): void {
    const editor = startEdit(cell)!;
    editor.value = value;
    editor.dispatchEvent(new Event('input'));
    editor.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
    fixture.detectChanges();
  }

  const typedPlan = () => plan([sumKpi([cell('e1', 30, 40), cell('e2', 50, 60)])]);

  describe('year by KPI', () => {
    it('lists the KPIs by group and opens one on its employees', () => {
      create(emptyPlan());
      expect(Array.from(host.querySelectorAll('.band')).map(text)).toEqual([
        'Kinh doanh',
        'Dịch vụ',
      ]);
      expect(rowIds()).toEqual(['k1', 'k2']);

      click(at('k1', 'KPI / nhân viên'));
      expect(rowIds()).toEqual(['k1', 'k1|e1', 'k1|e2', 'k2']);
      expect(text(at('k1|e1', 'KPI / nhân viên'))).toBe('Nguyễn AnNV001');
      click(at('k1', 'KPI / nhân viên'));
      expect(rowIds()).toEqual(['k1', 'k2']);
    });

    it('shows the department number, what is given and what is left', () => {
      create(typedPlan());
      expect(text(at('k1', 'Đơn vị'))).toBe('tài khoản');
      expect(text(at('k1', 'Chỉ tiêu', true))).toBe('100');
      expect(text(at('k1', 'Chênh lệch'))).toBe('+11,1%');
      expect(text(at('k1', 'Đã chia'))).toContain('80');
      expect(text(at('k1', 'Đã chia').querySelector('em'))).toBe('thiếu 20');
      expect(text(host.querySelector('app-adjust-sheet header'))).toContain('0/1 KPI đã chia xong');

      store.setPlan(plan([sumKpi([cell('e1', 70, 40), cell('e2', 50, 60)])]));
      fixture.detectChanges();
      expect(text(at('k1', 'Đã chia').querySelector('em.over'))).toBe('vượt 20');

      store.setPlan(plan([sumKpi([cell('e1', 40, 40), cell('e2', 60, 60)])]));
      fixture.detectChanges();
      expect(text(at('k1', 'Đã chia'))).toBe('100');
      expect(at('k1', 'Đã chia').querySelector('[aria-label="Đã chia đủ"]')).not.toBeNull();

      store.setPlan(plan([avgKpi([cell('e1', 3.5, null), cell('e2', 4, null)])]));
      fixture.detectChanges();
      expect(text(at('k2', 'Đã chia').querySelector('em'))).toBe('dễ hơn phòng');
    });

    it('does not let the manager change the number of the department', () => {
      create(typedPlan());
      expect(startEdit(at('k1', 'Chỉ tiêu', true))).toBeNull();
      expect(notices).toEqual([{ kind: 'error', text: 'Ô này chỉ đọc.', refused: true }]);
    });

    it('rounds an amount in the table and edits the full number', () => {
      create(
        plan([sumKpi([cell('e1', 12_345_600_000, 40), cell('e2', null, 60)], { unit: 'VND' })]),
      );
      openAll();
      const amount = at('k1|e1', 'Chỉ tiêu', true);
      expect(text(amount)).toBe('12.346');
      expect(startEdit(amount)!.value).toBe('12.345,6');
      type(amount, '12.345,7');
      expect(api.saveCells).toHaveBeenCalledOnceWith('d1', 2027, [
        { kpiId: 'k1', employeeId: 'e1', value: 12_345_700_000, source: 'USER' },
      ]);
    });

    it('takes a formula over the row and refuses text', () => {
      create(typedPlan());
      openAll();
      type(at('k1|e1', 'Chỉ tiêu', true), '=PB*45%');
      expect(api.saveCells.calls.mostRecent().args[2][0].value).toBe(45);
      type(at('k1|e2', 'Chỉ tiêu', true), 'abc');
      expect(notices.at(-1)?.kind).toBe('error');
      expect(api.saveCells).toHaveBeenCalledTimes(1);
    });

    it('clears the picked employee, or everyone once the pick is let go', () => {
      create(typedPlan());
      openAll();
      const name = at('k1|e1', 'KPI / nhân viên');
      click(name);
      expect(host.querySelector('tr.picked')?.getAttribute('data-row')).toBe('k1|e1');
      buttonWith('Xoá số · Nguyễn An').click();
      expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
        { kpiId: 'k1', employeeId: 'e1', value: null, source: null },
      ]);

      click(name);
      expect(host.querySelector('tr.picked')).toBeNull();
      buttonWith('Xoá số đã chia').click();
      expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.employeeId)).toEqual([
        'e1',
        'e2',
      ]);
    });

    it('fills the empty employees of one KPI', () => {
      create(emptyPlan());
      click(at('k1', 'KPI / nhân viên'));
      buttonWith('Gợi ý chia').click();
      const cells = api.saveCells.calls.mostRecent().args[2];
      expect(cells.every((c) => c.kpiId === 'k1' && c.source === 'SUGGESTED')).toBeTrue();
      expect(cells.reduce((s, c) => s + (c.value ?? 0), 0)).toBe(100);
      expect(notices).toEqual([{ kind: 'ok', text: 'Đã điền 2 số gợi ý.' }]);
    });

    it('splits a KPI that adds up evenly, over what was typed too', () => {
      create(
        plan([
          sumKpi([cell('e1', 70, 40), cell('e2', 10, 60), cell('e3', null, null)]),
          avgKpi([]),
        ]),
      );
      click(at('k1', 'KPI / nhân viên'));
      buttonWith('Chia đều').click();
      // e3, the manager, has neither a number nor a result last year
      expect(
        api.saveCells.calls.mostRecent().args[2].map((c) => [c.employeeId, c.value, c.source]),
      ).toEqual([
        ['e1', 50, 'SUGGESTED'],
        ['e2', 50, 'SUGGESTED'],
      ]);
    });

    it('brings the employees back to the department number, or says it cannot', () => {
      create(typedPlan());
      openAll();
      const method = host.querySelector('select.method') as HTMLSelectElement;
      buttonWith('Chia lại cho đủ').click();
      expect(notices).toEqual([
        { kind: 'error', text: jasmine.stringContaining('Không cân được') as unknown as string },
      ]);

      method.value = 'PROPORTIONAL';
      buttonWith('Chia lại cho đủ').click();
      const cells = api.saveCells.calls.mostRecent().args[2];
      expect(cells.reduce((s, c) => s + (c.value ?? 0), 0)).toBe(100);
    });

    it('takes one employee, or every employee, off a KPI', () => {
      create(typedPlan());
      openAll();
      host.querySelector<HTMLButtonElement>('[aria-label="Bỏ KPI_ACC khỏi Nguyễn An"]')!.click();
      expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
        { kpiId: 'k1', employeeId: 'e1', value: null, source: null },
      ]);
      store.setPlan(typedPlan());
      fixture.detectChanges();
      host
        .querySelector<HTMLButtonElement>('[aria-label="Bỏ KPI_ACC khỏi mọi nhân viên"]')!
        .click();
      expect(api.saveCells.calls.mostRecent().args[2].length).toBe(2);
    });

    it('locks the row of someone who left', () => {
      create(plan([sumKpi([cell('e1', 60, 40), { ...cell('e2', 40, 60), responsible: false }])]));
      openAll();
      const number = at('k1|e2', 'Chỉ tiêu', true);
      expect(number.querySelector('.cell-lock')).not.toBeNull();
      expect(number.title).toBe('Không còn phụ trách KPI này, số giữ nguyên');
      expect(at('k1|e1', 'Chỉ tiêu', true).querySelector('.cell-lock')).toBeNull();
      expect(startEdit(at('k1|e2', 'Chỉ tiêu', true))).toBeNull();
      expect(host.querySelector('[aria-label="Bỏ KPI_ACC khỏi Trần Bình"]')).toBeNull();
      expect(startEdit(at('k1|e1', 'Chỉ tiêu', true))).not.toBeNull();
    });

    it('offers the employees a KPI does not have yet', () => {
      create(plan([sumKpi([cell('e1', 30, 40)])]));
      openAll();
      const picker = fixture.debugElement.query(By.directive(PlanRowPickerComponent));
      const { options, pick } = picker.componentInstance as PlanRowPickerComponent;
      expect(options()).toEqual([{ id: 'e2', label: 'Trần Bình', sub: 'NV002', category: 'RM' }]);
      pick.emit(['e2']);
      fixture.detectChanges();
      expect(rowIds()).toEqual(['k1', 'k1|e1', 'k1|e2']);
    });

    it('finds a KPI by its code or an employee, and by what is left to do', () => {
      create(plan([sumKpi([cell('e1', 100, 40)]), avgKpi([cell('e2', null, 4)])]), {
        query: 'bình',
      });
      expect(rowIds()).toEqual(['k2']);
      set({ query: 'kpi_acc' });
      expect(rowIds()).toEqual(['k1']);
      set({ query: '', filter: 'open' });
      expect(rowIds()).toEqual(['k2']);
      set({ filter: 'done' });
      expect(rowIds()).toEqual(['k1']);
      set({ query: 'không có' });
      expect(host.querySelector('.empty')?.textContent).toBe('Không có mục nào khớp bộ lọc.');
    });
  });

  describe('quarters by KPI', () => {
    const quarterPlan = () =>
      plan([
        sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), cell('e2', 60, 60, [15, 15, 15, null])]),
        avgKpi([cell('e1', 4, 4)]),
      ]);

    it('splits only the KPIs that add up and shows what each quarter still has to give', () => {
      create(quarterPlan(), { step: 'quarter' });
      expect(rowIds()).toEqual(['k1']);
      openAll();
      expect(rowIds()).toEqual(['k1', 'k1|e1', 'k1|e2', 'k1||gap']);
      expect(text(at('k1', 'Đã chia'))).toContain('1/2 người');
      expect(text(at('k1|e2', 'Cả năm'))).toBe('60');
      expect(text(at('k1|e2', 'Đã chia').querySelector('em'))).toBe('thiếu 15');
      expect([1, 2, 3, 4].map((n) => text(at('k1||gap', `Quý ${n}`, true)))).toEqual([
        '-5',
        '0',
        '0',
        '20',
      ]);
      expect(host.querySelector('app-plan-period-chart')).not.toBeNull();
    });

    describe('of a balance', () => {
      const department = {
        year: 600,
        quarters: [540, 560, 580, 600],
        previousValue: null,
        changedAt: null,
      };
      const loans = (...cells: EmployeePlanCell[]) =>
        plan([sumKpi(cells, { aggregationType: 'BALANCE', department })]);
      const sent = () => api.saveQuarters.calls.mostRecent().args[2].map((r) => r.quarters);

      it('ends on the year of each employee', () => {
        create(
          loans(
            cell('e1', 200, 40, [180, 190, 195, 200]),
            cell('e2', 400, 60, [360, 370, 385, 410]),
          ),
          { step: 'quarter' },
        );
        openAll();
        expect(host.querySelector('.linked')?.textContent).toContain('Tự lấy theo cả năm');
        expect(at('k1|e1', 'Quý 4', true).querySelector('.cell-link')).not.toBeNull();
        expect(text(at('k1|e1', 'Đã chia'))).toBe('4/4 quý');
        expect(at('k1|e2', 'Quý 4', true).classList).toContain('tone-off');
        expect(text(at('k1|e2', 'Đã chia').querySelector('em'))).toBe('vượt 10');
        expect(host.querySelector('app-plan-period-chart')).toBeNull();
      });

      it('shares every quarter of the department by the years', () => {
        create(
          loans(
            cell('e1', 200, 40, [null, 200, null, 200]),
            cell('e2', 400, 60, [null, null, null, 400]),
          ),
          { step: 'quarter' },
        );
        openAll();
        buttonWith('Gợi ý chia').click();
        expect(sent()).toEqual([
          [180, 200, 193, 200],
          [360, 360, 387, 400],
        ]);

        buttonWith('Xoá').click();
        expect(sent()).toEqual([[null, null, null, 200]]);
      });

      it('takes its last quarter along with the year, unless another number is there', () => {
        create(
          loans(
            cell('e1', 200, 40, [180, 190, 195, 200]),
            cell('e2', 400, 60, [360, 370, 385, 410]),
          ),
        );
        api.saveCells.and.returnValue(NEVER);
        store.saveCells([
          { kpiId: 'k1', employeeId: 'e1', value: 210, source: 'USER' },
          { kpiId: 'k1', employeeId: 'e2', value: 390, source: 'USER' },
        ]);
        const quarters = store.kpis()[0].employees.map((e) => e.quarters.map((q) => q.value));
        expect(quarters).toEqual([
          [180, 190, 195, 210],
          [360, 370, 385, 410],
        ]);
      });
    });

    it('ticks a target of 0 that nobody needs to receive', () => {
      const department = { year: 0, quarters: [0, 0, 0, 0], previousValue: null, changedAt: null };
      create(plan([sumKpi([cell('e1', null, 0)], { department })]), { step: 'quarter' });
      expect(text(at('k1', 'Đã chia'))).toBe('0');
      expect(at('k1', 'Đã chia').querySelector('[role=img]')).not.toBeNull();
    });

    it('saves a typed quarter with the other quarters of the row', () => {
      create(quarterPlan(), { step: 'quarter' });
      openAll();
      type(at('k1|e2', 'Quý 4', true), '=NAM-Q1-Q2-Q3');
      expect(api.saveQuarters).toHaveBeenCalledOnceWith('d1', 2027, [
        {
          kpiId: 'k1',
          employeeId: 'e2',
          quarters: [15, 15, 15, 15],
          sources: ['USER', 'USER', 'USER', 'USER'],
        },
      ]);
      expect(api.saveCells).not.toHaveBeenCalled();
    });

    it('cannot split an employee without a year number', () => {
      create(plan([sumKpi([cell('e1', null, 40)])]), { step: 'quarter' });
      openAll();
      expect(startEdit(at('k1|e1', 'Quý 1', true))).toBeNull();
    });

    it('follows the picked employee in the chart and its clear button', () => {
      create(quarterPlan(), { step: 'quarter' });
      openAll();
      const heading = () => text(host.querySelector('app-plan-period-chart header b'));
      expect(heading()).toContain('Mở tài khoản theo quý');
      expect(heading()).not.toContain('Nguyễn An');
      expect(buttonWith('Xoá số đã chia')).toBeDefined();

      click(at('k1|e1', 'KPI / nhân viên'));
      expect(heading()).toContain('Mở tài khoản theo quý · Nguyễn An');
      buttonWith('Xoá số · Nguyễn An').click();
      expect(api.saveQuarters.calls.mostRecent().args[2]).toEqual([
        {
          kpiId: 'k1',
          employeeId: 'e1',
          quarters: [null, null, null, null],
          sources: [null, null, null, null],
        },
      ]);
    });

    it('fills the empty quarters of the KPI', () => {
      create(quarterPlan(), { step: 'quarter' });
      openAll();
      buttonWith('Gợi ý chia').click();
      expect(api.saveQuarters.calls.mostRecent().args[2][0].quarters).toEqual([15, 15, 15, 15]);
      expect(notices).toEqual([{ kind: 'ok', text: 'Đã điền 1 số gợi ý.' }]);
    });
  });

  describe('by employee', () => {
    const twoKpis = () =>
      plan([sumKpi([cell('e1', 44, 40), cell('e2', 50, 60)]), avgKpi([cell('e1', 4, 4)])]);
    const scope = (name: string) =>
      Array.from(host.querySelectorAll<HTMLElement>('.scope')).find((s) =>
        s.textContent?.includes(name),
      )!;

    it('lists the KPIs of each employee with how many are given and the growth', () => {
      create(twoKpis(), { view: 'emp' });
      expect(host.querySelectorAll('.scope').length).toBe(2);
      expect(text(scope('Nguyễn An').querySelector('.scope-count'))).toBe('2/2 KPI được giao');
      expect(text(scope('Nguyễn An').querySelector('.scope-growth'))).toBe('+10,0%');
      expect(text(scope('Trần Bình').querySelector('.scope-growth'))).toBe('−16,7%');
      expect(rowIds()).toEqual([]);

      scope('Nguyễn An').querySelector<HTMLButtonElement>('.scope-name')!.click();
      fixture.detectChanges();
      expect(rowIds()).toEqual(['k1|e1', 'k2|e1']);
      expect(text(at('k1|e1', 'Nhân viên / KPI'))).toBe('KPI_ACCMở tài khoản');
      expect(text(at('k1|e1', 'Đơn vị'))).toBe('tài khoản');
    });

    it('clears the picked KPI of the employee, or all of them', () => {
      create(twoKpis(), { view: 'emp' });
      openAll();
      const plain = () =>
        scope('Nguyễn An').querySelector<HTMLButtonElement>('.act[aria-label^="Xoá số"]')!;
      expect(plain().getAttribute('aria-label')).toBe('Xoá số');
      plain().click();
      expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.kpiId)).toEqual(['k1', 'k2']);

      click(at('k1|e1', 'Nhân viên / KPI'));
      expect(plain().getAttribute('aria-label')).toBe('Xoá số · KPI_ACC');
      plain().click();
      expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
        { kpiId: 'k1', employeeId: 'e1', value: null, source: null },
      ]);
    });

    it('fills the empty numbers of one employee', () => {
      create(emptyPlan(), { view: 'emp' });
      openAll();
      scope('Trần Bình').querySelector<HTMLButtonElement>('.act')!.click();
      const cells = api.saveCells.calls.mostRecent().args[2];
      expect(cells.map((c) => [c.kpiId, c.employeeId])).toEqual([
        ['k1', 'e2'],
        ['k2', 'e2'],
      ]);
    });

    it('offers an employee the KPIs they do not have', () => {
      create(twoKpis(), { view: 'emp' });
      openAll();
      const picker = fixture.debugElement.queryAll(By.directive(PlanRowPickerComponent)).at(-1)!
        .componentInstance as PlanRowPickerComponent;
      expect(picker.options().map((o) => [o.id, o.sub])).toEqual([['k2', 'điểm']]);
    });

    it('says how many KPIs still have quarters to split', () => {
      create(plan([sumKpi([cell('e1', 40, 40), cell('e2', 60, 60, [15, 15, 15, 15])])]), {
        view: 'emp',
        step: 'quarter',
      });
      expect(text(scope('Nguyễn An').querySelector('.scope-count'))).toBe('Còn 1 KPI');
      expect(text(scope('Trần Bình').querySelector('.scope-count'))).toBe('1/1 KPI được giao');
      set({ filter: 'open' });
      expect(host.querySelectorAll('.scope').length).toBe(1);

      fixture.componentInstance.openFirstPending();
      fixture.detectChanges();
      expect(rowIds()).toEqual(['k1|e1']);
    });
  });
});
