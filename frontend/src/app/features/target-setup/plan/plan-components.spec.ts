import { HttpErrorResponse } from '@angular/common/http';
import { Component, Type } from '@angular/core';
import { ComponentFixture, fakeAsync, flush, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { NEVER, of, Subject, throwError } from 'rxjs';
import { DepartmentSummary } from '../../../core/department.models';
import { DepartmentService } from '../../../core/department.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PublishResult, TargetSetup } from '../../../core/target-assignment.models';
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import {
  PlanCellInput,
  PlanHistory,
  PlanKpi,
  PlanQuarterInput,
  PlanValueSource,
  PlanVersion,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { PlanPeriodChartComponent } from './plan-charts.component';
import { GridNotice, PlanGridComponent } from './plan-grid.component';
import { PlanQuarterComponent } from './plan-quarter.component';
import { PlanYearComponent } from './plan-year.component';
import { TargetPlanPageComponent } from './target-plan-page.component';
import { QuarterMatch, TargetPlanStore } from './target-plan.store';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const empty = { value: null, source: null };
const noQuarters = () => [empty, empty, empty, empty];
const hist = (year: number, target: number | null, actual: number | null): PlanHistory => ({
  year,
  target,
  actual,
  actualQuarters: [null, null, null, null],
  targetQuarters: [null, null, null, null],
});

/** SUM KPI split over two departments (600 / 400 last year), AVG KPI per department. */
function samplePlan(
  overrides: { branch?: number | null; d1?: number | null; d2?: number | null } = {},
): YearPlan {
  const branch = overrides.branch === undefined ? 1000 : overrides.branch;
  const sum: PlanKpi = {
    kpiId: 'k1',
    code: 'KH_MOI',
    name: 'Khách hàng mới',
    unit: 'KH',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupCode: 'G1',
    groupName: 'Kinh doanh',
    branchYearId: 'by-1',
    status: 'DRAFT',
    year: { value: branch, source: branch === null ? null : 'USER' },
    quarters: noQuarters(),
    history: [hist(2025, 800, 850), hist(2026, 900, 1000)],
    departments: [
      {
        departmentId: 'd1',
        eligible: true,
        headcount: 3,
        deptYearId: 'dy',
        year: { value: overrides.d1 ?? null, source: overrides.d1 == null ? null : 'USER' },
        quarters: noQuarters(),
        history: [hist(2026, 500, 600)],
      },
      {
        departmentId: 'd2',
        eligible: true,
        headcount: 2,
        deptYearId: 'dy',
        year: { value: overrides.d2 ?? null, source: overrides.d2 == null ? null : 'USER' },
        quarters: noQuarters(),
        history: [hist(2026, 400, 400)],
      },
    ],
  };
  const avg: PlanKpi = {
    ...sum,
    kpiId: 'k2',
    code: 'NPS',
    name: 'Điểm hài lòng',
    unit: 'điểm',
    aggregationType: 'AVG',
    year: { value: 80, source: 'USER' },
    history: [hist(2026, 75, 78)],
    departments: sum.departments.map((d) => ({
      ...d,
      year: { value: 80, source: 'USER' },
      history: [hist(2026, 75, 78)],
    })),
  };
  return {
    branchId: 'br1',
    branchCode: 'CN01',
    year: 2027,
    hasYearPeriod: true,
    status: 'DRAFT',
    historyYears: [2025, 2026],
    departments: [
      { id: 'd1', code: 'P1', name: 'Phòng Một' },
      { id: 'd2', code: 'P2', name: 'Phòng Hai' },
    ],
    kpis: [sum, avg],
    catalog: [],
  };
}

function planApi(plan: YearPlan): jasmine.SpyObj<TargetPlanService> {
  const api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
    'get',
    'employees',
    'create',
    'updateKpis',
    'updateDepartments',
    'saveCells',
    'saveQuarters',
    'saveMonths',
    'downloadTemplate',
    'listDrafts',
    'getDraft',
    'createDraft',
    'updateDraft',
    'deleteDraft',
    'createVersion',
    'getVersion',
  ]);
  api.employees.and.returnValue(of([]));
  api.get.and.returnValue(of(plan));
  api.listDrafts.and.returnValue(of([]));
  api.saveCells.and.returnValue(of(plan));
  api.saveQuarters.and.returnValue(of(plan));
  api.saveMonths.and.returnValue(of(plan));
  api.updateKpis.and.returnValue(of(plan));
  api.updateDepartments.and.returnValue(of(plan));
  return api;
}

function storeWith(plan: YearPlan, api = planApi(plan)): TargetPlanStore {
  TestBed.configureTestingModule({
    providers: [TargetPlanStore, { provide: TargetPlanService, useValue: api }],
  });
  TestBed.inject(I18nService).setLanguage('vi');
  const store = TestBed.inject(TargetPlanStore);
  store.branchId.set('br1');
  store.setPlan(plan);
  return store;
}

/** Renders a step of the plan with the plan in its store. */
function renderStep<T>(
  step: Type<T>,
  plan: YearPlan,
  inputs: Record<string, unknown>,
  api: jasmine.SpyObj<TargetPlanService>,
) {
  storeWith(plan, api);
  const fixture = TestBed.createComponent(step);
  Object.entries(inputs).forEach(([name, value]) => fixture.componentRef.setInput(name, value));
  fixture.detectChanges();
  return { fixture, page: fixture.nativeElement as HTMLElement };
}

/** A button by its text, or by its name when it only shows an icon. */
const buttonIn = (root: HTMLElement, text: string) =>
  [...root.querySelectorAll('button')].find((b) =>
    (b.getAttribute('aria-label') ?? b.textContent)?.includes(text),
  )!;
const gridOf = (fixture: ComponentFixture<unknown>) =>
  fixture.debugElement.query(By.directive(PlanGridComponent));
const rowIds = (page: HTMLElement) =>
  [...page.querySelectorAll<HTMLElement>('tr[data-row]')].map((r) => r.dataset['row']!);
const rowOf = (page: HTMLElement, id: string) =>
  page.querySelector(`tr[data-row="${id}"]`) as HTMLElement;
const textsOf = (page: HTMLElement, id: string) =>
  [...rowOf(page, id).children].map((td) =>
    [...td.querySelectorAll('.cell-text, .given, em')]
      .map((e) => e.textContent?.trim())
      .filter(Boolean)
      .join(' '),
  );

/** Clicks a cell of a row (its name by default, which opens a row with something inside). */
function press(fixture: ComponentFixture<unknown>, id: string, column = 0): void {
  rowOf(fixture.nativeElement, id).children[column].dispatchEvent(
    new MouseEvent('mousedown', { bubbles: true, detail: 1 }),
  );
  fixture.detectChanges();
}

/** Opens a department in the department view. */
function openScope(fixture: ComponentFixture<unknown>, name: string): void {
  const names = fixture.nativeElement.querySelectorAll('.scope-name') as NodeListOf<HTMLElement>;
  [...names].find((n) => n.textContent?.includes(name))!.click();
  fixture.detectChanges();
}

describe('TargetPlanStore', () => {
  beforeEach(() => localStorage.removeItem('bpms_target_plan_prefs'));

  it('counts empty department cells and blocks the year step until totals match (D2)', () => {
    const store = storeWith(samplePlan({ d1: 700 }));
    const k1 = store.kpis()[0];
    expect(store.missingDepts(k1)).toEqual(['d2']);
    expect(store.yearDone(k1)).toBeFalse();
    expect(store.counts().missingCells).toBe(1);
  });

  it('treats a department total above the branch as not done', () => {
    const over = storeWith(samplePlan({ d1: 700, d2: 400 }));
    expect(over.deptGap(over.kpis()[0])).toBe(100);
    expect(over.yearDone(over.kpis()[0])).toBeFalse();
  });

  it('evaluates formulas against the row and refuses unknown names', () => {
    const store = storeWith(samplePlan());
    const k1 = store.kpis()[0];
    expect(store.read('=CN*40%', k1, 'd1')).toEqual({ value: 400 });
    expect(store.read('+10%', k1, 'd1')).toEqual({ value: 660 });
    expect('error' in store.read('=ABC*2', k1, 'd1')).toBeTrue();
    expect('error' in store.read('-5', k1, 'd1')).toBeTrue();
  });

  it('refuses more than 100 for a KPI in percent, typed or by formula, and takes 100', () => {
    const store = storeWith(samplePlan());
    const percent = { ...store.kpis()[0], unit: '%' };
    expect(store.read('100', percent, 'd1')).toEqual({ value: 100 });
    for (const text of ['100,1', '150', '=100+1']) {
      expect(store.read(text, percent, 'd1')).toEqual({
        error: 'Chỉ tiêu của KPI này tối đa 100.',
      });
    }
    expect(store.read('150', store.kpis()[0], 'd1')).toEqual({ value: 150 });
  });

  it('fills the empty department cells of a SUM KPI so they add up to the branch', () => {
    const api = planApi(samplePlan());
    const store = storeWith(samplePlan(), api);
    expect(store.fillEmptyYear()).toBe(2);
    const cells = api.saveCells.calls.mostRecent().args[2] as PlanCellInput[];
    expect(cells.every((c) => c.source === 'SUGGESTED')).toBeTrue();
    expect(cells.reduce((s, c) => s + (c.value ?? 0), 0)).toBe(1000);
    expect(store.canUndo()).toBeTrue();
  });

  it('shows the answer to the last save only, and what is stored when one fails', () => {
    const answers = [new Subject<YearPlan>(), new Subject<YearPlan>()];
    const api = planApi(samplePlan());
    api.saveCells.and.returnValues(...answers);
    const store = storeWith(samplePlan(), api);
    const given = () => store.kpis()[0].departments.map((d) => d.year.value);
    const type = (departmentId: string, value: number) =>
      store.saveCells([{ kpiId: 'k1', departmentId, value, source: 'USER' }]);

    type('d1', 700);
    type('d2', 300);
    answers[0].next(samplePlan({ d1: 700 }));
    expect(given()).toEqual([700, 300]);

    answers[1].error(new HttpErrorResponse({ status: 500 }));
    expect(given()).toEqual([700, null]);
    expect(store.message()?.kind).toBe('error');
  });

  it('undoes a bulk write by saving the previous values back', fakeAsync(() => {
    const api = planApi(samplePlan());
    const store = storeWith(samplePlan(), api);
    store.fillEmptyYear();
    store.undo();
    const restored = api.saveCells.calls.mostRecent().args[2] as PlanCellInput[];
    expect(restored.map((c) => c.value)).toEqual([null, null]);
    expect(store.message()?.kind).toBe('ok');
    expect(store.canUndo()).toBeFalse();
    flush();
  }));

  it('undoes only the KPIs still in the plan, and nothing after the plan is opened again', () => {
    const api = planApi(samplePlan());
    const store = storeWith(samplePlan(), api);
    store.fillEmptyYear();
    store.setPlan({ ...samplePlan(), kpis: [] });
    api.saveCells.calls.reset();
    store.undo();
    expect(api.saveCells).not.toHaveBeenCalled();

    store.setPlan(samplePlan());
    store.fillEmptyYear();
    store.load('b1', 2027);
    expect(store.canUndo()).toBeFalse();
  });

  it('splits the quarters of SUM rows only and keeps typed quarters', () => {
    const plan = samplePlan({ d1: 600, d2: 400 });
    plan.kpis[0].departments[0].quarters = [{ value: 100, source: 'USER' }, empty, empty, empty];
    const api = planApi(plan);
    const store = storeWith(plan, api);
    // 3 quarters of d1 and 4 of d2
    expect(store.fillEmptyQuarters()).toBe(7);
    const rows = api.saveQuarters.calls.mostRecent().args[2] as PlanQuarterInput[];
    expect(rows.every((r) => r.kpiId === 'k1')).toBeTrue();
    const d1 = rows.find((r) => r.departmentId === 'd1')!;
    expect(d1.quarters[0]).toBe(100);
    expect(d1.sources![0]).toBe('USER');
    expect(d1.quarters.reduce<number>((s, v) => s + (v ?? 0), 0)).toBe(600);
  });

  it('clears the suggested quarters of one department only and keeps the typed ones', () => {
    const plan = samplePlan({ d1: 600, d2: 400 });
    const suggested = (v: number) => ({ value: v, source: 'SUGGESTED' as const });
    plan.kpis[0].departments[0].quarters = [
      { value: 100, source: 'USER' },
      suggested(150),
      suggested(150),
      suggested(200),
    ];
    plan.kpis[0].departments[1].quarters = [100, 100, 100, 100].map(suggested);
    const api = planApi(plan);
    const store = storeWith(plan, api);
    const onlyD1: QuarterMatch = (k, s) => k.kpiId === 'k1' && s === 'd1';
    expect(store.suggestedQuarterCount()).toBe(7);
    expect(store.suggestedQuarterCount(onlyD1)).toBe(3);

    store.clearSuggestedQuarters(onlyD1);

    const rows = api.saveQuarters.calls.mostRecent().args[2] as PlanQuarterInput[];
    expect(rows).toEqual([
      {
        kpiId: 'k1',
        departmentId: 'd1',
        quarters: [100, null, null, null],
        sources: ['USER', null, null, null],
      },
    ]);
  });

  it('clears the suggested quarters of every row of a KPI from its total row', () => {
    const plan = samplePlan({ d1: 600, d2: 400 });
    plan.kpis[0].departments.forEach(
      (d) => (d.quarters = [1, 2, 3, 4].map((v) => ({ value: v, source: 'SUGGESTED' as const }))),
    );
    const api = planApi(plan);
    const store = storeWith(plan, api);

    store.clearSuggestedQuarters((k) => k.kpiId === 'k1');

    const rows = api.saveQuarters.calls.mostRecent().args[2];
    expect(rows.map((r) => r.departmentId)).toEqual(['d1', 'd2']);
  });

  it('remembers the toolbar settings', () => {
    const store = storeWith(samplePlan());
    store.setPrefs({ pct: 15 });
    expect(JSON.parse(localStorage.getItem('bpms_target_plan_prefs')!).pct).toBe(15);
  });
});

describe('PlanYearComponent', () => {
  beforeEach(() => localStorage.removeItem('bpms_target_plan_prefs'));

  function yearStep(plan: YearPlan, inputs: Record<string, unknown> = {}, api = planApi(plan)) {
    const step = renderStep(PlanYearComponent, plan, inputs, api);
    return { ...step, api };
  }
  const deptView = (plan: YearPlan, api = planApi(plan)) => yearStep(plan, { view: 'dept' }, api);

  it('lists the KPIs with last year, the change and what is left to give', () => {
    const { page } = yearStep(samplePlan({ d1: 700 }));

    expect(page.querySelector('tr.band')?.textContent?.trim()).toBe('Kinh doanh');
    expect(rowIds(page)).toEqual(['k1', 'k2']);
    expect(textsOf(page, 'k1').slice(0, 8)).toEqual([
      'KH_MOI',
      'khách hàng',
      '900',
      '1.000',
      '111,1%',
      '1.000',
      '0%',
      '700 thiếu 300',
    ]);
    expect(rowOf(page, 'k1').querySelector('.pill')?.getAttribute('data-level')).toBe('met');
    // an average is not shared out
    expect(textsOf(page, 'k2')[7]).toBe('2/2 phòng');
    expect(rowOf(page, 'k2').querySelector('[aria-label="Đã chia đủ"]')).not.toBeNull();
    expect(page.querySelector('app-adjust-sheet header')?.textContent).toContain(
      '1/2 KPI đã chia xong',
    );
  });

  it('opens the departments of the first KPI that is not done', () => {
    const { fixture, page } = yearStep(samplePlan({ d1: 700 }));

    fixture.componentInstance.openFirstPending();
    fixture.detectChanges();

    expect(rowIds(page)).toEqual(['k1', 'k1|d1', 'k1|d2', 'k2']);
    expect(textsOf(page, 'k1|d1').slice(0, 7)).toEqual([
      'Phòng Một',
      'khách hàng',
      '500',
      '600',
      '120%',
      '700',
      '+16,7%',
    ]);
    expect(rowOf(page, 'k1|d2').querySelector('.enter')?.textContent).toBe('Nhập số');
  });

  it('opens and closes every row', () => {
    const { fixture, page } = yearStep(samplePlan());

    fixture.componentInstance.expandAll();
    fixture.detectChanges();
    expect(rowIds(page)).toEqual(['k1', 'k1|d1', 'k1|d2', 'k2', 'k2|d1', 'k2|d2']);

    fixture.componentInstance.collapseAll();
    fixture.detectChanges();
    expect(rowIds(page)).toEqual(['k1', 'k2']);
  });

  it('adds the year before when two years are compared', () => {
    const { fixture, page } = yearStep(samplePlan());
    expect(page.querySelector('thead')?.textContent).not.toContain('Năm 2025');

    fixture.componentRef.setInput('compareTwoYears', true);
    fixture.detectChanges();

    expect(page.querySelector('thead')?.textContent).toContain('Năm 2025');
    expect(textsOf(page, 'k1').slice(2, 6)).toEqual(['800', '850', '900', '1.000']);
  });

  it('keeps the KPIs of the search and of the filter', () => {
    const { fixture, page } = yearStep(samplePlan({ d1: 700 }));

    fixture.componentRef.setInput('query', 'hài lòng');
    fixture.detectChanges();
    expect(rowIds(page)).toEqual(['k2']);

    fixture.componentRef.setInput('query', '');
    fixture.componentRef.setInput('filter', 'open');
    fixture.detectChanges();
    expect(rowIds(page)).toEqual(['k1']);

    fixture.componentRef.setInput('filter', 'sug');
    fixture.detectChanges();
    expect(page.querySelector('.empty')?.textContent).toContain('Không có mục nào khớp bộ lọc.');
  });

  it('lists the departments of a KPI whose numbers miss the branch number as not done', () => {
    const { fixture, page } = yearStep(samplePlan({ d1: 700, d2: 200 }), {
      view: 'dept',
      filter: 'open',
    });
    expect(page.querySelectorAll('.scope').length).toBe(2);

    fixture.componentInstance.expandAll();
    fixture.detectChanges();
    expect(rowIds(page).filter((id) => id.startsWith('k1|'))).toEqual(['k1|d1', 'k1|d2']);
  });

  it('clears the numbers of the picked department only, until its name is clicked again', () => {
    const { fixture, page, api } = yearStep(samplePlan({ d1: 700, d2: 300 }));
    press(fixture, 'k1');
    expect(buttonIn(page, 'Xoá số đã chia')).toBeDefined();

    press(fixture, 'k1|d2');
    expect(rowOf(page, 'k1|d2').className).toContain('picked');
    press(fixture, 'k1|d2', 5);
    buttonIn(page, 'Xoá số · Phòng Hai').click();
    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: 'd2', value: null, source: null },
    ]);

    press(fixture, 'k1|d2');
    expect(page.querySelector('tr.picked')).toBeNull();
    buttonIn(page, 'Xoá số đã chia').click();
    expect(api.saveCells.calls.mostRecent().args[2].map((c) => c.departmentId)).toEqual([
      'd1',
      'd2',
    ]);
  });

  it('splits the empty numbers of a KPI and says how many were filled', () => {
    const { fixture, page, api } = yearStep(samplePlan({ d1: 700 }));
    const notices: GridNotice[] = [];
    fixture.componentInstance.notify.subscribe((n) => notices.push(n));
    press(fixture, 'k1');

    buttonIn(page, 'Gợi ý chia').click();

    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: 'd2', value: 300, source: 'SUGGESTED' },
    ]);
    expect(notices).toEqual([{ kind: 'ok', text: 'Đã điền 1 số gợi ý.' }]);
  });

  it('gives a KPI to a department picked under it', () => {
    const plan = samplePlan({ d1: 700 });
    plan.kpis[0].departments[1].deptYearId = null;
    const { fixture, page, api } = yearStep(plan);
    press(fixture, 'k1');

    buttonIn(page, 'Thêm phòng').click();
    fixture.detectChanges();
    const names = [...page.querySelectorAll('.picker-label')].map((e) => e.textContent);
    expect(names).toEqual(['Phòng Hai']);
    buttonIn(page, 'Thêm tất cả (1)').click();

    expect(api.updateDepartments).toHaveBeenCalledOnceWith(
      'br1',
      2027,
      [{ kpiId: 'k1', departmentId: 'd2' }],
      [],
    );
  });

  it('takes a KPI out of the year, or away from a department', () => {
    const { fixture, page, api } = yearStep(samplePlan({ d1: 700 }));
    press(fixture, 'k1');

    page.querySelector<HTMLButtonElement>('[aria-label="Bỏ NPS khỏi năm"]')!.click();
    expect(api.updateKpis).toHaveBeenCalledOnceWith('br1', 2027, [], ['k2']);

    page.querySelector<HTMLButtonElement>('[aria-label="Bỏ KH_MOI khỏi Phòng Một"]')!.click();
    expect(api.updateDepartments).toHaveBeenCalledOnceWith(
      'br1',
      2027,
      [],
      [{ kpiId: 'k1', departmentId: 'd1' }],
    );
  });

  it('asks the page for KPIs of the catalogue', () => {
    const { fixture, page } = deptView(samplePlan());
    const asked = jasmine.createSpy();
    fixture.componentInstance.addBranchKpi.subscribe(asked);

    buttonIn(page, 'Thêm KPI').click();

    expect(asked).toHaveBeenCalledTimes(1);
  });

  it('shows how far each department is in the department view', () => {
    const { page } = deptView(samplePlan({ d1: 700 }));
    const scopes = [...page.querySelectorAll('.scope')].map((s) =>
      ['.scope-name', '.scope-count', '.progress', '.scope-growth'].map((part) =>
        s.querySelector(part)?.textContent?.trim(),
      ),
    );

    // the growth waits for every number: until then its room belongs to the buttons
    expect(scopes).toEqual([
      ['Phòng Một', '2 KPI', '2/2', '+16,7%'],
      ['Phòng Hai', '2 KPI', '1/2', undefined],
    ]);
  });

  it('keeps the parts of a department on one line', () => {
    const { page } = deptView(samplePlan({ d1: 700 }));
    page.style.width = '1500px';
    const [growth, add] = ['.scope-growth', '.actions'].map((part) =>
      page.querySelector(`.scope ${part}`)!.getBoundingClientRect(),
    );
    expect(Math.abs(growth.top + growth.height / 2 - add.top - add.height / 2)).toBeLessThan(2);
  });

  it('clears the numbers of the picked KPI only in a department', () => {
    const { fixture, page, api } = deptView(samplePlan({ d1: 700, d2: 300 }));
    openScope(fixture, 'Phòng Một');
    expect(rowIds(page)).toEqual(['k1', 'k2', 'k1|d1', 'k2|d1']);
    expect(textsOf(page, 'k1|d1')[0]).toBe('KH_MOI');
    const scope = page.querySelector('.scope') as HTMLElement;
    expect(buttonIn(scope, 'Xoá số').getAttribute('aria-label')).toBe('Xoá số');

    press(fixture, 'k1|d1');
    buttonIn(scope, 'Xoá số · KH_MOI').click();

    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: 'd1', value: null, source: null },
    ]);
  });

  /** The sample plan with its KPIs given to no department. */
  const notGiven = (): YearPlan => {
    const plan = samplePlan();
    return {
      ...plan,
      kpis: plan.kpis.map((k) => ({
        ...k,
        departments: k.departments.map((d) => ({ ...d, deptYearId: null, year: empty })),
      })),
    };
  };

  /** The rows of the branch: code, given out, left to give, departments entered. */
  const branchRows = (page: HTMLElement) =>
    rowIds(page)
      .filter((id) => !id.includes('|'))
      .map((id) => textsOf(page, id))
      .map((text) => [text[0], text[7]]);

  it('shows the branch above the departments, with what is left to give', () => {
    const { page } = deptView(samplePlan({ d1: 700 }));
    const sections = [...page.querySelectorAll('.section')].map((s) =>
      ['h2', 'p'].map((part) => s.querySelector(part)?.textContent),
    );

    expect(sections).toEqual([
      ['Chi nhánh', '2 KPI · đã nhập đủ số · so với 2026: +2,6%'],
      ['Phòng ban', '2 phòng · 1 phòng đã nhập đủ số'],
    ]);
    expect(branchRows(page)).toEqual([
      ['KH_MOI', '700 thiếu 300'],
      ['NPS', '2/2 phòng'],
    ]);
    // two KPIs fit, so there is nothing to expand
    expect(page.querySelector('.more')).toBeNull();
  });

  it('follows the language in the table headings', () => {
    const { fixture, page } = deptView(samplePlan());
    const heads = () => page.querySelector('thead')?.textContent;
    expect(heads()).toContain('Đã chia');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();

    expect(heads()).toContain('Split');
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('saves the numbers typed for the branch and for a department', () => {
    const { fixture, api } = deptView(samplePlan({ d1: 700 }));

    gridOf(fixture).triggerEventHandler('commit', [
      { rowId: 'k1', colKey: 'plan', value: 1200 },
      { rowId: 'k1|d2', colKey: 'plan', value: 500 },
    ]);

    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: null, value: 1200, source: 'USER' },
      { kpiId: 'k1', departmentId: 'd2', value: 500, source: 'USER' },
    ]);
  });

  it('lists only the KPIs no department has, and all of them again', () => {
    const plan = samplePlan({ d1: 700 });
    const { fixture, page } = deptView({ ...plan, kpis: [plan.kpis[0], notGiven().kpis[1]] });

    buttonIn(page, '1 KPI chưa giao phòng').click();
    fixture.detectChanges();
    expect(branchRows(page)).toEqual([['NPS', 'Chưa giao']]);

    buttonIn(page, 'Xem tất cả KPI').click();
    fixture.detectChanges();
    expect(branchRows(page).length).toBe(2);
  });

  it('cuts a long branch list until it is expanded', () => {
    const plan = samplePlan();
    const many = Array.from({ length: 14 }, (_, i) => ({ ...plan.kpis[0], kpiId: `k${i}` }));
    const { fixture, page } = deptView({ ...plan, kpis: many });
    expect(branchRows(page).length).toBe(12);

    buttonIn(page, 'Xem hết 14 KPI').click();
    fixture.detectChanges();
    expect(branchRows(page).length).toBe(14);

    buttonIn(page, 'Thu gọn').click();
    fixture.detectChanges();
    expect(branchRows(page).length).toBe(12);
  });

  it('shows every department of a new year with no KPI, and the KPIs nobody has', () => {
    const { page } = deptView(notGiven());

    const counts = [...page.querySelectorAll('.scope-count')].map((s) => s.textContent?.trim());
    expect(counts).toEqual(['Chưa có KPI', 'Chưa có KPI']);
    expect(page.textContent).toContain('2 phòng · chưa phòng nào có KPI');
    expect(buttonIn(page, '2 KPI chưa giao phòng')).toBeDefined();
    expect(branchRows(page)).toEqual([
      ['KH_MOI', 'Chưa giao'],
      ['NPS', 'Chưa giao'],
    ]);
  });

  it('gives a department the KPIs it had last year', () => {
    const { page, api } = deptView(notGiven());

    buttonIn(page, 'Lấy theo 2026').click();

    expect(api.updateDepartments).toHaveBeenCalledOnceWith(
      'br1',
      2027,
      [
        { kpiId: 'k1', departmentId: 'd1' },
        { kpiId: 'k2', departmentId: 'd1' },
      ],
      [],
    );
  });

  it('fills the empty numbers of one department only', () => {
    const { page, api } = deptView(samplePlan());

    buttonIn(page, 'Gợi ý chia').click();

    const cells = api.saveCells.calls.mostRecent().args[2];
    expect(cells.map((c) => [c.kpiId, c.departmentId])).toEqual([['k1', 'd1']]);
    expect(cells[0].value).toBeGreaterThan(0);
  });

  /** Opens "Thêm KPI" of the first department. */
  function openGive(fixture: ComponentFixture<PlanYearComponent>): HTMLElement {
    const page = fixture.nativeElement as HTMLElement;
    buttonIn(page.querySelector('.scope') as HTMLElement, 'Thêm KPI').click();
    fixture.detectChanges();
    return page.querySelector('app-plan-give-kpi-modal') as HTMLElement;
  }

  it('gives the picked KPIs to several departments, skipping the pairs already given', () => {
    const plan = notGiven();
    plan.kpis[0].departments[1] = { ...plan.kpis[0].departments[1], deptYearId: 'dy' };
    const { fixture, api, page } = deptView(plan);
    const modal = openGive(fixture);
    const boxes = modal.querySelectorAll<HTMLInputElement>('input[type="checkbox"]');
    expect(modal.textContent).toContain('Thêm KPI cho Phòng Một');
    expect(buttonIn(modal, 'Thêm 0 KPI cho 0 phòng').disabled).toBeTrue();

    boxes[0].click(); // every KPI shown
    boxes[3].click(); // every department
    fixture.detectChanges();
    buttonIn(modal, 'Thêm 2 KPI cho 2 phòng').click();

    expect(api.updateDepartments.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: 'd1' },
      { kpiId: 'k2', departmentId: 'd1' },
      { kpiId: 'k2', departmentId: 'd2' },
    ]);
    fixture.detectChanges();
    expect(page.querySelector('app-plan-give-kpi-modal')).toBeNull();
  });

  it('does not offer a KPI nobody in the department works on', () => {
    const plan = notGiven();
    plan.kpis[1].departments[0] = { ...plan.kpis[1].departments[0], eligible: false };
    const { fixture } = deptView(plan);

    const row = [...openGive(fixture).querySelectorAll('.row')].find((r) =>
      r.textContent?.includes('NPS'),
    )!;

    expect(row.querySelector('input')?.disabled).toBeTrue();
    expect(row.textContent).toContain('Phòng không có nhân sự phụ trách');
  });
});

describe('PlanQuarterComponent', () => {
  beforeEach(() => localStorage.removeItem('bpms_target_plan_prefs'));

  const typed = (values: number[], source: PlanValueSource = 'USER') =>
    values.map((value) => ({ value, source }));

  /** 600 / 400 for the two departments: the first is split by a suggestion, the second not yet. */
  function quarterPlan(): YearPlan {
    const plan = samplePlan({ d1: 600, d2: 400 });
    const [sum] = plan.kpis;
    sum.quarters = typed([60, 120, 180, 240]);
    sum.history[1] = { ...sum.history[1], actualQuarters: [100, 200, 300, 400] };
    sum.departments[0].quarters = typed([60, 120, 180, 240], 'SUGGESTED');
    sum.departments[0].history[0].actualQuarters = [50, 100, 200, 250];
    return plan;
  }

  function quarterStep(plan = quarterPlan(), inputs: Record<string, unknown> = {}) {
    const api = planApi(plan);
    return { ...renderStep(PlanQuarterComponent, plan, inputs, api), api };
  }

  const chartOf = (fixture: ComponentFixture<PlanQuarterComponent>) =>
    fixture.debugElement.query(By.directive(PlanPeriodChartComponent))
      .componentInstance as PlanPeriodChartComponent;

  it('lists only the KPIs that add up, with what is left to split', () => {
    const { fixture, page } = quarterStep();
    expect(rowIds(page)).toEqual(['k1']);
    press(fixture, 'k1');

    expect(rowIds(page)).toEqual(['k1', 'k1|d1', 'k1|d2', 'k1||share']);
    // unit, 4 quarters of last year, year, 4 quarters, what is split
    expect(textsOf(page, 'k1').slice(1, 12)).toEqual([
      'khách hàng',
      '100',
      '200',
      '300',
      '400',
      '1.000',
      '60',
      '120',
      '180',
      '240',
      '1/2 phòng thiếu 400',
    ]);
    expect(textsOf(page, 'k1|d1')[11]).toBe('600');
    expect(textsOf(page, 'k1|d2')[11]).toBe('0 thiếu 400');
  });

  it('shows the part of each quarter in its year', () => {
    const { fixture, page } = quarterStep();
    press(fixture, 'k1');

    const shareTexts = textsOf(page, 'k1||share');
    expect(shareTexts[0]).toBe('Tỷ trọng');
    expect(shareTexts.slice(2, 6)).toEqual(['10%', '20%', '30%', '40%']);
    expect(shareTexts.slice(7, 11)).toEqual(['10%', '20%', '30%', '40%']);
  });

  it('saves the typed quarter of a department; the total of the KPI is read only', () => {
    const { fixture, page, api } = quarterStep();
    press(fixture, 'k1');
    expect(rowOf(page, 'k1').querySelector('td.ed')).toBeNull();
    expect(rowOf(page, 'k1|d1').querySelectorAll('td.ed').length).toBe(4);

    gridOf(fixture).triggerEventHandler('commit', [
      { rowId: 'k1|d1', colKey: 'plan-0', value: 90 },
      { rowId: 'k1|d1', colKey: 'plan-3', value: null },
    ]);

    expect(api.saveQuarters.calls.mostRecent().args[2]).toEqual([
      {
        kpiId: 'k1',
        departmentId: 'd1',
        quarters: [90, 120, 180, null],
        sources: ['USER', 'SUGGESTED', 'SUGGESTED', null],
      },
    ]);
  });

  it('reads NAM as the year of the row in a formula', () => {
    const { fixture } = quarterStep();
    const grid = gridOf(fixture).componentInstance as PlanGridComponent;
    const column = grid.columns().find((c) => c.key === 'plan-0')!;

    expect(grid.parse()({ id: 'k1|d1' }, column, '=NAM*25%')).toEqual({ value: 150 });
  });

  it('locks a closed quarter', () => {
    const plan = quarterPlan();
    plan.periods = [
      {
        id: 'q1',
        code: '2027-Q1',
        type: 'QUARTER',
        index: 1,
        startDate: '2027-01-01',
        endDate: '2027-03-31',
        status: 'CLOSED',
        state: 'ENDED',
        locked: true,
      },
    ];
    const { fixture, page } = quarterStep(plan);
    press(fixture, 'k1');

    expect(rowOf(page, 'k1|d1').querySelectorAll('td.ed').length).toBe(3);
    expect(rowOf(page, 'k1|d1').querySelectorAll('.cell-lock').length).toBe(1);
  });

  it('draws the open KPI and follows the picked department', () => {
    const { fixture } = quarterStep();
    press(fixture, 'k1');
    expect(chartOf(fixture).heading()).toBe(
      'Khách hàng mới theo quý · đạt 106% năm 2025, 111% năm 2026',
    );
    expect(chartOf(fixture).plan()).toEqual([60, 120, 180, 240]);
    expect(chartOf(fixture).actual().slice(4)).toEqual([100, 200, 300, 400]);

    press(fixture, 'k1|d2');
    expect(chartOf(fixture).heading()).toBe(
      'Khách hàng mới theo quý · Phòng Hai · đạt 100% năm 2026',
    );
    expect(chartOf(fixture).plan()).toEqual([null, null, null, null]);
  });

  it('clears the suggested quarters of the KPI, or of the picked department', () => {
    const { fixture, page, api } = quarterStep();
    const notices: GridNotice[] = [];
    fixture.componentInstance.notify.subscribe((n) => notices.push(n));
    press(fixture, 'k1');
    expect(buttonIn(page, 'Xoá gợi ý (4)').textContent?.trim()).toBe('Xoá gợi ý (4)');

    press(fixture, 'k1|d2');
    expect(buttonIn(page, 'Xoá gợi ý')).toBeUndefined();
    press(fixture, 'k1|d1');
    buttonIn(page, 'Xoá gợi ý (4) · Phòng Một').click();

    expect(api.saveQuarters.calls.mostRecent().args[2]).toEqual([
      {
        kpiId: 'k1',
        departmentId: 'd1',
        quarters: [null, null, null, null],
        sources: [null, null, null, null],
      },
    ]);
    expect(notices).toEqual([{ kind: 'ok', text: 'Đã xoá 4 số gợi ý.' }]);
  });

  it('fills the empty quarters of the KPI', () => {
    const { fixture, page, api } = quarterStep();
    press(fixture, 'k1');

    buttonIn(page, 'Gợi ý chia').click();

    const rows = api.saveQuarters.calls.mostRecent().args[2];
    expect(rows.map((r) => r.departmentId)).toEqual(['d2']);
    expect(rows[0].quarters.reduce<number>((s, v) => s + (v ?? 0), 0)).toBe(400);
  });

  it('opens a department on its KPIs, each with its own chart', () => {
    const { fixture, page } = quarterStep(quarterPlan(), { view: 'dept' });
    const scopes = [...page.querySelectorAll('.scope')].map((s) =>
      ['.scope-name', '.scope-done'].map((part) => s.querySelector(part)?.textContent?.trim()),
    );
    expect(scopes).toEqual([
      ['Phòng Một', '1/1 KPI'],
      ['Phòng Hai', '0/1 KPI'],
    ]);

    fixture.componentInstance.openFirstPending();
    fixture.detectChanges();
    expect(rowIds(page)).toEqual(['k1|d2']);
    expect(page.querySelector('app-plan-period-chart')).toBeNull();

    press(fixture, 'k1|d2');
    expect(chartOf(fixture).heading()).toContain('Phòng Hai');
  });

  it('keeps the button of an open department beside what it was given', () => {
    const { fixture, page } = quarterStep(quarterPlan(), { view: 'dept' });
    page.style.width = '1500px';
    openScope(fixture, 'Phòng Một');
    const [button, done] = ['.actions button', '.scope-done'].map((part) =>
      page.querySelector(`.scope ${part}`)!.getBoundingClientRect(),
    );
    expect(button.right).toBeLessThanOrEqual(done.left);
  });

  it('splits the branch number of a KPI no department works on', () => {
    const plan = samplePlan();
    plan.kpis[0].departments = [];
    const { fixture, page, api } = quarterStep(plan, { view: 'dept' });
    expect(page.querySelector('.scope-name')?.textContent).toContain('KPI chỉ tính cho chi nhánh');

    openScope(fixture, 'chi nhánh');
    gridOf(fixture).triggerEventHandler('commit', [
      { rowId: rowIds(page)[0], colKey: 'plan-1', value: 250 },
    ]);

    expect(api.saveQuarters.calls.mostRecent().args[2]).toEqual([
      {
        kpiId: 'k1',
        departmentId: null,
        quarters: [null, 250, null, null],
        sources: [null, 'USER', null, null],
      },
    ]);
  });
});

describe('TargetPlanPageComponent', () => {
  const branch: DepartmentSummary = {
    id: 'br1',
    code: 'CN01',
    name: 'Chi nhánh 1',
    levelType: 'BRANCH',
    status: 'ACTIVE',
    parentDepartmentId: null,
    parentDepartmentName: null,
    employeeCount: 10,
    childDepartmentCount: 2,
    managerName: null,
    salesCount: 3,
    lastSyncAt: '2026-11-03T08:00:00Z',
  };

  beforeEach(() => localStorage.removeItem('bpms_target_plan_prefs'));

  const setup: TargetSetup = {
    branchYearId: 'by-1',
    hasBranchYear: true,
    importedAt: null,
    rowCount: 2,
    step: 'PUBLISH',
    status: 'DRAFT',
    quarters: { done: 2, total: 2 },
    allocation: { done: 2, total: 2 },
    canPublish: true,
    blockers: [],
  };

  /** Year, quarters and months entered: ready to publish. */
  function fullPlan(): YearPlan {
    const plan = samplePlan({ branch: 1800, d1: 600, d2: 1200 });
    plan.kpis[0].departments.forEach((d) => {
      const month = d.year.value! / 12;
      d.quarters = Array.from({ length: 4 }, () => ({ value: month * 3, source: 'USER' }));
      d.months = Array.from({ length: 12 }, () => ({ value: month, source: 'USER' }));
    });
    return plan;
  }

  function render(plan: YearPlan, version: string | null = null, state = setup) {
    const api = planApi(plan);
    api.getDraft.and.returnValue(throwError(() => new Error('not needed')));
    const departments = jasmine.createSpyObj<DepartmentService>('DepartmentService', ['list']);
    departments.list.and.returnValue(
      of({ items: [branch], totalCount: 1, page: 1, pageSize: 100 }),
    );
    const targets = jasmine.createSpyObj<TargetAssignmentService>('TargetAssignmentService', [
      'getSetup',
      'publish',
    ]);
    targets.getSetup.and.returnValue(of(state));
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetPlanService, useValue: api },
        { provide: DepartmentService, useValue: departments },
        { provide: TargetAssignmentService, useValue: targets },
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: of(convertToParamMap({ year: '2027' })),
            snapshot: { queryParamMap: convertToParamMap(version ? { version } : {}) },
          },
        },
      ],
    }).overrideComponent(TargetPlanPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    const fixture = TestBed.createComponent(TargetPlanPageComponent);
    fixture.detectChanges();
    return { fixture, api, navigate, targets, page: fixture.nativeElement as HTMLElement };
  }

  const segment = (page: HTMLElement, label: string) =>
    [...page.querySelectorAll<HTMLButtonElement>('[role="radio"]')].find((b) =>
      b.textContent?.includes(label),
    )!;

  describe('versions of a published plan', () => {
    const version = (number: number, status: PlanVersion['status']): PlanVersion => ({
      id: `v${number}`,
      number,
      name: `V${number}`,
      status,
      reasonType: null,
      reason: null,
      appliedAt: status === 'APPLIED' ? '2027-01-05T02:00:00Z' : null,
      appliedByName: null,
    });
    function published(...versions: PlanVersion[]) {
      const view = render({ ...fullPlan(), status: 'ACTIVE', versions });
      view.api.createVersion.and.returnValue(NEVER);
      view.api.getVersion.and.returnValue(NEVER);
      return view;
    }

    it('names the one in effect and makes a new one from the typed name', () => {
      const { fixture, page, api } = published(version(1, 'APPLIED'));
      expect(page.querySelector('.applied')?.textContent).toContain('Phiên bản #1, áp dụng từ');
      const create = page.querySelector<HTMLButtonElement>('.heading-row .button-primary')!;
      expect(create.disabled).toBeTrue();

      const name = page.querySelector<HTMLInputElement>('.version-name')!;
      name.value = ' Giảm T12 ';
      name.dispatchEvent(new Event('input'));
      fixture.detectChanges();
      create.click();
      expect(api.createVersion).toHaveBeenCalledOnceWith('br1', 2027, 'Giảm T12');
    });

    it('opens the one still being made instead of making another', () => {
      const { page, api } = published(version(2, 'DRAFT'), version(1, 'APPLIED'));
      expect(page.querySelector('.version-name')).toBeNull();
      page.querySelector<HTMLButtonElement>('.heading-row .button-primary')!.click();
      expect(api.getVersion).toHaveBeenCalledOnceWith('v2');
    });
  });

  it('loads the plan of the branch and starts on the year step with red dots', () => {
    const { page, api } = render(samplePlan());

    expect(api.get).toHaveBeenCalledWith('br1', 2027);
    expect(page.querySelector('h1')?.textContent).toContain('2027');
    expect(page.querySelector('app-plan-year')).not.toBeNull();
    expect(segment(page, 'Theo KPI').querySelector('.rdot')?.textContent?.trim()).toBe('1');
    expect(segment(page, 'Theo phòng ban').querySelector('.rdot')?.textContent?.trim()).toBe('2');
    expect(buttonIn(page, 'Chia quý').disabled).toBeTrue();
  });

  it('switches between the KPIs and the departments', () => {
    const { fixture, page } = render(samplePlan());
    expect(segment(page, 'Theo KPI').getAttribute('aria-checked')).toBe('true');
    expect(page.querySelector('.scope')).toBeNull();

    segment(page, 'Theo phòng ban').click();
    fixture.detectChanges();

    expect(segment(page, 'Theo phòng ban').getAttribute('aria-checked')).toBe('true');
    expect(page.querySelectorAll('.scope').length).toBe(2);
    // the first department with something to fill is open
    TestBed.tick();
    fixture.detectChanges();
    expect(page.querySelectorAll('.scope.is-open').length).toBe(1);
  });

  it('filters by group and department and counts what each status leaves', () => {
    const plan = samplePlan({ d1: 600 });
    plan.kpis[1].groupName = 'Chất lượng dịch vụ';
    const { fixture, page } = render(plan);
    TestBed.tick();
    fixture.detectChanges();
    const choose = (dropdown: string, option: string) => {
      page.querySelector<HTMLElement>(`[role="combobox"][aria-label="${dropdown}"]`)!.click();
      fixture.detectChanges();
      [...page.querySelectorAll<HTMLElement>('[role="option"]')]
        .find((o) => o.textContent?.includes(option))!
        .click();
      fixture.detectChanges();
    };
    const counts = () =>
      [...page.querySelectorAll('app-plan-filters [role="radio"] .n')].map((n) => n.textContent);
    // KPIs, not cells: the sum KPI waits for department two
    expect(counts()).toEqual(['2', '1', '0']);
    expect(rowIds(page)).toContain('k1|d2');

    // department one has its number: nothing is left to do for it
    choose('Phòng', 'Phòng Một');
    expect(counts()).toEqual(['2', '0', '0']);
    expect(rowIds(page)).toContain('k1|d1');
    expect(rowIds(page)).not.toContain('k1|d2');
    // the hidden departments keep their numbers
    expect(buttonIn(page, 'Xoá số · Phòng Một')).toBeDefined();
    expect(buttonIn(page, 'Xoá số đã chia')).toBeUndefined();

    choose('Nhóm', 'Chất lượng dịch vụ');
    expect(counts()).toEqual(['1', '0', '0']);
    expect(rowIds(page).filter((id) => id === 'k1' || id === 'k2')).toEqual(['k2']);
    expect(page.querySelector('.result')?.textContent).toBe('1/2 KPI');

    segment(page, 'Theo phòng ban').click();
    fixture.detectChanges();
    expect(page.querySelectorAll('.scope').length).toBe(1);

    buttonIn(page, 'Bỏ lọc').click();
    fixture.detectChanges();
    expect(page.querySelectorAll('.scope').length).toBe(2);
    expect(page.querySelector('.result')).toBeNull();
  });

  it('walks through the steps with the buttons of the header', () => {
    const plan = samplePlan({ d1: 600, d2: 400 });
    const { fixture, page } = render(plan);
    // the year is done, so the page opens on the quarters
    expect(page.querySelector('app-plan-quarter')).not.toBeNull();
    expect(buttonIn(page, 'Chia tháng').disabled).toBeTrue();
    const next = (label: string) => {
      buttonIn(page.querySelector('.heading-row') as HTMLElement, label).click();
      fixture.detectChanges();
    };

    next('Chỉ tiêu năm');
    expect(page.querySelector('app-plan-year')).not.toBeNull();
    next('Chia quý');
    expect(page.querySelector('app-plan-quarter')).not.toBeNull();
  });

  it('chooses the quarter on screen in the month step', () => {
    const plan = fullPlan();
    plan.kpis[0].departments[1].months![5] = empty;
    const { fixture, page } = render(plan);
    expect(page.querySelector('app-plan-month')).not.toBeNull();
    const tabs = page.querySelectorAll<HTMLButtonElement>('[role="tab"]');
    const marks = [...tabs].map((tab) => tab.querySelector('span')?.textContent?.trim());
    expect(marks).toEqual(['✓', '1', '✓', '✓']);

    tabs[1].click();
    fixture.detectChanges();

    expect(tabs[1].getAttribute('aria-selected')).toBe('true');

    expect(page.querySelector('app-plan-month thead')?.textContent).toContain('Tháng 6');
  });

  it('publishes from the header after a confirmation', () => {
    const { fixture, page, api, targets } = render(fullPlan());
    targets.publish.and.returnValue(of({} as PublishResult));
    const header = page.querySelector('.heading-row') as HTMLElement;
    expect(page.querySelector('app-publish-step')).not.toBeNull();

    buttonIn(header, 'Phát hành').click();
    fixture.detectChanges();
    expect(targets.publish).not.toHaveBeenCalled();
    const dialog = page.querySelector('[role="alertdialog"]') as HTMLElement;
    buttonIn(dialog, 'Phát hành').click();
    fixture.detectChanges();

    expect(targets.publish).toHaveBeenCalledOnceWith('by-1');
    expect(page.querySelector('[role="alertdialog"]')).toBeNull();
    expect(api.get).toHaveBeenCalledTimes(2);
  });

  it('cannot publish while something blocks it', () => {
    const { page } = render(fullPlan(), null, { ...setup, canPublish: false });

    expect(buttonIn(page.querySelector('.heading-row')!, 'Phát hành').disabled).toBeTrue();
  });

  it('shows why the plan was not published', () => {
    const { fixture, page, targets } = render(fullPlan());
    targets.publish.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({ error: { errorCode: 'TARGET_PUBLISH_BLOCKED' }, status: 409 }),
      ),
    );

    buttonIn(page.querySelector('.heading-row')!, 'Phát hành').click();
    fixture.detectChanges();
    buttonIn(page.querySelector('[role="alertdialog"]')!, 'Phát hành').click();
    fixture.detectChanges();

    expect(page.querySelector('app-publish-step [role="alert"]')?.textContent).toContain(
      'Chưa phát hành được: còn chỉ tiêu chưa chia đủ.',
    );
  });

  it('sends a year with no plan back to the plan list', () => {
    const { page, navigate } = render({ ...samplePlan(), status: 'NONE', kpis: [] });
    expect(page.querySelector('app-plan-year')).toBeNull();
    expect(page.querySelector('.state-card')?.textContent).toContain('2027');

    buttonIn(page, 'Danh sách kế hoạch').click();

    expect(navigate).toHaveBeenCalledWith(['/target-setup']);
  });

  it('goes back to the plan list from the breadcrumb', () => {
    const { page, navigate } = render(samplePlan());
    const crumb = page.querySelector('.breadcrumb .crumb') as HTMLButtonElement;
    expect(crumb.textContent).toContain('Kế hoạch chỉ tiêu năm');

    crumb.click();

    expect(navigate).toHaveBeenCalledWith(['/target-setup']);
  });

  it('opens the saved version named in the URL once the plan is loaded', () => {
    const { api, navigate } = render(samplePlan(), 'v1');
    expect(api.getDraft).toHaveBeenCalledWith('v1');
    // the version could not be applied, so the plan kept on the server is loaded again
    expect(api.get).toHaveBeenCalledTimes(2);
    expect(navigate).toHaveBeenCalledWith(
      [],
      jasmine.objectContaining({ queryParams: {}, replaceUrl: true }),
    );
  });

  it('saves the plan on screen as a new version from the header', fakeAsync(() => {
    const { fixture, page, api } = render(samplePlan());
    api.createDraft.and.returnValue(
      of({
        id: 'v2',
        branchId: 'br1',
        year: 2027,
        name: 'Bản 2',
        payload: '{}',
        updatedAt: '',
        updatedByName: null,
      }),
    );

    buttonIn(page, 'Lưu phiên bản').click();
    fixture.detectChanges();
    buttonIn(page, 'Lưu thành phiên bản mới').click();

    expect(api.createDraft).toHaveBeenCalledWith('br1', 2027, null, jasmine.any(String));
    flush();
  }));

  it('fills empty cells from the suggestion menu', fakeAsync(() => {
    const { fixture, page, api } = render(samplePlan());
    buttonIn(page, 'Gợi ý').click();
    fixture.detectChanges();

    buttonIn(page, 'Điền ô trống').click();
    fixture.detectChanges();

    expect(api.saveCells).toHaveBeenCalled();
    expect(page.querySelector('.message[data-kind="ok"]')?.textContent).toBe('Đã điền 2 số gợi ý.');
    flush();
  }));

  it('clears the suggested numbers from the toolbar', fakeAsync(() => {
    const plan = samplePlan({ d1: 700 });
    plan.kpis[0].departments[0].year = { value: 700, source: 'SUGGESTED' };
    const { page, api } = render(plan);

    expect(buttonIn(page, 'Xoá gợi ý').title).toBe('Xoá gợi ý (1)');
    buttonIn(page, 'Xoá gợi ý').click();

    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: 'd1', value: null, source: null },
    ]);
    flush();
  }));

  const menuItem = (
    fixture: ComponentFixture<TargetPlanPageComponent>,
    menu: string,
    item: string,
  ) => {
    const buttons = () =>
      [...fixture.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];
    buttons()
      .find((b) => b.textContent?.trim() === menu)!
      .click();
    fixture.detectChanges();
    return buttons().find((b) => b.textContent?.includes(item))!;
  };

  it('downloads the template pre-filled with the plan from the Excel menu', () => {
    const { fixture, api } = render(samplePlan());
    api.downloadTemplate.and.returnValue(of(new Blob(['x'])));
    spyOn(URL, 'createObjectURL').and.returnValue('blob:plan');
    spyOn(URL, 'revokeObjectURL');
    const click = spyOn(HTMLAnchorElement.prototype, 'click');

    menuItem(fixture, 'Excel', 'Tải file mẫu').click();

    expect(api.downloadTemplate).toHaveBeenCalledWith('br1', 2027);
    expect(click).toHaveBeenCalled();
    const link = click.calls.mostRecent().object as HTMLAnchorElement;
    expect(link.download).toBe('Mau-nhap-chi-tieu-2027.xlsx');
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:plan');
  });

  it('says so when the template cannot be downloaded', () => {
    const { fixture, api } = render(samplePlan());
    api.downloadTemplate.and.returnValue(throwError(() => new Error('boom')));

    menuItem(fixture, 'Excel', 'Tải file mẫu').click();
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('.message[data-kind="error"]')?.textContent,
    ).toContain('Không tải được file mẫu');
  });

  it('opens the Excel import of the branch year and reloads the plan after a commit', () => {
    const { fixture, api } = render(samplePlan());
    const store = fixture.debugElement.injector.get(TargetPlanStore);
    store.fillEmptyYear();
    expect(store.canUndo()).toBeTrue();

    menuItem(fixture, 'Excel', 'Nhập từ Excel').click();
    fixture.detectChanges();
    const modal = fixture.debugElement.query(By.css('app-plan-create-dialog'));
    expect(modal).not.toBeNull();
    expect(modal.componentInstance.branchId()).toBe('br1');
    expect(modal.componentInstance.importYear()).toBe(2027);

    modal.triggerEventHandler('created', 2027);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-plan-create-dialog')).toBeNull();
    expect(api.get).toHaveBeenCalledTimes(2);
    // the steps before the file cannot be undone over its numbers
    expect(store.canUndo()).toBeFalse();
  });
});
