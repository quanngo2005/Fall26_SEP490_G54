import { Component, computed, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { of, Subject, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanKpi,
  PlanValue,
  PlanVersionDetail,
  VersionKpi,
  VersionRow,
  VersionValue,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { PlanQuarterComponent } from './plan-quarter.component';
import { PlanYearComponent } from './plan-year.component';
import { TargetPlanStore } from './target-plan.store';
import { changedKpis, VersionSheet, VersionSheetText } from './version-sheet';

const pv = (value: number | null): PlanValue => ({ value, source: null });
const none = { year: pv(null), quarters: [null, null, null, null].map(pv), history: [] };
const history = [
  {
    year: 2026,
    target: null,
    actual: 100,
    actualQuarters: [10, 20, 30, 40],
    targetQuarters: [null, null, null, null],
  },
];

const kpi = (kpiId: string, code: string, more: Partial<PlanKpi> = {}): PlanKpi => ({
  kpiId,
  code,
  name: `Tên ${code}`,
  unit: 'KH',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  groupCode: 'G',
  groupName: 'Kinh doanh',
  branchYearId: kpiId,
  status: 'ACTIVE',
  ...none,
  departments: [
    { departmentId: 'd1', eligible: true, headcount: 3, deptYearId: null, ...none, history },
    { departmentId: 'd2', eligible: true, headcount: 2, deptYearId: null, ...none },
  ],
  ...more,
});
/** Phòng 1 has the KPI in effect: 40 a quarter; Phòng 2 could work on it. */
const known = (): PlanKpi => {
  const values = { year: pv(160), quarters: [40, 40, 40, 40].map(pv), history: [] };
  const [first, second] = kpi('k', 'KPI_QR').departments;
  return kpi('k', 'KPI_QR', {
    ...values,
    departments: [{ ...first, ...values, deptYearId: 'dy' }, second],
  });
};
const NEW = 'KPI_INSURANCE';
const plan = (kpis: PlanKpi[]): YearPlan => ({
  branchId: 'b',
  branchCode: 'CN',
  year: 2027,
  hasYearPeriod: true,
  status: 'ACTIVE',
  historyYears: [2026],
  departments: [
    { id: 'd1', code: 'P1', name: 'Phòng 1' },
    { id: 'd2', code: 'P2', name: 'Phòng 2' },
  ],
  kpis,
  catalog: [
    { kpiId: 'n', code: NEW, name: NEW, unit: 'KH', groupName: 'G', hadPreviousYearTarget: false },
  ] as YearPlan['catalog'],
  periods: [],
});

const kept = (value: number): VersionValue => ({ value, applied: value, editable: true });
const fresh = (value: number | null): VersionValue => ({ value, applied: null, editable: true });
const inEffect = (departmentId: string | null, year = 160): VersionRow => ({
  departmentId,
  year: { ...kept(160), value: year },
  quarters: [40, 40, 40, 40].map(kept),
  months: [],
});
const added = (departmentId: string | null, ...quarters: (number | null)[]): VersionRow => {
  const typed = quarters.filter((q) => q !== null);
  return {
    departmentId,
    year: fresh(typed.length ? typed.reduce((sum, q) => sum + q, 0) : null),
    quarters: quarters.map(fresh),
    months: [],
  };
};
const versionKpi = (kpiId: string, branch: VersionRow, departments: VersionRow[]): VersionKpi => ({
  kpiId,
  code: kpiId === 'n' ? NEW : 'KPI_QR',
  name: 'Tên',
  unit: 'KH',
  aggregationType: 'SUM',
  branch,
  departments,
});
const detail = (kpis: VersionKpi[]): PlanVersionDetail => ({
  id: 'v2',
  number: 2,
  name: 'Bán bảo hiểm',
  status: 'DRAFT',
  kind: 'BRANCH',
  reasons: ['DOCUMENT'],
  reasonType: null,
  reason: null,
  document: null,
  branchId: 'b',
  year: 2027,
  branchYearId: 'by',
  periods: [],
  kpis,
  departments: [],
});
const old = versionKpi('k', inEffect(null), [inEffect('d1')]);
/** The new KPI starts in quarter 2; Phòng 1 still misses quarter 4. */
const started = detail([
  old,
  versionKpi('n', added(null, null, 13, 7, 8), [
    added('d1', null, 4, 2, null),
    added('d2', null, 9, 5, 8),
  ]),
]);

@Component({
  imports: [PlanYearComponent, PlanQuarterComponent],
  template: `
    @if (step() === 'year') {
  <app-plan-year view="kpi" query="" filter="all" group="" unit="" [compareTwoYears]="false" />
} @else {
  <app-plan-quarter view="kpi" query="" filter="all" group="" unit="" [compareTwoYears]="false" />
}
  `,
})
class Host {
  readonly step = signal<'year' | 'quarter'>('quarter');
}

describe('a version that adds a KPI or a department', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let store: TargetPlanStore;
  let fixture: ComponentFixture<Host>;
  const text = (el: Element | null | undefined) =>
    (el?.textContent ?? '').replace(/\s+/g, ' ').trim();

  beforeEach(() => {
    api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
      'get',
      'saveVersionKpis',
      'saveVersionCells',
    ]);
    api.get.and.returnValue(of(plan([known(), kpi('n', NEW)])));
    api.saveVersionKpis.and.returnValue(of(started));
    api.saveVersionCells.and.returnValue(of(started));
    TestBed.configureTestingModule({
      providers: [TargetPlanStore, { provide: TargetPlanService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    store = TestBed.inject(TargetPlanStore);
    store.branchId.set('b');
    store.setPlan(plan([known()]));
  });

  const find = (id: string) => store.kpis().find((k) => k.kpiId === id)!;
  function show(step: 'year' | 'quarter'): HTMLElement {
    fixture = TestBed.createComponent(Host);
    fixture.componentInstance.step.set(step);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }
  function open(page: HTMLElement, code: string): void {
    const row = [...page.querySelectorAll('tbody tr')].find((r) => text(r).includes(code))!;
    if (row.getAttribute('aria-expanded') !== 'true') {
      row.children[0].dispatchEvent(new MouseEvent('mousedown', { bubbles: true, detail: 1 }));
      fixture.detectChanges();
    }
  }
  const button = (page: HTMLElement, label: string) =>
    [...page.querySelectorAll('button')].filter((b) => text(b).includes(label));

  it('gives a new KPI to every department that can work on it', () => {
    store.openPlanVersion(detail([old]));
    expect(store.plan()?.catalog.length).toBe(1);
    store.updateKpis(['n'], []);

    expect(api.get).toHaveBeenCalledOnceWith('b', 2027, ['n']);
    expect(api.saveVersionKpis).toHaveBeenCalledWith(
      'v2',
      [
        { kpiId: 'n', departmentId: 'd1' },
        { kpiId: 'n', departmentId: 'd2' },
      ],
      [],
    );
    expect(store.isAdded(find('n'), null)).toBeTrue();
    expect(store.isAdded(find('k'), null)).toBeFalse();
    expect(store.plan()?.catalog).toEqual([]);
    // the plan in effect does not have it once the version is closed
    store.closePlanVersion();
    expect(store.kpis().map((k) => k.kpiId)).toEqual(['k']);
  });

  it('lists a KPI on a page that was open before it had been read', () => {
    const answer = new Subject<YearPlan>();
    api.get.and.returnValue(answer);
    const listed = computed(() => store.inEffect().map((k) => k.kpiId));
    store.openPlanVersion(started);
    expect(listed()).toEqual(['k']);
    answer.next(plan([known(), kpi('n', NEW)]));
    expect([...listed()].sort()).toEqual(['k', 'n']);
  });

  it('reads the KPIs a saved draft adds, and says when that fails', () => {
    store.openPlanVersion(started);
    expect(find('n').departments[0].headcount).toBe(3);
    store.closePlanVersion();
    api.get.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 500, error: { message: 'Lỗi' } })),
    );
    store.openPlanVersion(started);
    expect(store.kpis().map((k) => k.kpiId)).toEqual(['k']);
    expect(store.message()?.kind).toBe('error');
  });

  it('is complete once every quarter from the first one on has a number', () => {
    store.openPlanVersion(started);
    const added = find('n');
    expect(store.firstQuarter(added, 'd1')).toBe(1);
    expect(store.quarterDone(added, 'd1')).toBeFalse();
    expect(store.quarterDone(added, 'd2')).toBeTrue();
    expect(store.unassignedKpis()).toEqual([]);
    expect(store.monthQuarterEntered(added, 'd1', 0)).toBeTrue();
    expect(store.monthRowEntered(added, 'd1')).toBeFalse();

    const row = { kpiId: 'n', departmentId: 'd1', sources: [null, null, null, null] };
    store.saveQuarters([{ ...row, quarters: [null, 4, null, 4] }]);
    expect(api.saveVersionCells).toHaveBeenCalledWith('v2', [
      { kpiId: 'n', departmentId: 'd1', periodType: 'QUARTER', index: 3, value: null },
      { kpiId: 'n', departmentId: 'd1', periodType: 'QUARTER', index: 4, value: 4 },
    ]);
    // what is in effect cannot be emptied
    api.saveVersionCells.calls.reset();
    store.saveQuarters([{ ...row, kpiId: 'k', quarters: [40, 40, 40, null] }]);
    expect(api.saveVersionCells).not.toHaveBeenCalled();
  });

  it('shows what is new in the quarter step, with the ways to change it', () => {
    store.openPlanVersion(started);
    const page = show('quarter');
    open(page, NEW);
    const rows = () => [...page.querySelectorAll('tbody tr')].map(text);
    expect(rows().find((r) => r.includes(NEW))).toContain('chỉ tiêu chính mới');
    expect(rows().find((r) => r.startsWith('Phòng 1'))).toMatch(/2\/3 quý ?thiếu 1/);
    expect(rows().find((r) => r.startsWith('Phòng 2'))).toMatch(/3\/3 quý$/);
    expect(rows().find((r) => r.startsWith('Phòng 2'))).not.toContain('Nhập số');

    button(page, 'Bỏ KPI này')[0].click();
    expect(api.saveVersionKpis).toHaveBeenCalledWith(
      'v2',
      [],
      [{ kpiId: 'n', departmentId: null }],
    );
  });

  it('gives a KPI in effect to one more department in the year step', () => {
    const given = versionKpi('k', { ...inEffect(null), year: { ...kept(160), value: 170 } }, [
      inEffect('d1'),
      added('d2', null, null, null, 10),
    ]);
    store.openPlanVersion(detail([old]));
    store.setDepartments([{ kpiId: 'k', departmentId: 'd2' }]);
    expect(api.saveVersionKpis).toHaveBeenCalledWith(
      'v2',
      [{ kpiId: 'k', departmentId: 'd2' }],
      [],
    );
    store.openPlanVersion(detail([given]));
    const page = show('year');
    const rows = () => [...page.querySelectorAll('tbody tr')].map(text);
    open(page, 'KPI_QR');
    expect(rows().find((r) => r.includes('KPI_QR'))).toContain('giao thêm 1 phòng');
    expect(rows().find((r) => r.startsWith('Phòng 2'))).toContain('mới giao');
    expect(rows().find((r) => r.startsWith('Phòng 1'))).not.toContain('mới giao');
    expect(button(page, 'Thêm KPI').length).toBe(1);
    expect(button(page, 'Bỏ KPI này').length).toBe(0);
  });

  it('splits a year like last year, from the quarter the KPI starts in', () => {
    store.openPlanVersion(
      detail([old, versionKpi('n', added(null, null, 90, 0, 0), [added('d1', null, 90, 0, 0)])]),
    );
    store.suggestAdded(find('n'));
    expect(api.saveVersionCells.calls.mostRecent().args[1].map((c) => c.value)).toEqual([
      20, 30, 40,
    ]);
  });

  it('compares a new number with nothing when the version is reviewed', () => {
    store.openPlanVersion(started);
    expect(changedKpis(started).map((k) => k.kpiId)).toEqual(['n']);
    const localization = TestBed.inject(I18nService).localization;
    const sheet = new VersionSheet(
      started,
      store.inEffect(),
      { type: 'QUARTER', index: 2 },
      { done: 0, share: 0.5 },
      {
        plan: localization.targetPlan,
        change: localization.targetChange,
        number: (v) => `${v ?? '—'}`,
        percent: (v) => `${v}`,
        unit: (u) => u,
      } as VersionSheetText,
    );
    const [head, first] = sheet.rows(new Set(['n']));
    expect(head.tags).toEqual([{ text: 'chỉ tiêu chính mới', short: 'mới', tone: 'teal' }]);
    expect(head.cells['now']).toEqual(jasmine.objectContaining({ text: '—' }));
    expect(head.cells['yTarget']).toEqual({ kind: 'change', from: '—', to: '28' });
    expect(first.cells['next']).toEqual(jasmine.objectContaining({ text: '4' }));
  });
});
