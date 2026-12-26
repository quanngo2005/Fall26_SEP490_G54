import { BrowserPlatformLocation, PlatformLocation } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter, Router, withRouterConfig } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import {
  BranchApprovalOverview,
  DepartmentEvaluationDashboard,
} from '../../../core/evaluation.models';
import { EvaluationService } from '../../../core/evaluation.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { YearPlanSummary } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { UnitDashboard } from '../../../core/unit-dashboard.models';
import { UnitDashboardService } from '../../../core/unit-dashboard.service';
import { UnitAllocationComponent } from './blocks/unit-allocation.component';
import { UnitBlockStatusComponent } from './unit-block-status.component';
import { UnitComparisonComponent } from './blocks/unit-comparison.component';
import {
  branchDashboard,
  departmentDashboard,
  DISBURSEMENT,
  employeeLedger,
  UNIT,
  unitTrend,
} from './unit-dashboard-fixtures.spec';
import { UnitDashboardComponent } from './unit-dashboard.component';
import { UnitDrawerFormulaComponent } from './drawer/unit-drawer-formula.component';
import { UnitDrawerKpiComponent } from './drawer/unit-drawer-kpi.component';
import { UnitDrawerListComponent } from './drawer/unit-drawer-list.component';
import { UnitDrawerComponent } from './drawer/unit-drawer.component';
import { UnitKpiTableComponent } from './blocks/unit-kpi-table.component';
import { UnitMatrixComponent } from './blocks/unit-matrix.component';
import { UnitMilestonesComponent } from './blocks/unit-milestones.component';
import { UnitOverviewComponent } from './blocks/unit-overview.component';
import { UnitPriorityComponent } from './blocks/unit-priority.component';
import { UnitQueuesComponent } from './blocks/unit-queues.component';
import { UnitQueuesService } from './unit-queues.service';
import { UnitRankingComponent } from './blocks/unit-ranking.component';
import { UnitSourcesComponent } from './blocks/unit-sources.component';
import { UnitStatusSummaryComponent } from './blocks/unit-status-summary.component';
import { UnitSupportComponent } from './blocks/unit-support.component';
import { UnitTrendComponent } from './blocks/unit-trend.component';

describe('UnitDashboardComponent', () => {
  let fixture: ComponentFixture<UnitDashboardComponent>;
  let api: jasmine.SpyObj<UnitDashboardService>;
  let queues: jasmine.SpyObj<UnitQueuesService>;
  let evaluations: jasmine.SpyObj<EvaluationService>;
  let plans: jasmine.SpyObj<TargetPlanService>;
  let i18n: I18nService;
  const address = location.href;
  let previousLanguage: ReturnType<I18nService['currentLanguage']>;

  beforeEach(() => {
    api = jasmine.createSpyObj<UnitDashboardService>('UnitDashboardService', [
      'get',
      'trend',
      'export',
      'ledger',
    ]);
    api.get.and.returnValue(of(departmentDashboard));
    api.trend.and.returnValue(of(unitTrend));
    api.ledger.and.returnValue(of(employeeLedger));
    queues = jasmine.createSpyObj<UnitQueuesService>('UnitQueuesService', ['department', 'branch']);
    queues.department.and.returnValue(
      of({
        waiting: [
          { key: 'verifications', count: 6 },
          { key: 'appeals', count: 0 },
        ],
        watched: [{ key: 'overdue', count: 4 }],
      }),
    );
    queues.branch.and.returnValue(of({ waiting: [{ key: 'campaigns', count: 2 }], watched: [] }));
    evaluations = jasmine.createSpyObj<EvaluationService>('EvaluationService', [
      'departmentDashboard',
      'getBranchApprovals',
    ]);
    evaluations.departmentDashboard.and.returnValue(
      of({
        period: { code: '2026-11' },
        performance: {
          average: 93.63,
          evaluatedEmployeeCount: 1,
          totalEmployeeCount: 2,
          trend: [
            { periodId: 'p-11', periodCode: '2026-11', average: 93.63 },
            { periodId: 'period-12', periodCode: '2026-12', average: null },
          ],
        },
        tierDistribution: { tiers: [{ tierCode: 'A', count: 1 }] },
      } as unknown as DepartmentEvaluationDashboard),
    );
    evaluations.getBranchApprovals.and.callFake((periodId) =>
      of({
        period: { status: periodId === 'period-12' ? 'LOCKED' : 'OPEN' },
        autoLockAt: '2027-02-12T10:00:00Z',
        departments: [{ status: 'IN_REVIEW' }, { status: 'APPROVED' }],
      } as unknown as BranchApprovalOverview),
    );
    plans = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', ['list']);
    plans.list.and.returnValue(
      of([
        { year: 2027, status: 'ACTIVE', kpiCount: 21, versionCount: 0, versions: [] },
        { year: 2025, status: 'CLOSED', kpiCount: 9, versionCount: 0, versions: [] },
      ] as unknown as YearPlanSummary[]),
    );
    TestBed.configureTestingModule({
      imports: [UnitDashboardComponent],
      providers: [
        provideRouter(
          [{ path: '**', children: [] }],
          withRouterConfig({ onSameUrlNavigation: 'reload' }),
        ),
        // The page keeps its selections in the entries of the real browser history.
        { provide: PlatformLocation, useExisting: BrowserPlatformLocation },
        { provide: UnitDashboardService, useValue: api },
        { provide: UnitQueuesService, useValue: queues },
        { provide: EvaluationService, useValue: evaluations },
        { provide: TargetPlanService, useValue: plans },
      ],
    });
    i18n = TestBed.inject(I18nService);
    previousLanguage = i18n.currentLanguage();
    i18n.setLanguage('vi');
  });

  afterEach(() => {
    i18n.setLanguage(previousLanguage);
    fixture.destroy();
    history.replaceState(null, '', address);
  });

  async function open(data: UnitDashboard = departmentDashboard): Promise<void> {
    api.get.and.returnValue(of(data));
    const router = TestBed.inject(Router);
    router.initialNavigation();
    await router.navigateByUrl('/home');
    fixture = TestBed.createComponent(UnitDashboardComponent);
    await settle();
  }

  async function settle(): Promise<void> {
    // Going back in the history is reported in a later task.
    for (let round = 0; round < 2; round++) {
      fixture.detectChanges();
      await new Promise((resolve) => setTimeout(resolve, 20));
      await fixture.whenStable();
    }
    fixture.detectChanges();
  }

  function block(component: Type<unknown>): HTMLElement | null {
    return component === UnitDashboardComponent
      ? fixture.nativeElement
      : (fixture.debugElement.query(By.directive(component))?.nativeElement ?? null);
  }

  function text(component: Type<unknown>): string {
    return block(component)?.textContent?.replace(/\s+/g, ' ') ?? '';
  }

  async function click(component: Type<unknown>, label: string): Promise<HTMLElement> {
    const button = [
      ...(block(component)?.querySelectorAll<HTMLElement>('button, [role=option]') ?? []),
    ].find((item) => item.textContent?.includes(label));
    if (!button) throw new Error(`No button "${label}"`);
    button.focus();
    button.click();
    await settle();
    return button;
  }

  it('shows the department blocks with the figures of the API', async () => {
    await open();
    expect(api.get).toHaveBeenCalledOnceWith(null, null);
    expect(text(UnitDashboardComponent)).toContain('Dashboard phòng');
    expect(text(UnitDashboardComponent)).toContain('Chốt đến hết 15/01/2027 · 10/20 ngày làm việc');
    expect(text(UnitDashboardComponent)).toContain('Đánh giá dịch vụ mới đủ đến 14/01/2027');
    // The priority KPI leads; it is not the first one of the catalogue.
    expect(text(UnitOverviewComponent)).toContain('740 triệu / 5,04 tỷ');
    expect(text(UnitOverviewComponent)).toContain('4 công việc quá hạn');
    expect(text(UnitPriorityComponent)).toContain('Trọng tâm');
    expect(text(UnitSupportComponent)).toContain('Tạ Minh Tuấn');
    expect(text(UnitSupportComponent)).not.toContain('Đỗ Thị Lan');
    expect(block(UnitComparisonComponent)).toBeNull();
    expect(block(UnitMilestonesComponent)).toBeNull();
    expect(block(UnitDrawerComponent)?.querySelector('[role=dialog]')).toBeNull();
  });

  it('counts the waiting work apart from what is only followed, and links only what has items', async () => {
    await open();
    expect(text(UnitQueuesComponent)).toContain('Cần xử lý · 6');
    const links = [...(block(UnitQueuesComponent)?.querySelectorAll('a') ?? [])];
    expect(links.map((link) => link.getAttribute('href'))).toEqual([
      '/review-verify',
      '/my-work?view=monitor',
    ]);
    expect(text(UnitSourcesComponent)).toContain('88,9%');
  });

  it('shows the last scored month and names the month without a score', async () => {
    await open();
    expect(evaluations.departmentDashboard.calls.allArgs()).toEqual([['period-12'], ['p-11']]);
    expect(text(UnitRankingComponent)).toContain('93,63');
    expect(text(UnitRankingComponent)).toContain('Tháng 12/2026');
    expect(text(UnitRankingComponent)).not.toContain('Tháng 01/2027');
  });

  it('looks for the last scored month beyond the first trend and never shows a quarter', async () => {
    const [january, quarter, december] = departmentDashboard.availablePeriods;
    const month = (periodId: string, code: string) => ({
      ...december,
      periodId,
      code,
      startDate: `${code}-01`,
      isEnded: true,
    });
    const point = (periodId: string, periodCode: string, average: number | null) => ({
      periodId,
      periodCode,
      average,
    });
    const answers: Record<string, unknown[]> = {
      m12: [point('m11', '2026-11', null), point('m12', '2026-12', null)],
      m10: [point('m09', '2026-09', 81.5), point('m10', '2026-10', null)],
      m09: [point('m09', '2026-09', 81.5)],
    };
    evaluations.departmentDashboard.and.callFake((id) =>
      of({
        period: { code: '2026-09' },
        performance: { average: 81.5, trend: answers[id!] },
        tierDistribution: { tiers: [] },
      } as unknown as DepartmentEvaluationDashboard),
    );

    await open({
      ...departmentDashboard,
      availablePeriods: [
        january,
        { ...quarter, periodId: 'q4', code: '2026-Q4', isEnded: true },
        month('m09', '2026-09'),
        month('m10', '2026-10'),
        month('m11', '2026-11'),
        month('m12', '2026-12'),
      ],
    });

    expect(evaluations.departmentDashboard.calls.allArgs()).toEqual([['m12'], ['m10'], ['m09']]);
    expect(text(UnitRankingComponent)).toContain('Tháng 09/2026');
    expect(text(UnitRankingComponent)).toContain('81,5');
  });

  it('compares the units, their sources and the milestones for a branch manager', async () => {
    await open(branchDashboard);
    expect(text(UnitDashboardComponent)).toContain('Dashboard chi nhánh');
    expect(text(UnitComparisonComponent)).toContain('PGD Cổ Linh');
    expect(text(UnitComparisonComponent)).toContain('Toàn chi nhánh');
    expect(text(UnitSourcesComponent)).toContain('14/01/2027');
    expect(evaluations.getBranchApprovals.calls.allArgs()).toEqual([['period-12'], ['period-01']]);
    expect(text(UnitMilestonesComponent)).toContain('Đã khóa');
    expect(text(UnitMilestonesComponent)).toContain('1 phòng chờ duyệt xếp hạng');
    expect(text(UnitMilestonesComponent)).toContain('2027');
    expect(text(UnitMilestonesComponent)).not.toContain('2025');
    expect(block(UnitSupportComponent)).toBeNull();
    expect(block(UnitRankingComponent)).toBeNull();
  });

  it('shows the proven day of a unit whose sources go past the required day', async () => {
    const [core, rating] = branchDashboard.sources;
    await open({
      ...branchDashboard,
      sources: [{ ...core, completeThrough: '2027-01-16', lateUnits: [] }, rating],
    });
    const cells = block(UnitSourcesComponent)?.querySelectorAll('tbody tr:first-child td');
    expect(cells?.[0].textContent?.trim()).toBe('16/01/2027');
    expect(cells?.[1].textContent).toContain('14/01/2027');
  });

  it('shows what is not allocated and the months without data in the trend', async () => {
    await open();
    expect(text(UnitAllocationComponent)).toContain('1,04 tỷ');
    expect(text(UnitTrendComponent)).toContain('14,7%');
    expect(text(UnitTrendComponent)).toContain('Chưa có dữ liệu');
  });

  it('filters the KPI table from the risk card and from the status summary', async () => {
    await open();
    await click(UnitKpiTableComponent, 'Hiện tất cả');
    expect(block(UnitKpiTableComponent)?.querySelectorAll('tbody tr').length).toBe(2);
    await click(UnitOverviewComponent, 'KPI có nguy cơ');
    expect(block(UnitKpiTableComponent)?.querySelectorAll('tbody tr').length).toBe(1);
    await click(UnitStatusSummaryComponent, 'Đúng tiến độ');
    expect(text(UnitKpiTableComponent)).toContain('Điểm hài lòng bình quân');
    expect(text(UnitKpiTableComponent)).toContain('≥ 4,6 điểm/5');
    expect(text(UnitKpiTableComponent)).not.toContain('Giải ngân trực tiếp');
  });

  it('keeps only the people at risk in the matrix when the support card is chosen', async () => {
    await open();
    expect(text(UnitMatrixComponent)).toContain('Đỗ Thị Lan');
    await click(UnitOverviewComponent, 'Cán bộ cần hỗ trợ');
    expect(text(UnitMatrixComponent)).not.toContain('Đỗ Thị Lan');
  });

  it('lists everyone on the chosen KPI, the weakest first', async () => {
    await open();
    await click(UnitSupportComponent, 'Theo KPI đang chọn');
    const names = [...(block(UnitSupportComponent)?.querySelectorAll('li button') ?? [])];
    expect(names.map((name) => name.textContent?.trim())).toEqual(['Tạ Minh Tuấn', 'Đỗ Thị Lan']);
  });

  it('drills from a person to a KPI and its transactions, and goes back one step at a time', async () => {
    await open();
    const opener = await click(UnitSupportComponent, 'Tạ Minh Tuấn');
    expect(block(UnitDrawerListComponent)).not.toBeNull();
    expect(document.activeElement?.classList).toContain('drawer-close');

    await click(UnitDrawerListComponent, 'Giải ngân trực tiếp');
    expect(api.ledger).toHaveBeenCalledOnceWith('person-1', 'period-01', DISBURSEMENT, 10);
    // The recorded value keeps every digit.
    expect(text(UnitDrawerKpiComponent)).toContain('36.500.000 VND');
    expect(text(UnitDrawerKpiComponent)).toContain('Hiện 1 giao dịch gần nhất trên 5');
    expect(text(UnitDrawerComponent)).toContain('Xem đối soát');

    await click(UnitDrawerComponent, 'Quay lại');
    expect(block(UnitDrawerKpiComponent)).toBeNull();
    expect(block(UnitDrawerListComponent)).not.toBeNull();

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', cancelable: true }));
    await settle();
    expect(block(UnitDrawerListComponent)).toBeNull();
    expect(document.activeElement).toBe(opener);
  });

  it('shows the forecast, the pending results and the part no person holds for a unit KPI', async () => {
    await open();
    await click(UnitPriorityComponent, 'Giải ngân trực tiếp');
    const drawer = text(UnitDrawerKpiComponent);
    expect(drawer).toContain('1,48 tỷ');
    expect(drawer).toContain('2 kết quả');
    expect(drawer).toContain('40 triệu');
    expect(drawer).toContain('Đỗ Thị Lan');
    expect(api.ledger).not.toHaveBeenCalled();
  });

  it('loads a unit below for the branch manager and keeps the period of the page', async () => {
    await open(branchDashboard);
    api.get.and.returnValue(of(departmentDashboard));
    await click(UnitComparisonComponent, 'PGD Cổ Linh');
    expect(api.get).toHaveBeenCalledWith(UNIT, '2027-Q1');
    expect(text(UnitDrawerListComponent)).toContain('Tạ Minh Tuấn');
  });

  it('explains the business rate with counted and excluded KPIs', async () => {
    await open();
    await click(UnitTrendComponent, 'Cách tính');
    expect(text(UnitDrawerFormulaComponent)).toContain('KPI được tính · 1');
    expect(text(UnitDrawerFormulaComponent)).toContain('Không tính: KPI chất lượng, tỷ lệ, số dư');
    // Chart and formula drawer ask for the same unit+period: one HTTP call serves both.
    expect(api.trend).toHaveBeenCalledOnceWith(UNIT, departmentDashboard.period.code);
  });

  it('loads the trend again only when its unit or period key changes', async () => {
    const quarterPeriod = departmentDashboard.availablePeriods[1];
    await open();
    expect(api.trend).toHaveBeenCalledTimes(1);
    expect(api.trend).toHaveBeenCalledWith(UNIT, departmentDashboard.period.code);

    api.get.and.callFake((_, period) =>
      of({
        ...departmentDashboard,
        period: period === quarterPeriod.code ? quarterPeriod : departmentDashboard.period,
      }),
    );
    await choosePeriod('Quý 1/2027');
    expect(api.trend).toHaveBeenCalledTimes(2);
    expect(api.trend).toHaveBeenCalledWith(UNIT, quarterPeriod.code);
  });

  it('reloads the trend on return to a period already seen, since the dashboard reloaded', async () => {
    const december = departmentDashboard.availablePeriods[2];
    await open();
    expect(api.trend).toHaveBeenCalledTimes(1);

    api.get.and.callFake((_, period) =>
      of({
        ...departmentDashboard,
        period: period === december.code ? december : departmentDashboard.period,
      }),
    );
    await choosePeriod('Tháng 12/2026');
    expect(api.trend).toHaveBeenCalledTimes(2);

    await choosePeriod('Tháng 01/2027');
    expect(api.trend).toHaveBeenCalledTimes(3);
  });

  it('does not cache a trend error, and reuses the cached success for the formula drawer', async () => {
    const failure = throwError(() => new HttpErrorResponse({ status: 500 }));
    api.trend.and.returnValue(failure);
    await open();
    expect(block(UnitTrendComponent)?.querySelector('[role=alert]')).not.toBeNull();
    expect(api.trend).toHaveBeenCalledTimes(1);

    api.trend.and.returnValue(of(unitTrend));
    await click(UnitTrendComponent, 'Thử lại');
    expect(text(UnitTrendComponent)).toContain('14,7%');
    expect(api.trend).toHaveBeenCalledTimes(2);

    await click(UnitTrendComponent, 'Cách tính');
    expect(text(UnitDrawerFormulaComponent)).toContain('KPI được tính · 1');
    expect(api.trend).toHaveBeenCalledTimes(2);
  });

  it('restores the drawer and the chosen KPI from the history entry', async () => {
    await open();
    await click(UnitMatrixComponent, 'Tạ Minh Tuấn');
    fixture.destroy();
    fixture = TestBed.createComponent(UnitDashboardComponent);
    await settle();
    expect(text(UnitDrawerListComponent)).toContain('Giải ngân trực tiếp');
  });

  it('drops the answer of the period that was left', async () => {
    await open();
    const slow = new Subject<UnitDashboard>();
    const december = departmentDashboard.availablePeriods[2];
    api.get.and.callFake((_, period) =>
      period === '2027-Q1' ? slow : of({ ...departmentDashboard, period: december }),
    );
    await choosePeriod('Quý 1/2027');
    expect(block(UnitBlockStatusComponent)?.querySelector('[aria-busy=true]')).not.toBeNull();
    await choosePeriod('Tháng 12/2026');
    slow.next({ ...departmentDashboard, unit: { ...departmentDashboard.unit, name: 'Kỳ cũ' } });
    await settle();
    expect(text(UnitDashboardComponent)).not.toContain('Kỳ cũ');
    expect(text(UnitDashboardComponent)).toContain('Đã chốt kỳ');
  });

  async function choosePeriod(label: string): Promise<void> {
    const select = fixture.nativeElement.querySelector('.titlebar app-ui-select') as HTMLElement;
    select.querySelector<HTMLElement>('button')?.click();
    await settle();
    const option = [...document.querySelectorAll<HTMLElement>('[role=option]')].find((item) =>
      item.textContent?.includes(label),
    );
    option?.click();
    await settle();
  }

  it('retries the page and a single block after an error', async () => {
    const failure = throwError(() => new HttpErrorResponse({ status: 500 }));
    await open();
    api.trend.and.returnValue(failure);
    api.get.and.returnValue(failure);
    await TestBed.inject(Router).navigateByUrl('/home');
    fixture = TestBed.createComponent(UnitDashboardComponent);
    await settle();
    expect(block(UnitOverviewComponent)).toBeNull();
    api.get.and.returnValue(of(departmentDashboard));
    await click(UnitDashboardComponent, 'Thử lại');
    expect(block(UnitOverviewComponent)).not.toBeNull();
    expect(block(UnitTrendComponent)?.querySelector('[role=alert]')).not.toBeNull();
    api.trend.and.returnValue(of(unitTrend));
    await click(UnitTrendComponent, 'Thử lại');
    expect(text(UnitTrendComponent)).toContain('14,7%');
  });

  it('exports the viewed period and reports a failed export', async () => {
    await open();
    api.export.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    await click(UnitDashboardComponent, 'Xuất báo cáo');
    expect(api.export).toHaveBeenCalledOnceWith(UNIT, '2027-01');
    expect(fixture.nativeElement.querySelector('.failed[role=alert]')).not.toBeNull();
  });

  it('claims no late source and no risk before the period starts', async () => {
    await open({
      ...branchDashboard,
      closedThrough: null,
      sources: branchDashboard.sources.map((source) => ({ ...source, lateUnits: [] })),
      children: branchDashboard.children.map((child) => ({ ...child, evaluatedKpiCount: 0 })),
    });
    expect(text(UnitComparisonComponent)).toContain('Chưa đủ dữ liệu đánh giá');
    expect(text(UnitSourcesComponent)).toContain('14/01/2027');
    expect(text(UnitSourcesComponent)).not.toContain('trễ');
  });

  it('changes language without reloading', async () => {
    await open();
    i18n.setLanguage('en');
    await settle();
    expect(text(UnitDashboardComponent)).toContain('Department dashboard');
    expect(text(UnitOverviewComponent)).toContain('740 million / 5,04 billion');
    expect(api.get).toHaveBeenCalledTimes(1);
  });
});
