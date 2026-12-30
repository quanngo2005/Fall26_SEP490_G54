import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { CampaignService } from '../../core/campaign.service';
import { DepartmentService } from '../../core/department.service';
import { EvaluationService } from '../../core/evaluation.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { NavigationService, ROLE_MENUS } from '../../shared/layout/navigation.service';
import { overviewFixture } from '../performance-dashboard/performance-fixtures.spec';
import { BranchPerformanceComponent } from './branch-performance.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

describe('BranchPerformanceComponent', () => {
  const departments = {
    list: jasmine.createSpy('list'),
    overview: jasmine.createSpy('overview'),
    exportOverview: jasmine.createSpy('exportOverview'),
  };
  const campaigns = { list: jasmine.createSpy('list') };
  const evaluations = { getPeriodFocusKpis: jasmine.createSpy('getPeriodFocusKpis') };
  const branch = { id: 'br-1', code: 'BR', name: 'Branch One', levelType: 'BRANCH' };
  const overview = overviewFixture({
    availablePeriods: [
      {
        id: 'p-cur',
        code: '2026-M10',
        name: 'Period Current',
        periodType: 'MONTH',
        startDate: '2026-10-01',
        endDate: '2026-10-31',
      },
      {
        id: 'p-prev',
        code: '2026-M09',
        name: 'Period Before',
        periodType: 'MONTH',
        startDate: '2026-09-01',
        endDate: '2026-09-30',
      },
    ],
    childUnits: [
      {
        id: 'dep-1',
        code: 'UNIT-A',
        name: 'Unit Alpha',
        levelType: 'DEPARTMENT',
        employeeCount: 3,
        evaluatedEmployeeCount: 2,
        average: 81.25,
        previousAverage: 82,
        changeFromPrevious: -0.75,
      },
    ],
    metrics: { ...overviewFixture().metrics, declinedChildUnitCount: 1 },
  });

  beforeEach(async () => {
    for (const spy of [
      ...Object.values(departments),
      campaigns.list,
      evaluations.getPeriodFocusKpis,
    ]) {
      spy.calls.reset();
    }
    departments.list.and.returnValue(
      of({ items: [branch], totalCount: 1, page: 1, pageSize: 100 }),
    );
    departments.overview.and.returnValue(of(overview));
    evaluations.getPeriodFocusKpis.and.returnValue(
      of({
        periodId: 'p-cur',
        focusKpis: [{ id: 'k-1', code: 'K1', name: 'Indicator One', unit: 'u' }],
      }),
    );
    campaigns.list.and.returnValue(
      of({
        metrics: {
          totalCampaigns: 3,
          runningCampaigns: 2,
          plannedCampaigns: 1,
          completedCampaigns: 0,
          totalTasksGenerated: 10,
          totalCompletedTasks: 6,
          slowCampaignCount: 1,
        },
        canCreate: true,
        canReview: true,
        campaigns: { items: [], totalCount: 3, page: 1, pageSize: 100 },
      }),
    );
    await TestBed.configureTestingModule({
      imports: [BranchPerformanceComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: DepartmentService, useValue: departments },
        { provide: CampaignService, useValue: campaigns },
        { provide: EvaluationService, useValue: evaluations },
      ],
    })
      .overrideComponent(BranchPerformanceComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('en');
  });

  const open = () => {
    const fixture = TestBed.createComponent(BranchPerformanceComponent);
    fixture.detectChanges();
    return { fixture, root: fixture.nativeElement as HTMLElement };
  };

  it('loads the branch overview, focus KPIs, and campaigns and renders all 4 minimal cards and charts', () => {
    const { root } = open();
    expect(departments.list).toHaveBeenCalledWith({ levelType: 'BRANCH', pageSize: 100 });
    expect(departments.overview).toHaveBeenCalledWith('br-1', undefined, 'PREVIOUS');
    expect(evaluations.getPeriodFocusKpis).toHaveBeenCalledWith('p-cur');
    expect(campaigns.list).toHaveBeenCalledWith({ page: 1, pageSize: 100 });

    const cards = Array.from(root.querySelectorAll('app-perf-metric-card')).map(
      (c) => c.textContent,
    );
    expect(cards.length).toBe(4);
    expect(cards[0]).toContain('81.25');
    expect(cards[0]).toContain('+1.25');
    expect(cards[1]).toContain('1 / 2');
    expect(cards[2]).toContain('1 / 1');
    expect(cards[3]).toContain('3');

    expect(root.querySelector('app-perf-period-filter')).not.toBeNull();
    expect(root.textContent).toContain('Unit Alpha');
    expect(root.querySelector('app-perf-branch-line-chart path.line-current')).not.toBeNull();
    expect(root.querySelector('app-perf-branch-line-chart path.line-previous')).not.toBeNull();
    expect(root.querySelector('app-perf-branch-line-chart table.trend-table')).not.toBeNull();
    expect(root.querySelector('app-perf-kpi-group-table svg.star-gold')).not.toBeNull();
  });

  it('keeps the page when campaigns fail and offers a local retry button', () => {
    campaigns.list.and.returnValue(throwError(() => new Error('403')));
    const { root } = open();
    expect(root.textContent).toContain('Could not load business campaigns');
    expect(root.textContent).toContain('Unit Alpha');
    expect(root.querySelectorAll('app-perf-metric-card')[3].textContent).toContain('—');

    campaigns.list.and.returnValue(
      of({
        metrics: {
          totalCampaigns: 1,
          runningCampaigns: 1,
          plannedCampaigns: 0,
          completedCampaigns: 0,
          totalTasksGenerated: 0,
          totalCompletedTasks: 0,
          slowCampaignCount: 0,
        },
        canCreate: true,
        canReview: true,
        campaigns: { items: [], totalCount: 1, page: 1, pageSize: 100 },
      }),
    );
    root.querySelector<HTMLButtonElement>('app-perf-campaign-pace .retry-btn')!.click();
    expect(campaigns.list).toHaveBeenCalledTimes(2);
  });

  it('shows the error state when overview fails and an empty state when no branch exists', () => {
    departments.overview.and.returnValue(throwError(() => new Error('500')));
    let view = open();
    expect(view.root.querySelector('[role="alert"]')?.textContent).toContain('Could not load');

    departments.list.and.returnValue(of({ items: [], totalCount: 0, page: 1, pageSize: 100 }));
    view = open();
    expect(view.root.textContent).toContain('No branch in your scope');
  });

  it('exports Excel and navigates to branch ranking approval', () => {
    departments.exportOverview.and.returnValue(of(new Blob(['x'])));
    spyOn(HTMLAnchorElement.prototype, 'click');
    const navSpy = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);

    const { root } = open();
    root.querySelector<HTMLButtonElement>('.bp-actions button.btn-outline')!.click();
    expect(departments.exportOverview).toHaveBeenCalledWith('br-1', 'p-cur', 'PREVIOUS');

    root.querySelector<HTMLButtonElement>('.bp-actions button.btn-navy')!.click();
    expect(navSpy).toHaveBeenCalledWith(['/branch-performance/evaluations/approval'], {
      state: { viewMode: 'all', periodId: 'p-cur' },
    });
  });

  it('reloads overview when period or comparison mode changes', () => {
    const { fixture } = open();
    const comp = fixture.componentInstance;

    comp['onPeriodChange']('p-prev');
    expect(departments.overview).toHaveBeenCalledWith('br-1', 'p-prev', 'PREVIOUS');

    comp['onCompareChange']('SAME_LAST_YEAR');
    expect(departments.overview).toHaveBeenCalledWith('br-1', 'p-cur', 'SAME_LAST_YEAR');
  });

  it('updates labels live when switching between English and Vietnamese', () => {
    const i18n = TestBed.inject(I18nService);
    const { fixture, root } = open();
    expect(root.textContent).toContain('Branch ranking');
    expect(root.textContent).toContain('Export spreadsheet');

    i18n.setLanguage('vi');
    fixture.detectChanges();
    expect(root.textContent).toContain('Xếp hạng chi nhánh');
    expect(root.textContent).toContain('Xuất bảng tính');
  });

  it('opens from the branch performance menu item, and department managers get SCR-PRF-02', () => {
    const item = TestBed.inject(NavigationService).catalog.find(
      (i) => i.id === 'branchPerformance',
    );
    expect(item?.route).toBe('/branch-performance');
    expect(item?.permission).toBe('ORGANIZATION_READ');
    expect(ROLE_MENUS.departmentManager).toContain('departmentPerformance');
    expect(ROLE_MENUS.departmentManager).toContain('teamPerformance');
  });
});
