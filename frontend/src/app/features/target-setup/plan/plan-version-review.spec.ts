import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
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
import { GridColumn, GridRow } from './plan-grid.component';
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
    expect(changed.text).toContain('●');
    expect(changed.title).toContain('100');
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
    employees: [],
  };
  const button = (el: HTMLElement, label: string) =>
    (Array.from(el.querySelectorAll('button')) as HTMLButtonElement[]).find((b) =>
      b.textContent?.includes(label),
    )!;

  it('shows the impact, requires a reason and applies', () => {
    const store = setup();
    store.openPlanVersion(detail());
    api.versionImpact.and.returnValue(of(impact));
    const fixture = TestBed.createComponent(PlanVersionReviewComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('100 → 80');

    button(el, 'Áp dụng phiên bản').click();
    fixture.detectChanges();
    expect(api.applyVersion).not.toHaveBeenCalled();
    expect(el.textContent).toContain('Cần nhập lý do');

    const reason = el.querySelector('textarea') as HTMLTextAreaElement;
    reason.value = 'Thị trường';
    reason.dispatchEvent(new Event('input'));
    let applied = false;
    fixture.componentInstance.applied.subscribe(() => (applied = true));
    api.applyVersion.and.returnValue(of(detail('PENDING_DM')));
    button(el, 'Áp dụng phiên bản').click();
    expect(api.applyVersion).toHaveBeenCalledWith('v2', 'Thị trường');
    expect(applied).toBeTrue();
    expect(store.message()?.text).toContain('Chờ trưởng phòng');
  });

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
  type Grid = {
    columns: GridColumn[];
    cell: (r: GridRow, c: GridColumn) => { text: string; edit?: boolean; sub?: string };
    commit: (changes: { rowId: string; colKey: string; value: number | null }[]) => void;
  };

  it('shows prior-year month targets and actuals for the selected quarter and saves once months add up', () => {
    const draft = { ...plan(Array.from({ length: 12 }, () => null)), status: 'DRAFT' as const };
    const store = setup(draft);
    api.saveMonths.and.returnValue(of(draft));
    const fixture = TestBed.createComponent(PlanMonthComponent);
    fixture.detectChanges();
    const cmp = fixture.componentInstance as unknown as { kpiGrid(id: string): Grid };
    const grid = cmp.kpiGrid('k');
    expect(grid.columns.map((c) => c.key)).toEqual([
      'scope',
      'mt:2026:0',
      'mt:2026:1',
      'mt:2026:2',
      'at:2026:0',
      'at:2026:1',
      'at:2026:2',
      'q:0',
      'm:0:0',
      'm:0:1',
      'm:0:2',
      'total',
      'diff',
    ]);
    const colM0 = grid.columns.find((c) => c.key === 'm:0:0')!;
    const colM2 = grid.columns.find((c) => c.key === 'm:0:2')!;
    expect(grid.cell({ id: 'd1' }, colM0).edit).toBeTrue();

    // 2 of 3 months: kept on screen, not saved
    grid.commit([
      { rowId: 'd1', colKey: 'm:0:0', value: 90 },
      { rowId: 'd1', colKey: 'm:0:1', value: 100 },
    ]);
    expect(api.saveMonths).not.toHaveBeenCalled();
    expect(grid.cell({ id: 'd1' }, colM2).sub).toContain('110');

    grid.commit([{ rowId: 'd1', colKey: 'm:0:2', value: 110 }]);
    expect(api.saveMonths).toHaveBeenCalledWith('b', 2027, [
      { kpiId: 'k', departmentId: 'd1', quarter: 1, months: [90, 100, 110] },
    ]);
    expect(store.counts().monthRows).toBe(2);
  });
});
