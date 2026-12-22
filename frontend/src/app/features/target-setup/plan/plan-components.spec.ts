import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { DepartmentSummary } from '../../../core/department.models';
import { DepartmentService } from '../../../core/department.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import {
  PlanCellInput,
  PlanHistory,
  PlanKpi,
  PlanQuarterInput,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import {
  BarGroup,
  niceStep,
  PlanBarsComponent,
  PlanQuarterChartComponent,
} from './plan-charts.component';
import {
  GridCell,
  GridChange,
  GridColumn,
  GridNotice,
  GridRow,
  PlanGridComponent,
} from './plan-grid.component';
import { PlanQuarterComponent } from './plan-quarter.component';
import { PlanQuarterSummaryComponent, shares } from './plan-quarter-summary.component';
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
    'create',
    'updateKpis',
    'updateDepartments',
    'saveCells',
    'saveQuarters',
    'downloadTemplate',
    'listDrafts',
    'getDraft',
    'createDraft',
    'updateDraft',
    'deleteDraft',
  ]);
  api.get.and.returnValue(of(plan));
  api.listDrafts.and.returnValue(of([]));
  api.saveCells.and.returnValue(of(plan));
  api.saveQuarters.and.returnValue(of(plan));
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

  it('fills the empty department cells of a SUM KPI so they add up to the branch', () => {
    const api = planApi(samplePlan());
    const store = storeWith(samplePlan(), api);
    expect(store.fillEmptyYear()).toBe(2);
    const cells = api.saveCells.calls.mostRecent().args[2] as PlanCellInput[];
    expect(cells.every((c) => c.source === 'SUGGESTED')).toBeTrue();
    expect(cells.reduce((s, c) => s + (c.value ?? 0), 0)).toBe(1000);
    expect(store.canUndo()).toBeTrue();
  });

  it('undoes a bulk write by saving the previous values back', () => {
    const api = planApi(samplePlan());
    const store = storeWith(samplePlan(), api);
    store.fillEmptyYear();
    store.undo();
    const restored = api.saveCells.calls.mostRecent().args[2] as PlanCellInput[];
    expect(restored.map((c) => c.value)).toEqual([null, null]);
    expect(store.message()?.kind).toBe('ok');
    expect(store.canUndo()).toBeFalse();
  });

  it('splits the quarters of SUM rows only and keeps typed quarters', () => {
    const plan = samplePlan({ d1: 600, d2: 400 });
    plan.kpis[0].departments[0].quarters = [{ value: 100, source: 'USER' }, empty, empty, empty];
    const api = planApi(plan);
    const store = storeWith(plan, api);
    expect(store.fillEmptyQuarters()).toBe(2);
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

    expect(store.clearSuggestedQuarters(onlyD1)).toBe(1);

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

    expect(store.clearSuggestedQuarters((k) => k.kpiId === 'k1')).toBe(2);
  });

  it('remembers the toolbar settings', () => {
    const store = storeWith(samplePlan());
    store.setPrefs({ pct: 15 });
    expect(JSON.parse(localStorage.getItem('bpms_target_plan_prefs')!).pct).toBe(15);
  });
});

describe('PlanGridComponent', () => {
  const columns: GridColumn[] = [
    { key: 'name', label: 'Tên', width: 120, frozen: true },
    { key: 'plan', label: 'KH', width: 100, numeric: true, editable: true },
  ];
  const rows: GridRow[] = [{ id: 'a' }, { id: 'b' }];
  let values: Record<string, number | null>;
  let fixture: ComponentFixture<PlanGridComponent>;
  let commits: GridChange[][];
  let notices: GridNotice[];

  beforeEach(() => {
    values = { a: 10, b: 20 };
    commits = [];
    notices = [];
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(PlanGridComponent);
    fixture.componentRef.setInput('columns', columns);
    fixture.componentRef.setInput('rows', rows);
    fixture.componentRef.setInput('cell', (row: GridRow, col: GridColumn): GridCell =>
      col.key === 'name'
        ? { text: row.id }
        : { text: `${values[row.id] ?? ''}`, edit: true, value: values[row.id], unit: 'KH' },
    );
    fixture.componentRef.setInput('parse', (_r: GridRow, _c: GridColumn, text: string) =>
      text === ''
        ? { value: null }
        : Number.isFinite(Number(text))
          ? { value: Number(text) }
          : { error: 'bad' },
    );
    fixture.componentInstance.commit.subscribe((c) => commits.push(c));
    fixture.componentInstance.notify.subscribe((n) => notices.push(n));
    fixture.detectChanges();
  });

  const key = (k: string, extra: KeyboardEventInit = {}) => {
    const grid = fixture.nativeElement.querySelector('[role="grid"]') as HTMLElement;
    grid.dispatchEvent(
      new KeyboardEvent('keydown', { key: k, bubbles: true, cancelable: true, ...extra }),
    );
    fixture.detectChanges();
  };

  it('refuses to edit a read-only cell', () => {
    key('F2');
    expect(notices).toEqual([jasmine.objectContaining({ kind: 'error' })]);
  });

  it('clears a cell with Delete and undoes it with Ctrl+Z as an info message', () => {
    key('ArrowRight');
    key('Delete');
    expect(commits[0]).toEqual([{ rowId: 'a', colKey: 'plan', value: null }]);
    key('z', { ctrlKey: true });
    expect(commits[1]).toEqual([{ rowId: 'a', colKey: 'plan', value: 10 }]);
    expect(notices.at(-1)?.kind).toBe('ok');
  });

  it('keeps every digit typed quickly before the editor has focus', () => {
    key('ArrowRight');
    key('1');
    key('2');
    key('3');
    const editor = fixture.nativeElement.querySelector('input.grid-editor') as HTMLInputElement;
    expect(editor.value).toBe('123');
    editor.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'Enter', bubbles: true, cancelable: true }),
    );
    fixture.detectChanges();
    expect(commits[0]).toEqual([{ rowId: 'a', colKey: 'plan', value: 123 }]);
  });

  it('reports a clicked row (not the second click of a double click) and highlights the picked row', () => {
    const clicked: string[] = [];
    const moved: string[] = [];
    fixture.componentInstance.clickRow.subscribe((r) => clicked.push(r.id));
    fixture.componentInstance.selectRow.subscribe((r) => moved.push(r.id));
    const cell = () =>
      fixture.nativeElement.querySelector('td[data-r="1"][data-c="1"]') as HTMLElement;

    cell().dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 1 }));
    cell().dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 2 }));
    expect(clicked).toEqual(['b']);
    expect(moved).toEqual([]);

    key('ArrowUp');
    expect(moved).toEqual(['a']);

    fixture.componentRef.setInput('pickedRow', 'b');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('tr.picked td')?.textContent).toContain('b');
  });

  it('fills down the selection with Ctrl+D', () => {
    key('ArrowRight');
    key('ArrowDown', { shiftKey: true });
    key('d', { ctrlKey: true });
    expect(commits[0]).toEqual([{ rowId: 'b', colKey: 'plan', value: 10 }]);
  });
});

describe('plan charts', () => {
  beforeEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  it('draws one bar per value in each department group', () => {
    const fixture = TestBed.createComponent(PlanBarsComponent);
    fixture.componentRef.setInput('groups', [
      { label: 'Một', values: [1, 2, 3] },
      { label: 'Hai', values: [4, null, 6] },
    ]);
    fixture.componentRef.setInput('legend', ['MT', 'TT', 'KH']);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('rect').length).toBe(6);
    expect(fixture.nativeElement.querySelector('title').textContent).toContain('MT');
  });

  it('draws a target line continued by the dashed plan and an actual line', () => {
    const fixture = TestBed.createComponent(PlanQuarterChartComponent);
    fixture.componentRef.setInput('target', [20, 24, 26, 30, 25, 28, 30, 37]);
    fixture.componentRef.setInput('actual', [22, 23, 28, 31, 24, 30, null, 40]);
    fixture.componentRef.setInput('plan', [30, 33, null, null]);
    fixture.componentRef.setInput('years', [2025, 2026]);
    fixture.detectChanges();
    const lines = [...fixture.nativeElement.querySelectorAll('polyline')] as SVGPolylineElement[];
    const points = (l: SVGPolylineElement) => l.getAttribute('points')!.split(' ').length;
    // target 8, plan (from the last target) 3, actual broken at the missing Q3/2026: 6 + 1
    expect(lines.map(points)).toEqual([8, 3, 6, 1]);
    expect(lines[1].getAttribute('stroke-dasharray')).toBe('6 4');
    expect(fixture.nativeElement.querySelectorAll('circle').length).toBe(8 + 7 + 2);
    const tip = fixture.nativeElement.querySelectorAll('circle title')[7].textContent;
    expect(tip).toContain('Q4/2026');
    expect(tip).toContain('đạt 108%');
    expect(fixture.nativeElement.textContent).toContain('Kế hoạch 2027');
  });
});

describe('PlanQuarterSummaryComponent', () => {
  beforeEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  it('shows the share of each quarter, the change against last year and the past reach', () => {
    const fixture = TestBed.createComponent(PlanQuarterSummaryComponent);
    fixture.componentRef.setInput('year', 2027);
    fixture.componentRef.setInput('plan', [30, 33, 35, 42]);
    fixture.componentRef.setInput('history', [
      { ...hist(2025, 100, 104), actualQuarters: [22, 23, 28, 31] },
      { ...hist(2026, 120, 123), actualQuarters: [24, 30, 29, 40] },
    ]);
    fixture.detectChanges();
    const rows = [...fixture.nativeElement.querySelectorAll('tbody tr')].map((r: Element) =>
      [...r.children].map((c) => c.textContent?.trim()),
    );
    expect(rows[0]).toEqual(['Q1', '30', '21%', '+25%']);
    expect(rows[3]).toEqual(['Q4', '42', '30%', '+5%']);
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('+14% so với TT 2026');
    expect(text).toContain('103%'); // 2026: 123 / 120
    expect(text).toContain('104%'); // 2025: 104 / 100
    // shares: 2025 [21,22,27,30], 2026 [19,24,24,33], plan [21,24,25,30]
    const bars = fixture.debugElement
      .query(By.directive(PlanBarsComponent))
      .componentInstance.groups() as BarGroup[];
    expect(bars.map((b) => b.values)).toEqual([
      [21, 19, 21],
      [22, 24, 24],
      [27, 24, 25],
      [30, 33, 30],
    ]);
    expect(bars.every((b) => b.note === undefined)).toBeTrue();
    expect(fixture.nativeElement.querySelector('.shift')?.textContent).toContain(
      'Q4 kế hoạch 30%, thực tế 2026 là 33%',
    );
  });

  it('shows dashes when there is no past data', () => {
    const fixture = TestBed.createComponent(PlanQuarterSummaryComponent);
    fixture.componentRef.setInput('year', 2027);
    fixture.componentRef.setInput('plan', [null, null, null, null]);
    fixture.componentRef.setInput('history', []);
    fixture.detectChanges();
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Chưa có số liệu');
    expect(fixture.nativeElement.querySelector('.shift')).toBeNull();
  });

  it('uses round y-axis steps', () => {
    expect(niceStep(8.8 / 3)).toBe(5);
    expect(niceStep(2.2)).toBe(2.5);
    expect(niceStep(1700)).toBe(2000);
  });

  it('splits shares by largest remainder so they add up to 100', () => {
    expect(shares([24, 30, 29, 40])).toEqual([19, 24, 24, 33]);
    expect(shares([1, 1, 1, 0])).toEqual([34, 33, 33, 0]);
    expect(shares([null, null, null, null])).toEqual([null, null, null, null]);
  });
});

describe('PlanYearComponent / PlanQuarterComponent', () => {
  it('shows a card per KPI with its status and opens the department grid', () => {
    storeWith(samplePlan({ d1: 700 }));
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.detectChanges();
    const cards = fixture.nativeElement.querySelectorAll('article.card');
    expect(cards.length).toBe(2);
    expect(cards[0].textContent).toContain('KH_MOI');
    // a department that has the KPI without a number keeps it open
    expect(cards[0].querySelector('.rdot')).toBeNull();
    expect(cards[0].textContent).toContain('Còn 1 phòng');

    fixture.componentInstance.openFirstPending();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-plan-grid')).not.toBeNull();
  });

  const buttonIn = (fixture: ComponentFixture<unknown>, text: string) =>
    [...fixture.nativeElement.querySelectorAll('button')].find((b: HTMLButtonElement) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;

  it('clears the numbers of the picked department only in a KPI card of the year step', () => {
    const plan = samplePlan({ d1: 700, d2: 300 });
    const api = planApi(plan);
    storeWith(plan, api);
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('article.card .card-line') as HTMLElement).click();
    fixture.detectChanges();
    expect(buttonIn(fixture, 'Xoá số các phòng')).toBeDefined();

    fixture.debugElement
      .query(By.css('app-plan-grid'))
      .triggerEventHandler('selectRow', { id: 'd2' });
    fixture.detectChanges();
    buttonIn(fixture, 'Xoá số · Phòng Hai').click();

    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: 'd2', value: null, source: null },
    ]);
  });

  it('unpicks a row clicked again, so the button clears the whole KPI again', () => {
    storeWith(samplePlan({ d1: 700, d2: 300 }));
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('article.card .card-line') as HTMLElement).click();
    fixture.detectChanges();
    const grid = fixture.debugElement.query(By.css('app-plan-grid'));

    grid.triggerEventHandler('clickRow', { id: 'd2' });
    fixture.detectChanges();
    expect(buttonIn(fixture, 'Xoá số · Phòng Hai')).toBeDefined();
    expect(grid.componentInstance.pickedRow()).toBe('d2');

    grid.triggerEventHandler('clickRow', { id: 'd2' });
    fixture.detectChanges();
    expect(buttonIn(fixture, 'Xoá số các phòng')).toBeDefined();
    expect(grid.componentInstance.pickedRow()).toBeNull();
  });

  it('highlights the picked department in the chart of a KPI card', () => {
    storeWith(samplePlan({ d1: 700, d2: 300 }));
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('article.card .card-line') as HTMLElement).click();
    fixture.detectChanges();
    const groups = () =>
      fixture.debugElement
        .query(By.directive(PlanBarsComponent))
        .componentInstance.groups() as BarGroup[];
    expect(groups().some((g) => g.picked)).toBeFalse();

    fixture.debugElement
      .query(By.css('app-plan-grid'))
      .triggerEventHandler('clickRow', { id: 'd2' });
    fixture.detectChanges();

    expect(groups().map((g) => !!g.picked)).toEqual([false, true]);
    expect(fixture.nativeElement.querySelector('app-plan-bars rect.picked')).not.toBeNull();
  });

  it('draws the KPIs of a department card on their own scales and follows the picked KPI', () => {
    storeWith(samplePlan({ d1: 700, d2: 300 }));
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.componentRef.setInput('view', 'dept');
    fixture.detectChanges();
    (fixture.nativeElement.querySelectorAll('article.card .card-line')[0] as HTMLElement).click();
    fixture.detectChanges();
    const bars = () =>
      fixture.debugElement.query(By.directive(PlanBarsComponent)).componentInstance;
    const groups = () => bars().groups() as BarGroup[];

    expect(bars().scale()).toBe('group');
    // Phòng Một: KH_MOI 500 / 600 last year, plan 700 (+17%); NPS 75 / 78, plan 80 (+3%)
    expect(groups().map((g) => [g.label, g.values, g.note])).toEqual([
      ['KH_MOI', [500, 600, 700], '+17%'],
      ['NPS', [75, 78, 80], '+3%'],
    ]);
    expect(fixture.nativeElement.querySelector('.scope-tiles')?.textContent).toContain('2/2');

    fixture.debugElement
      .query(By.css('article app-plan-grid'))
      .triggerEventHandler('clickRow', { id: 'k2' });
    fixture.detectChanges();
    expect(groups().map((g) => !!g.picked)).toEqual([false, true]);
  });

  it('clears the numbers of the picked KPI only in a department card of the year step', () => {
    const plan = samplePlan({ d1: 700, d2: 300 });
    const api = planApi(plan);
    storeWith(plan, api);
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.componentRef.setInput('view', 'dept');
    fixture.detectChanges();
    const cards = fixture.nativeElement.querySelectorAll('article.card .card-line');
    (cards[0] as HTMLElement).click();
    fixture.detectChanges();
    expect(buttonIn(fixture, 'Xoá số · Phòng Một')).toBeDefined();

    fixture.debugElement
      .query(By.css('article app-plan-grid'))
      .triggerEventHandler('selectRow', { id: 'k1' });
    fixture.detectChanges();
    buttonIn(fixture, 'Xoá số · KH_MOI · Phòng Một').click();

    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: 'd1', value: null, source: null },
    ]);
  });

  it('lists department cards in the department view', () => {
    storeWith(samplePlan());
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.componentRef.setInput('view', 'dept');
    fixture.detectChanges();
    const names = [...fixture.nativeElement.querySelectorAll('article.card .name')].map(
      (n: Element) => n.textContent?.trim(),
    );
    expect(names).toEqual(['Phòng Một', 'Phòng Hai']);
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

  function deptView(plan: YearPlan, api = planApi(plan)) {
    storeWith(plan, api);
    const fixture = TestBed.createComponent(PlanYearComponent);
    fixture.componentRef.setInput('view', 'dept');
    fixture.detectChanges();
    return { fixture, api, page: fixture.nativeElement as HTMLElement };
  }

  /** The rows of the branch table: code, given out, left to give, departments entered. */
  const branchRows = (page: HTMLElement) =>
    [...page.querySelectorAll('.branch tbody tr:not(.band)')].map((tr) => {
      const text = [...tr.querySelectorAll('td')].map(
        (td) => td.querySelector('.cell-text')?.textContent?.trim() ?? '',
      );
      return [text[0], ...text.slice(-3)];
    });

  it('shows the branch as its own table above the departments, with what is left to give', () => {
    const { page } = deptView(samplePlan({ d1: 700 }));

    expect(page.querySelector('.branch h2')?.textContent).toContain('Chi nhánh');
    expect(branchRows(page)).toEqual([
      ['KH_MOI', '700', '300', '1/2 phòng'],
      // an average is not shared out
      ['NPS', '—', '—', '2/2 phòng'],
    ]);
    expect(page.querySelector('.branch .section-head p')?.textContent).toContain(
      '2 KPI · đã nhập đủ số · so với 2026:',
    );
    expect(page.textContent).toContain('2 phòng · 1 phòng đã nhập đủ số');
    // two KPIs fit, so there is nothing to expand
    expect(page.textContent).not.toContain('Mở hết bảng');
  });

  it('follows the language in the table headings', () => {
    const { fixture, page } = deptView(samplePlan());
    const heads = () => page.querySelector('.branch thead')?.textContent;
    expect(heads()).toContain('Còn phải giao');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();

    expect(heads()).toContain('Left to give');
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('saves a branch number typed in the branch table', () => {
    const { fixture, api } = deptView(samplePlan({ d1: 700 }));

    fixture.debugElement
      .query(By.css('.branch app-plan-grid'))
      .triggerEventHandler('commit', [{ rowId: 'k1', colKey: 'plan', value: 1200 }]);

    expect(api.saveCells.calls.mostRecent().args[2]).toEqual([
      { kpiId: 'k1', departmentId: null, value: 1200, source: 'USER' },
    ]);
  });

  it('lists only the KPIs no department has, and all of them again', () => {
    const plan = samplePlan({ d1: 700 });
    const none = notGiven().kpis[1];
    const { fixture, page } = deptView({ ...plan, kpis: [plan.kpis[0], none] });

    buttonIn(fixture, '1 KPI chưa giao phòng').click();
    fixture.detectChanges();
    expect(branchRows(page)).toEqual([['NPS', '—', '—', 'Chưa giao']]);

    buttonIn(fixture, 'Xem tất cả KPI').click();
    fixture.detectChanges();
    expect(branchRows(page).length).toBe(2);
  });

  it('scrolls a long branch table until it is expanded', () => {
    const plan = samplePlan();
    const many = Array.from({ length: 9 }, (_, i) => ({ ...plan.kpis[0], kpiId: `k${i}` }));
    const { fixture, page } = deptView({ ...plan, kpis: many });
    expect(page.querySelector('.branch .scrolls')).not.toBeNull();

    buttonIn(fixture, 'Mở hết bảng').click();
    fixture.detectChanges();

    expect(page.querySelector('.branch .scrolls')).toBeNull();
    expect(buttonIn(fixture, 'Thu gọn bảng')).toBeDefined();
  });

  it('shows every department of a new year with no KPI, and the KPIs nobody has', () => {
    const { fixture, page } = deptView(notGiven());
    const cards = page.querySelectorAll('article.card');
    expect(cards.length).toBe(2);
    expect(cards[0].textContent).toContain('Chưa có KPI');
    expect(page.textContent).toContain('2 phòng · chưa phòng nào có KPI');
    expect(buttonIn(fixture, '2 KPI chưa giao phòng')).toBeDefined();
    expect(branchRows(page)).toEqual([
      ['KH_MOI', '0', '1.000', 'Chưa giao'],
      ['NPS', '—', '—', 'Chưa giao'],
    ]);
  });

  it('gives a department the KPIs it had last year', () => {
    const { fixture, api } = deptView(notGiven());
    buttonIn(fixture, 'Lấy theo 2026').click();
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
    const { fixture, api } = deptView(samplePlan());
    buttonIn(fixture, 'Chia theo gợi ý').click();
    const cells = api.saveCells.calls.mostRecent().args[2];
    expect(cells.map((c) => [c.kpiId, c.departmentId])).toEqual([['k1', 'd1']]);
    expect(cells[0].value).toBeGreaterThan(0);
  });

  it('gives the picked KPIs to several departments, skipping the pairs already given', () => {
    const plan = notGiven();
    plan.kpis[0].departments[1] = { ...plan.kpis[0].departments[1], deptYearId: 'dy' };
    const { fixture, api, page } = deptView(plan);
    [...page.querySelectorAll('article.card')][0].querySelectorAll('button').forEach((b) => {
      if (b.textContent?.includes('Thêm KPI')) b.click();
    });
    fixture.detectChanges();
    const modal = page.querySelector('app-plan-give-kpi-modal') as HTMLElement;
    const boxes = modal.querySelectorAll<HTMLInputElement>('input[type="checkbox"]');
    expect(modal.textContent).toContain('Thêm KPI cho Phòng Một');
    expect(buttonIn(fixture, 'Thêm 0 KPI cho 0 phòng').disabled).toBeTrue();

    boxes[0].click(); // every KPI shown
    boxes[3].click(); // every department
    fixture.detectChanges();
    buttonIn(fixture, 'Thêm 2 KPI cho 2 phòng').click();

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
    const { fixture, page } = deptView(plan);
    [...page.querySelectorAll('article.card')][0].querySelectorAll('button').forEach((b) => {
      if (b.textContent?.includes('Thêm KPI')) b.click();
    });
    fixture.detectChanges();
    const row = [...page.querySelectorAll('app-plan-give-kpi-modal .row')].find((r) =>
      r.textContent?.includes('NPS'),
    )!;
    expect(row.querySelector('input')?.disabled).toBeTrue();
    expect(row.textContent).toContain('Phòng không có nhân sự phụ trách');
  });

  it('only splits SUM KPIs by quarter and counts the fixed ones', () => {
    storeWith(samplePlan({ d1: 600, d2: 400 }));
    const fixture = TestBed.createComponent(PlanQuarterComponent);
    fixture.detectChanges();
    const cards = fixture.nativeElement.querySelectorAll('article.card');
    expect(cards.length).toBe(1);
    expect(cards[0].textContent).toContain('KH_MOI');
    expect(fixture.nativeElement.querySelector('.note')).not.toBeNull();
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

  function render(plan: YearPlan, version: string | null = null) {
    const api = planApi(plan);
    api.getDraft.and.returnValue(throwError(() => new Error('not needed')));
    const departments = jasmine.createSpyObj<DepartmentService>('DepartmentService', ['list']);
    departments.list.and.returnValue(
      of({ items: [branch], totalCount: 1, page: 1, pageSize: 100 }),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetPlanService, useValue: api },
        { provide: DepartmentService, useValue: departments },
        {
          provide: TargetAssignmentService,
          useValue: jasmine.createSpyObj<TargetAssignmentService>('TargetAssignmentService', [
            'getSetup',
            'publish',
          ]),
        },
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
    return { fixture, api, navigate };
  }

  it('loads the plan of the branch and starts on the year step with red dots', () => {
    const { fixture, api } = render(samplePlan());
    expect(api.get).toHaveBeenCalledWith('br1', 2027);
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('h1')?.textContent).toContain('2027');
    expect(page.querySelector('app-plan-year')).not.toBeNull();
    expect(page.querySelector('.view-switch .rdot')?.textContent?.trim()).toBe('1');
  });

  const buttonWith = (page: HTMLElement, text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;

  it('sends a year with no plan back to the plan list', () => {
    const { fixture, navigate } = render({ ...samplePlan(), status: 'NONE', kpis: [] });
    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('app-plan-year')).toBeNull();
    expect(page.querySelector('.state-card')?.textContent).toContain('2027');

    buttonWith(page, 'Danh sách kế hoạch').click();

    expect(navigate).toHaveBeenCalledWith(['/target-setup']);
  });

  it('goes back to the plan list from the breadcrumb', () => {
    const { fixture, navigate } = render(samplePlan());
    const crumb = fixture.nativeElement.querySelector('.breadcrumb .crumb') as HTMLButtonElement;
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

  it('saves the plan on screen as a new version from the header', () => {
    const { fixture, api } = render(samplePlan());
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
    const page = fixture.nativeElement as HTMLElement;

    buttonWith(page, 'Lưu phiên bản').click();
    fixture.detectChanges();
    buttonWith(page, 'Lưu thành phiên bản mới').click();

    expect(api.createDraft).toHaveBeenCalledWith('br1', 2027, null, jasmine.any(String));
  });

  it('fills empty cells from the suggestion menu', () => {
    const { fixture, api } = render(samplePlan());
    const button = [...fixture.nativeElement.querySelectorAll('button')].find(
      (b: HTMLButtonElement) => b.textContent?.trim() === '✦ Gợi ý',
    ) as HTMLButtonElement;
    button.click();
    fixture.detectChanges();
    const fill = [...fixture.nativeElement.querySelectorAll('button')].find(
      (b: HTMLButtonElement) => b.textContent?.trim() === 'Điền ô trống',
    ) as HTMLButtonElement;
    fill.click();
    expect(api.saveCells).toHaveBeenCalled();
  });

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
  });
});
