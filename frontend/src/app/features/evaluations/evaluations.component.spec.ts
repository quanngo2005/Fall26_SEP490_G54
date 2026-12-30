import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { environment } from '../../../environments/environment';
import { DepartmentEvaluationDashboard, RankingBoardOverview } from '../../core/evaluation.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { overviewFixture } from '../performance-dashboard/performance-fixtures.spec';
import { EvaluationsComponent } from './evaluations.component';

@Component({ selector: 'app-header', standalone: true, template: '' })
class StubHeaderComponent {}

@Component({ selector: 'app-sidebar', standalone: true, template: '' })
class StubSidebarComponent {}

const MOCK_DASHBOARD: DepartmentEvaluationDashboard = {
  department: {
    id: 'dept-1',
    code: 'KHCN',
    name: 'Phòng Khách hàng Cá nhân',
    managerName: 'Trần Quốc Bảo',
  },
  period: {
    id: 'period-11',
    code: '2026-M11',
    name: 'Tháng 11/2026',
    startDate: '2026-11-01',
    endDate: '2026-11-30',
    periodType: 'MONTH',
    status: 'OPEN',
    isActive: true,
  },
  comparePeriod: {
    id: 'period-10',
    code: '2026-M10',
    name: 'Tháng 10/2026',
    startDate: '2026-10-01',
    endDate: '2026-10-31',
    periodType: 'MONTH',
    status: 'LOCKED',
    isActive: false,
  },
  availablePeriods: [
    {
      id: 'period-11',
      code: '2026-M11',
      name: 'Tháng 11/2026',
      startDate: '2026-11-01',
      endDate: '2026-11-30',
      periodType: 'MONTH',
      status: 'OPEN',
      isActive: true,
    },
    {
      id: 'period-10',
      code: '2026-M10',
      name: 'Tháng 10/2026',
      startDate: '2026-10-01',
      endDate: '2026-10-31',
      periodType: 'MONTH',
      status: 'LOCKED',
      isActive: false,
    },
  ],
  compareOptions: [
    {
      id: 'period-10',
      code: '2026-M10',
      name: 'Tháng 10/2026',
      startDate: '2026-10-01',
      endDate: '2026-10-31',
      periodType: 'MONTH',
      status: 'LOCKED',
      isActive: false,
    },
  ],
  performance: {
    average: 90.3,
    previousAverage: 89.3,
    changeFromPrevious: 1.0,
    evaluatedEmployeeCount: 4,
    totalEmployeeCount: 6,
    unscoredEmployeeCount: 2,
    pipCount: 1,
    appealCount: 1,
    kpiGroups: [
      {
        name: 'Kinh doanh',
        displayOrder: 1,
        weightPercent: 70,
        averageScore: 92.4,
        kpis: [
          {
            kpiDefinitionId: 'kpi-1',
            code: 'KPI-01',
            name: 'Huy động tiền gửi tiết kiệm',
            unit: 'VNĐ',
            direction: 'HIGHER_BETTER',
            targetValue: 15000000000,
            actualValue: 11400000000,
            previousActualValue: 12600000000,
            achievementPercent: 76,
            previousAchievementPercent: 84,
            changeFromPreviousPercent: -8,
            weight: 35,
            score: 26.6,
            previousScore: 29.4,
          },
          {
            kpiDefinitionId: 'kpi-2',
            code: 'KPI-02',
            name: 'Doanh số giải ngân cho vay',
            unit: 'VNĐ',
            direction: 'HIGHER_BETTER',
            targetValue: 20000000000,
            actualValue: 21200000000,
            previousActualValue: 20200000000,
            achievementPercent: 106,
            previousAchievementPercent: 101,
            changeFromPreviousPercent: 5,
            weight: 35,
            score: 37.1,
            previousScore: 35.4,
          },
        ],
      },
    ],
    trend: [
      { periodId: 'period-10', periodCode: '10', periodName: 'Tháng 10/2026', average: 89.3 },
      { periodId: 'period-11', periodCode: '11', periodName: 'Tháng 11/2026', average: 90.3 },
    ],
    yearlyTrend: {
      currentYear: 2026,
      previousYear: 2025,
      months: [
        { month: 10, currentYearAverage: 89.3, previousYearAverage: 84.1 },
        { month: 11, currentYearAverage: 90.3, previousYearAverage: 85.4 },
      ],
    },
  },
  operations: {
    onTimeCompletedCount: 142,
    overdueCount: 6,
    inProgressCount: 18,
    onTimeRatePercent: 95.9,
    loadPerStaff: 3.0,
  },
  tierDistribution: {
    tierACapPercent: 20,
    tiers: [
      { tierCode: 'A1', rankOrder: 1, minScore: 95, maxScore: null, count: 1, percent: 25 },
      { tierCode: 'A2', rankOrder: 2, minScore: 90, maxScore: 95, count: 1, percent: 25 },
      { tierCode: 'A3', rankOrder: 3, minScore: 85, maxScore: 90, count: 0, percent: 0 },
      { tierCode: 'B', rankOrder: 4, minScore: 70, maxScore: 85, count: 1, percent: 25 },
      { tierCode: 'C', rankOrder: 5, minScore: 0, maxScore: 70, count: 1, percent: 25 },
    ],
    actionAlerts: [],
  },
  profileGroups: [
    { name: 'Kinh doanh', displayOrder: 1, weightPercent: 70 },
    { name: 'Dịch vụ', displayOrder: 2, weightPercent: 20 },
    { name: 'Tuân thủ', displayOrder: 3, weightPercent: 10 },
  ],
  staffRows: [
    {
      employeeId: 'emp-4',
      employeeCode: 'NV004',
      fullName: 'Lê Minh Châu',
      jobPositionId: 'pos-1',
      jobPositionTitle: 'CV Kinh doanh',
      groupScores: [
        {
          groupName: 'Kinh doanh',
          displayOrder: 1,
          weightPercent: 70,
          score: 100,
          previousScore: 92.5,
        },
        {
          groupName: 'Dịch vụ',
          displayOrder: 2,
          weightPercent: 20,
          score: 91,
          previousScore: 91.0,
        },
        {
          groupName: 'Tuân thủ',
          displayOrder: 3,
          weightPercent: 10,
          score: 100,
          previousScore: 95.0,
        },
      ],
      totalScore: 98.2,
      previousTotalScore: 92.7,
      scoreDelta: 5.5,
      tierCode: 'A1',
      onTimeSlaPercent: 98.6,
      status: 'FINAL',
      evaluationStatus: 'APPROVED',
      canOpenForm: true,
    },
    {
      employeeId: 'emp-7',
      employeeCode: 'NV007',
      fullName: 'Ngô Thanh Mai',
      jobPositionId: 'pos-1',
      jobPositionTitle: 'CV Kinh doanh',
      groupScores: [
        {
          groupName: 'Kinh doanh',
          displayOrder: 1,
          weightPercent: 70,
          score: 65.7,
          previousScore: 72.0,
        },
        {
          groupName: 'Dịch vụ',
          displayOrder: 2,
          weightPercent: 20,
          score: 78,
          previousScore: 75.0,
        },
        {
          groupName: 'Tuân thủ',
          displayOrder: 3,
          weightPercent: 10,
          score: 69,
          previousScore: 70.0,
        },
      ],
      totalScore: 68.5,
      previousTotalScore: 75.0,
      scoreDelta: -6.5,
      tierCode: 'C',
      onTimeSlaPercent: 81.0,
      status: 'PIP',
      evaluationStatus: 'CALCULATED',
      canOpenForm: true,
    },
  ],
  generatedAt: '2026-11-16T08:00:00Z',
  focusKpis: [{ id: 'kpi-2', code: 'KPI-02', name: 'Doanh số giải ngân cho vay', unit: 'VNĐ' }],
};

const MOCK_RANKING_BOARD: RankingBoardOverview = {
  departmentId: 'dept-1',
  departmentName: 'Phòng Khách hàng Cá nhân',
  periodId: 'period-11',
  periodCode: '2026-M11',
  periodName: 'Tháng 11/2026',
  comparePeriodId: 'period-10',
  comparePeriodCode: '2026-M10',
  rankingLockDay: 5,
  rankingLockDate: '2026-12-05',
  isLocked: false,
  canSendToDirector: false,
  isSentToDirector: false,
  sendBlockers: [],
  tiers: [],
  generatedAt: '2026-11-16T08:00:00Z',
  staffRows: [
    {
      rank: 1,
      employeeId: 'emp-4',
      employeeCode: 'NV004',
      fullName: 'Lê Minh Châu',
      onTimeSla: { value: 98.6, previousValue: 95, change: 3.6 },
      onTimeCompletedCount: 20,
      completedWithDeadlineCount: 20,
      achievedCriteria: 2,
      totalCriteria: 2,
      criteria: [
        {
          kpiName: 'Doanh số giải ngân cho vay',
          actualValue: 12000000000,
          targetValue: 10000000000,
          unit: 'VNĐ',
          isAchieved: true,
          isIncentiveEligible: true,
        },
      ],
      riskEventCount: { value: 0, previousValue: 0, change: 0 },
      riskEvents: [],
      riskPenalty: { value: 0, previousValue: 0, change: 0 },
      quantitativeScore: { value: 98.2, previousValue: 92.7, change: 5.5 },
      systemTier: 'A1',
      finalTier: 'A1',
      adjustmentReason: null,
      evaluationStatus: 'FINAL',
      focusKpisMet: 1,
      focusKpisTotal: 1,
      incentiveKpiCount: 1,
      focusKpiDetails: [
        {
          kpiName: 'Doanh số giải ngân cho vay',
          actualValue: 12000000000,
          targetValue: 10000000000,
          unit: 'VNĐ',
          isAchieved: true,
        },
      ],
    },
    {
      rank: 2,
      employeeId: 'emp-7',
      employeeCode: 'NV007',
      fullName: 'Ngô Thanh Mai',
      onTimeSla: { value: 81, previousValue: 88, change: -7 },
      onTimeCompletedCount: 10,
      completedWithDeadlineCount: 12,
      achievedCriteria: 0,
      totalCriteria: 2,
      criteria: [
        {
          kpiName: 'Doanh số giải ngân cho vay',
          actualValue: 9200000000,
          targetValue: 10000000000,
          unit: 'VNĐ',
          isAchieved: false,
          isIncentiveEligible: false,
        },
      ],
      riskEventCount: { value: 1, previousValue: 0, change: 1 },
      riskEvents: [{ code: 'RR-01', description: 'Chậm hồ sơ', severity: 'HIGH' }],
      riskPenalty: { value: 1.5, previousValue: 0, change: 1.5 },
      quantitativeScore: { value: 68.5, previousValue: 75, change: -6.5 },
      systemTier: 'C',
      finalTier: 'C',
      adjustmentReason: null,
      evaluationStatus: 'CALCULATED',
      focusKpisMet: 0,
      focusKpisTotal: 1,
      incentiveKpiCount: 0,
    },
  ],
};

const MOCK_CAMPAIGNS = {
  metrics: {
    totalCampaigns: 1,
    runningCampaigns: 1,
    plannedCampaigns: 0,
    completedCampaigns: 0,
    totalTasksGenerated: 10,
    totalCompletedTasks: 8,
    slowCampaignCount: 0,
  },
  canCreate: true,
  canReview: true,
  campaigns: {
    items: [
      {
        id: 'camp-1',
        code: 'CD-01',
        name: 'Chiến dịch Tín dụng Q4',
        startDate: '2026-11-01',
        endDate: '2026-12-31',
        status: 'RUNNING',
        generatedWorksCount: 10,
        completedWorksCount: 8,
        progressPercent: 80,
        timeElapsedPercent: 50,
        paceGap: 30,
        kpiName: 'Doanh số giải ngân cho vay',
        targetUnit: 'VNĐ',
        customerTotal: 60,
        customerHandled: 50,
        customerClosed: 25,
        targetValue: 10000000000,
        actualValue: 8000000000,
      },
    ],
    totalCount: 1,
    page: 1,
    pageSize: 100,
  },
};

describe('EvaluationsComponent', () => {
  let component: EvaluationsComponent;
  let fixture: ComponentFixture<EvaluationsComponent>;
  let httpMock: HttpTestingController;
  let i18n: I18nService;
  let router: Router;

  const flushInitialRequests = (failCampaigns = false) => {
    httpMock
      .expectOne(`${environment.apiUrl}/evaluations/department-dashboard`)
      .flush({ success: true, data: MOCK_DASHBOARD });
    const campReq = httpMock.expectOne(`${environment.apiUrl}/campaigns?page=1&pageSize=100`);
    if (failCampaigns) {
      campReq.flush({ message: 'Forbidden' }, { status: 403, statusText: 'Forbidden' });
    } else {
      campReq.flush({ success: true, data: MOCK_CAMPAIGNS });
    }
    httpMock
      .expectOne(
        `${environment.apiUrl}/evaluations/ranking-board?periodId=period-11&departmentId=dept-1&comparePeriodId=period-10`,
      )
      .flush({ success: true, data: MOCK_RANKING_BOARD });
    httpMock
      .expectOne(
        `${environment.apiUrl}/departments/dept-1/overview?periodId=period-11&compare=PREVIOUS`,
      )
      .flush({ success: true, data: overviewFixture() });
    fixture.detectChanges();
  };

  beforeEach(async () => {
    localStorage.clear();
    sessionStorage.clear();
    await TestBed.configureTestingModule({
      imports: [EvaluationsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    })
      .overrideComponent(EvaluationsComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [StubHeaderComponent, StubSidebarComponent] },
      })
      .compileComponents();

    fixture = TestBed.createComponent(EvaluationsComponent);
    component = fixture.componentInstance;
    httpMock = TestBed.inject(HttpTestingController);
    i18n = TestBed.inject(I18nService);
    router = TestBed.inject(Router);
    i18n.setLanguage('vi');
    fixture.detectChanges();
    flushInitialRequests();
  });

  afterEach(() => {
    httpMock.verify();
    localStorage.clear();
    sessionStorage.clear();
  });

  function text(): string {
    return (fixture.nativeElement as HTMLElement).textContent ?? '';
  }

  it('renders the 3-zone 2-column redesigned department performance dashboard with live enriched data', () => {
    const root = fixture.nativeElement as HTMLElement;
    const cards = root.querySelectorAll('app-perf-metric-card');
    expect(cards.length).toBe(4);
    expect(cards[0].textContent).toContain('63,70');
    expect(cards[1].textContent).toContain('1 / 2');
    expect(cards[2].textContent).toContain('50,0%');
    expect(cards[3].textContent).toContain('90,3');

    expect(root.querySelector('app-perf-kpi-group-table')).not.toBeNull();
    expect(root.querySelector('app-perf-branch-line-chart')).not.toBeNull();
    expect(root.querySelector('app-perf-focus-kpi-card')).not.toBeNull();
    expect(root.querySelector('app-perf-campaign-pace')).not.toBeNull();
    expect(root.querySelector('app-perf-campaign-funnel')).not.toBeNull();
    expect(root.querySelector('app-perf-staff-table')).not.toBeNull();
    expect(root.querySelector('app-perf-conversion-donut')).not.toBeNull();
    expect(root.querySelector('app-perf-tier-donut')).not.toBeNull();

    // Risk strip populated from rankingBoard
    expect(text()).toContain('NV007');
    expect(text()).toContain('1 sự kiện');
    expect(text()).toContain('Doanh số giải ngân cho vay');
  });

  it('opens the KPI drilldown drawer on KPI row click and closes it cleanly', () => {
    const targetKpi = component.perfKpiGroups()[0].kpis[1];
    component.openKpiDrawer(targetKpi);
    fixture.detectChanges();

    const drawer = fixture.nativeElement.querySelector('aside.kd-drawer') as HTMLElement;
    expect(drawer).not.toBeNull();
    expect(drawer.textContent).toContain('Doanh số giải ngân cho vay');
    expect(drawer.textContent).toContain('Lê Minh Châu');
    expect(drawer.textContent).toContain('Ngô Thanh Mai');

    drawer.querySelector<HTMLButtonElement>('.kd-close')!.click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('aside.kd-drawer')).toBeNull();
  });

  it('reloads dashboard and enrichment when compare mode changes', () => {
    component.onCompareModeChanged('PREVIOUS');
    httpMock
      .expectOne(
        `${environment.apiUrl}/evaluations/department-dashboard?periodId=period-11&comparePeriodId=period-10`,
      )
      .flush({ success: true, data: MOCK_DASHBOARD });
    httpMock
      .expectOne(
        `${environment.apiUrl}/evaluations/ranking-board?periodId=period-11&departmentId=dept-1&comparePeriodId=period-10`,
      )
      .flush({ success: true, data: MOCK_RANKING_BOARD });
    httpMock
      .expectOne(
        `${environment.apiUrl}/departments/dept-1/overview?periodId=period-11&compare=PREVIOUS`,
      )
      .flush({ success: true, data: overviewFixture() });
    expect(component.selectedComparePeriodId()).toBe('period-10');
  });

  it('exports the spreadsheet and handles export errors cleanly', () => {
    const save = spyOn(URL, 'createObjectURL').and.returnValue('blob:x');
    spyOn(URL, 'revokeObjectURL');
    spyOn(HTMLAnchorElement.prototype, 'click');

    component.exportExcel();
    expect(component.exporting()).toBeTrue();
    const req = httpMock.expectOne(
      `${environment.apiUrl}/evaluations/department-dashboard/export?periodId=period-11&comparePeriodId=period-10`,
    );
    expect(req.request.responseType).toBe('blob');
    req.flush(new Blob(['x']));
    expect(save).toHaveBeenCalled();
    expect(component.exporting()).toBeFalse();

    component.exportExcel();
    httpMock
      .expectOne(
        `${environment.apiUrl}/evaluations/department-dashboard/export?periodId=period-11&comparePeriodId=period-10`,
      )
      .flush(new Blob(['x']), { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(component.exportFailed()).toBeTrue();
    expect(fixture.nativeElement.querySelector('[role="alert"]')).not.toBeNull();
  });

  it('navigates to staff evaluation form when selecting a staff row', () => {
    const navSpy = spyOn(router, 'navigate').and.resolveTo(true);
    component.onStaffRowSelected(component.perfStaffRows()[0]);
    expect(navSpy).toHaveBeenCalledWith(['/evaluations/form']);
  });

  it('switches department in branch mode and reloads branch-dashboard', () => {
    fixture.componentRef.setInput('isBranchMode', true);
    component.dashboard.set({
      ...MOCK_DASHBOARD,
      availableDepartments: [
        { id: 'dept-1', code: 'KHCN', name: 'Phòng Khách hàng Cá nhân' },
        { id: 'dept-2', code: 'KHDN', name: 'Phòng Khách hàng Doanh nghiệp' },
      ],
    });
    fixture.detectChanges();
    expect(component.departmentFilterOptions().length).toBe(2);

    component.onDepartmentSelected('dept-2');
    httpMock
      .expectOne(
        `${environment.apiUrl}/evaluations/branch-dashboard?periodId=period-11&comparePeriodId=period-10&departmentId=dept-2`,
      )
      .flush({
        success: true,
        data: {
          ...MOCK_DASHBOARD,
          department: {
            id: 'dept-2',
            code: 'KHDN',
            name: 'Phòng Khách hàng Doanh nghiệp',
            managerName: 'Nguyễn Văn B',
          },
        },
      });
    httpMock
      .expectOne(
        `${environment.apiUrl}/evaluations/ranking-board?periodId=period-11&departmentId=dept-2&comparePeriodId=period-10`,
      )
      .flush({ success: true, data: MOCK_RANKING_BOARD });
    httpMock
      .expectOne(
        `${environment.apiUrl}/departments/dept-2/overview?periodId=period-11&compare=PREVIOUS`,
      )
      .flush({ success: true, data: overviewFixture() });
    fixture.detectChanges();
    expect(component.departmentName()).toBe('Phòng Khách hàng Doanh nghiệp');
  });

  it('switches rendered labels live between Vietnamese and English without reloading', () => {
    expect(text()).toContain('Xếp hạng phòng');
    expect(text()).toContain('Xuất bảng tính');
    expect(text()).toContain('KPI trọng tâm trong kỳ');

    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(text()).toContain('Department ranking');
    expect(text()).toContain('Export spreadsheet');
    expect(text()).toContain('Focus targets in period');
  });
});
