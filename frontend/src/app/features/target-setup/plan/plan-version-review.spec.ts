import { HttpErrorResponse } from '@angular/common/http';
import { fakeAsync, flush, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanKpi,
  PlanValue,
  PlanVersionDetail,
  VersionRow,
  VersionValue,
  YearPlan,
} from '../../../core/target-plan.models';
import { TargetOverviewService } from '../../../core/target-overview.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { GridChange, GridNotice, PlanGridComponent } from './plan-grid.component';
import { PlanMonthComponent } from './plan-month.component';
import { PlanVersionReviewComponent } from './plan-version-review.component';
import { overlayVersion, TargetPlanStore } from './target-plan.store';

const pv = (value: number | null): PlanValue => ({ value, source: value === null ? null : 'USER' });
const val = (value: number, applied = value, editable = true): VersionValue => ({
  value,
  applied,
  editable,
});

/** One SUM KPI split over one department: year 1200, quarters 300, months 100 (`months` overrides). */
function plan(months: (number | null)[] = Array.from({ length: 12 }, () => 100)): YearPlan {
  const values = {
    year: pv(1200),
    quarters: [300, 300, 300, 300].map(pv),
    months: months.map(pv),
    history: [],
  };
  const kpi: PlanKpi = {
    kpiId: 'k',
    code: 'MO_THE',
    name: 'Mở thẻ',
    unit: 'thẻ',
    aggregationType: 'SUM',
    direction: 'HIGHER_BETTER',
    groupCode: 'G',
    groupName: 'Nhóm',
    branchYearId: 'by',
    status: 'ACTIVE',
    ...values,
    departments: [
      { departmentId: 'd1', eligible: true, headcount: 3, deptYearId: 'dy', ...values },
      { departmentId: 'd2', eligible: true, headcount: 2, deptYearId: 'dy2', ...values },
    ],
  };
  return {
    branchId: 'b',
    branchCode: 'CN',
    year: 2027,
    hasYearPeriod: true,
    status: 'ACTIVE',
    historyYears: [],
    departments: [
      { id: 'd1', code: 'P1', name: 'Phòng 1' },
      { id: 'd2', code: 'P2', name: 'Phòng 2' },
    ],
    kpis: [kpi],
    catalog: [],
    periods: [],
  };
}

function row(departmentId: string | null, month12: VersionValue): VersionRow {
  return {
    departmentId,
    year: val(1200),
    quarters: [val(300, 300, false), val(300), val(300), val(300)],
    months: [...Array.from({ length: 11 }, (_, i) => val(100, 100, i > 2)), month12],
  };
}

function detail(
  status: PlanVersionDetail['status'] = 'DRAFT',
  month12 = val(100),
): PlanVersionDetail {
  return {
    id: 'v2',
    number: 2,
    name: 'Giảm T12',
    status,
    reason: status === 'DRAFT' ? null : 'Thị trường',
    branchId: 'b',
    year: 2027,
    branchYearId: 'by',
    periods: [],
    kpis: [
      {
        kpiId: 'k',
        code: 'MO_THE',
        name: 'Mở thẻ',
        unit: 'thẻ',
        aggregationType: 'SUM',
        branch: row(null, month12),
        departments: [row('d1', month12)],
      },
    ],
    departments: [
      {
        departmentId: 'd1',
        name: 'Phòng 1',
        changed: status !== 'DRAFT',
        hasEmployeeTargets: true,
        status: status === 'PENDING_DM' ? 'WAITING_DM' : 'UNCHANGED',
      },
    ],
  };
}

let api: jasmine.SpyObj<TargetPlanService>;
let overview: jasmine.SpyObj<TargetOverviewService>;

function setup(start: YearPlan = plan()): TargetPlanStore {
  api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
    'saveVersionCells',
    'saveMonths',
    'saveQuarters',
    'versionImpact',
    'applyVersion',
  ]);
  overview = jasmine.createSpyObj<TargetOverviewService>('TargetOverviewService', [
    'remindDepartmentManager',
  ]);
  TestBed.configureTestingModule({
    providers: [
      TargetPlanStore,
      { provide: TargetPlanService, useValue: api },
      { provide: TargetOverviewService, useValue: overview },
    ],
  });
  TestBed.inject(I18nService).setLanguage('vi');
  const store = TestBed.inject(TargetPlanStore);
  store.branchId.set('b');
  store.setPlan(start);
  return store;
}

describe('version mode of the year plan', () => {
  it('lays the version over the published plan, keeping only its departments', () => {
    const shown = overlayVersion(plan(), detail('DRAFT', val(80, 100)));
    expect(shown.kpis[0].departments.map((d) => d.departmentId)).toEqual(['d1']);
    expect(shown.kpis[0].departments[0].months?.[11].value).toBe(80);
  });

  it('marks closed and changed cells and sends only the changed open months', () => {
    const store = setup();
    store.openPlanVersion(detail('DRAFT', val(80, 100)));
    expect(store.isVersion()).toBeTrue();
    expect(store.isDraft()).toBeTrue();
    expect(store.canShape()).toBeFalse();
    const kpi = store.kpis()[0];

    const closed = store.versionCell({ text: '100', edit: true }, kpi, 'd1', 'MONTH', 1);
    expect(closed.edit).toBeFalse();
    expect(closed.locked).toBeTrue();
    const changed = store.versionCell({ text: '80', edit: true }, kpi, 'd1', 'MONTH', 12);
    expect(changed.edit).toBeTrue();
    expect(changed.text).toBe('80');
    expect(changed.tone).toBe('changed');
    expect(changed.title).toBe('đang: 100');
    // the branch of a KPI split by department is their sum
    expect(store.versionCell({ text: '1200', edit: true }, kpi, null, 'YEAR', 1).edit).toBeFalse();

    api.saveVersionCells.and.returnValue(of(detail('DRAFT', val(120, 100))));
    store.saveMonths([{ kpiId: 'k', departmentId: 'd1', quarter: 4, months: [100, 80, 120] }]);
    expect(api.saveVersionCells).toHaveBeenCalledWith('v2', [
      { kpiId: 'k', departmentId: 'd1', periodType: 'MONTH', index: 11, value: 80 },
      { kpiId: 'k', departmentId: 'd1', periodType: 'MONTH', index: 12, value: 120 },
    ]);
    expect(api.saveMonths).not.toHaveBeenCalled();

    store.closePlanVersion();
    expect(store.isVersion()).toBeFalse();
    expect(store.kpis()[0].departments.length).toBe(2);
  });
});

describe('PlanVersionReviewComponent', () => {
  const impact = {
    departments: [
      {
        kpiId: 'k',
        kpiCode: 'MO_THE',
        departmentId: 'd1',
        departmentName: 'Phòng 1',
        periodCode: '2027-12',
        oldValue: 100,
        newValue: 80,
      },
    ],
    employees: [
      {
        kpiId: 'k',
        kpiCode: 'MO_THE',
        employeeId: 'e1',
        employeeCode: 'NV1',
        employeeName: 'An',
        departmentId: 'd1',
        periodCode: '2027-Q4',
        oldValue: 50,
        newValue: 40,
        actual: 42.5,
        oldPercent: 85,
        newPercent: 106.25,
        belowActual: true,
      },
    ],
  };
  const button = (el: HTMLElement, label: string) =>
    (Array.from(el.querySelectorAll('button')) as HTMLButtonElement[]).find((b) =>
      b.textContent?.includes(label),
    )!;

  it('shows the impact, requires a reason and applies', fakeAsync(() => {
    const store = setup();
    const draft = detail();
    store.openPlanVersion({
      ...draft,
      departments: draft.departments.map((d) => ({ ...d, status: 'WAITING_DM' })),
    });
    api.versionImpact.and.returnValue(of(impact));
    const fixture = TestBed.createComponent(PlanVersionReviewComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('100 → 80');
    expect(el.textContent).toContain('Tháng 12/2027');
    expect(el.textContent).toContain('Quý 4/2027');
    expect(el.textContent).toContain('85% → 106,3%');
    // nobody was told yet, so there is nothing to remind of
    expect(el.textContent).toContain('Phòng phải xác nhận sau khi áp dụng');
    expect(button(el, 'Nhắc')).toBeUndefined();

    button(el, 'Áp dụng phiên bản').click();
    fixture.detectChanges();
    expect(api.applyVersion).not.toHaveBeenCalled();
    expect(el.querySelector('.reason + .message')?.textContent).toContain('Cần nhập lý do');

    const reason = el.querySelector('textarea') as HTMLTextAreaElement;
    reason.value = 'Thị trường';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(el.querySelector('.message')).toBeNull();
    let applied = false;
    fixture.componentInstance.applied.subscribe(() => (applied = true));
    api.applyVersion.and.returnValue(of(detail('PENDING_DM')));
    button(el, 'Áp dụng phiên bản').click();
    expect(api.applyVersion).toHaveBeenCalledWith('v2', 'Thị trường');
    expect(applied).toBeTrue();
    expect(store.message()?.text).toContain('Chờ trưởng phòng');
    flush();
  }));

  it('reminds a manager of a version waiting for them', () => {
    const store = setup();
    store.openPlanVersion(detail('PENDING_DM'));
    overview.remindDepartmentManager.and.returnValue(
      of({ departmentId: 'd1', sentAt: '2027-01-13T08:00:00Z' }),
    );
    const fixture = TestBed.createComponent(PlanVersionReviewComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(api.versionImpact).not.toHaveBeenCalled();
    button(el, 'Nhắc').click();
    fixture.detectChanges();
    expect(overview.remindDepartmentManager).toHaveBeenCalledWith('by', 'd1');
    expect(el.textContent).toContain('Đã gửi nhắc');
  });
});

describe('PlanMonthComponent', () => {
  const noMonths = Array.from({ length: 12 }, () => null);
  const draftPlan = (months?: (number | null)[]): YearPlan => ({
    ...plan(months),
    status: 'DRAFT',
  });

  function render(start: YearPlan, quarter = 0) {
    const store = setup(start);
    api.saveMonths.and.returnValue(of(start));
    const fixture = TestBed.createComponent(PlanMonthComponent);
    const notices: GridNotice[] = [];
    fixture.componentInstance.notify.subscribe((n) => notices.push(n));
    fixture.componentRef.setInput('quarter', quarter);
    fixture.detectChanges();
    const grid = fixture.debugElement.query(By.directive(PlanGridComponent));
    const table = grid.componentInstance as PlanGridComponent;
    return {
      store,
      fixture,
      notices,
      page: fixture.nativeElement as HTMLElement,
      columns: () => table.columns().map((c) => c.key),
      cell: (id: string, key: string) =>
        table.cell()(
          { id },
          table.columns().find((c) => c.key === key)!,
        ),
      commit: (...changes: GridChange[]) => grid.triggerEventHandler('commit', changes),
    };
  }

  const month = (m: number, value: number | null, q = 0): GridChange => ({
    rowId: 'k|d1',
    colKey: `plan-${q}-${m}`,
    value,
  });

  it('shows the months of the chosen quarter next to the same months last year', () => {
    const start = draftPlan();
    start.kpis[0].departments[0].history = [
      {
        year: 2026,
        target: 1200,
        actual: 1100,
        targetQuarters: [300, 300, 300, 300],
        actualQuarters: [null, 270, null, null],
        actualMonths: Array.from({ length: 12 }, (_, i) => 80 + i),
      },
    ];
    const { page, columns, cell } = render(start, 1);

    expect(columns()).toEqual([
      'name',
      'unit',
      'target-2026-0',
      'target-2026-1',
      'target-2026-2',
      'actual-2026-0',
      'actual-2026-1',
      'actual-2026-2',
      'quarter',
      'plan-1-0',
      'plan-1-1',
      'plan-1-2',
      'left',
      'done',
      'remove',
    ]);
    expect(page.querySelector('thead')?.textContent).toContain('Tháng 4');
    // last year was not split by month: a third of its quarter
    expect(cell('k|d1', 'target-2026-0')).toEqual(
      jasmine.objectContaining({
        text: '100',
        title: 'Mục tiêu quý chia 3 (năm đó chưa chia tháng)',
      }),
    );
    expect(cell('k|d1', 'actual-2026-0').text).toBe('83');
    expect(cell('k|d1', 'quarter').text).toBe('300');
  });

  it('keeps the typed months on screen and saves them once they add up', () => {
    const { store, cell, commit, notices } = render(draftPlan(noMonths));
    expect(cell('k|d1', 'plan-0-0').edit).toBeTrue();
    expect(cell('k', 'plan-0-0').edit).toBeFalse();

    commit(month(0, 90), month(1, 100));
    expect(api.saveMonths).not.toHaveBeenCalled();
    expect(cell('k|d1', 'plan-0-1').text).toBe('100');
    expect(cell('k|d1', 'left')).toEqual(jasmine.objectContaining({ text: '110' }));
    // the KPI shows the total of its departments
    expect(cell('k', 'plan-0-0').text).toBe('90');

    commit(month(2, 120));
    expect(api.saveMonths).not.toHaveBeenCalled();
    expect(cell('k|d1', 'left').tone).toBe('bad');
    expect(notices.at(-1)).toEqual({
      kind: 'error',
      text: 'Chưa lưu: 3 tháng phải cộng lại bằng 300.',
    });
    expect(store.hasMonthDrafts()).toBeTrue();

    commit(month(2, 110));
    expect(notices.at(-1)?.kind).toBe('ok');
    expect(store.hasMonthDrafts()).toBeFalse();
    expect(api.saveMonths).toHaveBeenCalledOnceWith('b', 2027, [
      { kpiId: 'k', departmentId: 'd1', quarter: 1, months: [90, 100, 110] },
    ]);
    expect(store.counts().monthRows).toBe(2);
  });

  it('counts a quarter with unsaved months as not split, also after leaving the step', () => {
    const { store, fixture, commit } = render(draftPlan(Array.from({ length: 12 }, () => 100)));
    const kpi = () => store.kpis()[0];
    expect(store.monthQuarterEntered(kpi(), 'd1', 0)).toBeTrue();

    commit(month(0, 120));
    fixture.destroy();

    expect(store.monthQuarterEntered(kpi(), 'd1', 0)).toBeFalse();
    expect(store.monthDraft(kpi(), 'd1', 0)).toEqual([120, 100, 100]);
  });

  it('writes an undone month to its own quarter, not to the one on screen', () => {
    const { commit } = render(draftPlan(Array.from({ length: 12 }, () => 100)), 1);
    commit(month(0, null), month(1, null), month(2, null));

    expect(api.saveMonths).toHaveBeenCalledOnceWith('b', 2027, [
      { kpiId: 'k', departmentId: 'd1', quarter: 1, months: [null, null, null] },
    ]);
  });

  it('ignores the undo of a KPI that was taken out of the plan', () => {
    const { commit } = render(draftPlan(noMonths));
    commit({ rowId: 'gone|d1', colKey: 'plan-0-0', value: 5 });

    expect(api.saveMonths).not.toHaveBeenCalled();
  });

  it('forgets the typed months when the months or the quarter are replaced', () => {
    const { store, cell, commit } = render(draftPlan(noMonths));
    api.saveQuarters.and.returnValue(of(draftPlan(noMonths)));
    commit(month(0, 90));
    store.clearMonths((_, scope) => scope === 'd1');
    expect(cell('k|d1', 'plan-0-0')).toEqual(jasmine.objectContaining({ text: '', value: null }));

    commit(month(0, 90));
    store.saveQuarters([
      { kpiId: 'k', departmentId: 'd1', quarters: [1, 1, 1, 1], sources: [null, null, null, null] },
    ]);
    expect(store.hasMonthDrafts()).toBeFalse();
  });

  it('keeps typed months whose save failed and sends them again', () => {
    const { store, cell, commit } = render(draftPlan(noMonths));
    api.saveMonths.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    commit(month(0, 90), month(1, 100), month(2, 110));
    expect(cell('k|d1', 'plan-0-2').text).toBe('110');
    expect(store.hasMonthDrafts()).toBeTrue();

    api.saveMonths.and.returnValue(of(draftPlan(noMonths)));
    store.fillEmptyMonths(store.kpis()[0], 1);
    expect(api.saveMonths.calls.mostRecent().args[2]).toContain({
      kpiId: 'k',
      departmentId: 'd1',
      quarter: 1,
      months: [90, 100, 110],
    });
    expect(store.hasMonthDrafts()).toBeFalse();
  });

  it('fills only the months that were not typed', () => {
    const { store, commit } = render(draftPlan(noMonths));
    commit(month(0, 90));
    store.fillEmptyMonths(store.kpis()[0], 1);

    const sent = api.saveMonths.calls.mostRecent().args[2];
    const months = sent.find((r) => r.departmentId === 'd1')!.months;
    expect(months[0]).toBe(90);
    expect(months.reduce<number>((s, v) => s + (v ?? 0), 0)).toBe(300);
  });

  it('leaves typed months that do not add up as they are when filling', () => {
    const { store, commit } = render(draftPlan(Array.from({ length: 12 }, () => 100)));
    commit(month(0, 120));

    expect(store.fillEmptyMonths()).toBe(0);
    expect(store.monthDraft(store.kpis()[0], 'd1', 0)).toEqual([120, 100, 100]);
  });

  it('keeps cleared months of a version waiting for new numbers', () => {
    const { store, page, fixture, commit } = render(plan(Array.from({ length: 12 }, () => 100)), 3);
    store.openPlanVersion(detail('DRAFT', val(100, 100)));
    commit(month(0, null, 3), month(1, null, 3), month(2, null, 3));
    fixture.detectChanges();

    expect(api.saveVersionCells).not.toHaveBeenCalled();
    expect(store.hasMonthDrafts()).toBeTrue();
    expect(page.textContent).not.toContain('Xoá tháng');
  });

  it('drops the typed months of a KPI taken out of the plan', () => {
    const { store, commit } = render(draftPlan(noMonths));
    commit(month(0, 90));
    store.setPlan({ ...draftPlan(noMonths), kpis: [] });

    expect(store.hasMonthDrafts()).toBeFalse();
  });

  it('keeps the typed months of a quarter whose number did not change', () => {
    const { store, commit } = render(draftPlan(noMonths));
    api.saveQuarters.and.returnValue(of(draftPlan(noMonths)));
    commit(month(0, 90));
    const [q1, q2, q3, q4] = store.quartersOf(store.kpis()[0], 'd1').map((v) => v.value);
    store.saveQuarters([
      {
        kpiId: 'k',
        departmentId: 'd1',
        quarters: [q1, q2, q3! - 50, q4! + 50],
        sources: [null, null, null, null],
      },
    ]);

    expect(store.hasMonthDrafts()).toBeTrue();
  });

  it('keeps the number of a locked month and saves the others', () => {
    const start = draftPlan();
    start.periods = [
      {
        id: 'm1',
        code: '2027-01',
        type: 'MONTH',
        index: 1,
        startDate: '2027-01-01',
        endDate: '2027-01-31',
        status: 'LOCKED',
        state: 'ENDED',
        locked: true,
      },
    ];
    const { cell, commit } = render(start);
    expect(cell('k|d1', 'plan-0-0')).toEqual(
      jasmine.objectContaining({ edit: false, locked: true, title: 'Tháng đã khoá (chỉ xem)' }),
    );

    commit(month(1, 80), month(2, 120));

    expect(api.saveMonths).toHaveBeenCalledOnceWith('b', 2027, [
      { kpiId: 'k', departmentId: 'd1', quarter: 1, months: [null, 80, 120] },
    ]);
  });

  it('clears the months of the open KPI and says how many', () => {
    const { fixture, page } = render(draftPlan());
    const notices: GridNotice[] = [];
    fixture.componentInstance.notify.subscribe((n) => notices.push(n));
    fixture.componentInstance.expandAll();
    fixture.detectChanges();
    expect(page.querySelector('app-plan-period-chart')?.textContent).toContain('Mở thẻ theo tháng');

    [...page.querySelectorAll('button')]
      .find((b) => b.textContent?.includes('Xoá tháng (24)'))!
      .click();

    const rows = api.saveMonths.calls.mostRecent().args[2];
    expect(rows.length).toBe(8);
    expect(rows.every((r) => r.months.every((v) => v === null))).toBeTrue();
    expect(notices).toEqual([{ kind: 'ok', text: 'Đã xoá số của 24 tháng, giữ nguyên số quý.' }]);
  });

  it('shows equal months for a published year that was never split by month', () => {
    const { cell } = render(plan(noMonths));

    expect(cell('k|d1', 'plan-0-0')).toEqual(
      jasmine.objectContaining({ text: '100', edit: false }),
    );
    expect(cell('k|d1', 'left').text).toBe('0');
  });
});
