import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeeDetail } from '../../../core/employee.models';
import {
  EmployeePlan,
  EmployeePlanCell,
  EmployeePlanKpi,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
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
    expect(store.counts()).toEqual(
      jasmine.objectContaining({ kpis: 2, yearDone: 0, missingCells: 4 }),
    );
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

  it('fills empty quarters in the department quarter shape and clears them again', () => {
    store.setPlan(plan([sumKpi([cell('e1', 40, 40), cell('e2', null, 60)])]));
    expect(store.fillEmptyQuarters()).toBe(1);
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

  it('re-splits a changed department number in current proportions and can undo it', () => {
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
    // matched KPI: suggesting changes nothing, the unassigned people stay out
    expect(store.splitChanges(k)).toEqual([]);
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

  it('publishes through the anchor department year', () => {
    store.publish().subscribe();
    expect(api.publish).toHaveBeenCalledWith('dy1');
  });

  it('saves versions and puts a saved version back on screen', () => {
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
  });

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
    expect(store.unitLabel('VND')).toBe('tỷ đ');
  });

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
      b.textContent?.includes(text),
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

  it('loads the DM department plan with the three steps and the KPI cards', () => {
    create(emptyPlan());
    expect(api.get).toHaveBeenCalledWith('d1', 2027);
    expect(page.querySelector('h1')?.textContent).toContain(
      'Giao chỉ tiêu 2027 · Phòng Kinh doanh',
    );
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
      avgKpi([cell('e1', 4, 4.5)]),
      sumKpi([cell('e1', null, 3), cell('e2', 50, 50)], {
        kpiId: 'k3',
        code: 'KPI_NEW',
        deptYearId: 'dy3',
        department: { year: 50, quarters: [10, 10, 15, 15], previousValue: null, changedAt: null },
      }),
    ]);
    create(withPrimary);
    buttonWith('+ Chỉ tiêu phụ').click();
    fixture.detectChanges();
    const dialog = fixture.debugElement.query(By.directive(EmployeeSecondaryModalComponent))
      .nativeElement as HTMLElement;
    expect(dialog.textContent).toContain(
      'Chính 100 / BM 100 · Phụ 5 · Mục tiêu nội bộ 105 (105% số BM)',
    );
    expect(dialog.querySelectorAll('select option').length).toBe(2);

    const inputs = dialog.querySelectorAll<HTMLInputElement>('td input');
    inputs[1].value = '1.000';
    inputs[1].dispatchEvent(new Event('change'));
    inputs[1].value = '-3';
    inputs[1].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(dialog.textContent).toContain('Phụ 1.005');

    Array.from(dialog.querySelectorAll('button'))
      .find((b) => b.textContent?.includes('Áp dụng'))!
      .click();
    fixture.detectChanges();
    expect(dialog.textContent).toContain('Phụ 10 ');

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
    expect(dialog.textContent).toContain('Phụ 10 ');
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

    buttonWith('+ Chỉ tiêu phụ').click();
    fixture.detectChanges();
    (page.querySelector('.modal-backdrop') as HTMLElement).click();
    fixture.detectChanges();
    expect(page.querySelector('app-employee-secondary-modal')).toBeNull();
  });

  it('fills empty cells from the suggest menu and moves between steps', () => {
    create(emptyPlan());
    buttonWith('Gợi ý').click();
    fixture.detectChanges();
    buttonWith('Điền ô trống').click();
    fixture.detectChanges();
    expect(api.saveCells).toHaveBeenCalled();

    buttonWith('Tiếp: Chia quý').click();
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledWith(
      [],
      jasmine.objectContaining({ queryParams: { step: 'quarter' } }),
    );
    expect(page.textContent).toContain('giữ số năm ở mỗi quý');

    buttonWith('Theo nhân viên').click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Nguyễn An');
  });

  it('saves a new version from the header', () => {
    create(emptyPlan());
    buttonWith('Lưu phiên bản').click();
    fixture.detectChanges();
    buttonWith('Lưu thành phiên bản mới').click();
    expect(api.createDraft).toHaveBeenCalledWith('d1', 2027, null, jasmine.any(String));
  });

  it('waits for the BM when the department numbers are not published', () => {
    create(plan([], { departmentStatus: 'DRAFT' }));
    expect(page.textContent).toContain('chưa được BM phát hành');
  });

  it('shows the BM change banner and splits the difference', () => {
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
    buttonWith('Chia phần chênh').click();
    expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.value)).toEqual([60, 100]);
  });

  it('opens a KPI card and clears only the picked employee', () => {
    create(plan([sumKpi([cell('e1', 40, 40), cell('e2', 60, 60)])]));
    const cards = fixture.debugElement.query(
      (d) => d.componentInstance instanceof EmployeePlanCardsComponent,
    ).componentInstance as EmployeePlanCardsComponent;
    cards.expandAll();
    fixture.detectChanges();
    expect(page.querySelector('app-plan-grid')).not.toBeNull();
    expect(buttonWith('Xoá số nhân viên')).toBeDefined();
    buttonWith('Xoá số nhân viên').click();
    expect(api.saveCells.calls.mostRecent().args[2].length).toBe(2);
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

    it('publishes after the confirm when everything matches', () => {
      const ready = plan([
        sumKpi([cell('e1', 40, 40, [10, 10, 10, 10]), cell('e2', 60, 60, [15, 15, 15, 15])]),
      ]);
      create(ready, 'review');
      expect(page.textContent).toContain('Sẵn sàng gửi');
      buttonWith('Gửi cho').click();
      fixture.detectChanges();
      expect(page.querySelector('.confirm-dialog')).not.toBeNull();
      (page.querySelector('.confirm-dialog .button-primary') as HTMLButtonElement).click();
      fixture.detectChanges();
      expect(api.publish).toHaveBeenCalledWith('dy1');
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
      expect(page.querySelector<HTMLInputElement>('input.search')?.value).toBe('KPI_ACC');
    });

    it('opens the transfer of a sent year, for everyone or one employee, and shows its result', () => {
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
      page.querySelector<HTMLButtonElement>('article [aria-expanded="false"]')?.click();
      fixture.detectChanges();
      const perEmployee = Array.from(page.querySelectorAll('.card-actions button')).find((b) =>
        b.textContent?.includes('Chuyển chỉ tiêu…'),
      ) as HTMLButtonElement;
      perEmployee.click();
      expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2027, 'transfer'], {
        queryParams: { from: jasmine.any(String) },
      });
    });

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
