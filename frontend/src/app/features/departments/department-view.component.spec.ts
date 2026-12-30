import { Location } from '@angular/common';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { CampaignService } from '../../core/campaign.service';
import { DepartmentService } from '../../core/department.service';
import { EvaluationService } from '../../core/evaluation.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { FakeRouteState, provideRouteState } from '../../core/route-state.testing';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { memberFixture, overviewFixture } from '../performance-dashboard/performance-fixtures.spec';
import { DepartmentViewComponent } from './department-view.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

describe('DepartmentViewComponent', () => {
  const api = {
    list: jasmine.createSpy('list'),
    overview: jasmine.createSpy('overview'),
    members: jasmine.createSpy('members'),
    exportOverview: jasmine.createSpy('exportOverview'),
  };
  const campaigns = { list: jasmine.createSpy('list') };
  const evaluations = { getPeriodFocusKpis: jasmine.createSpy('getPeriodFocusKpis') };
  const items = [
    { id: 'id-branch', code: 'CN-HN', name: 'Chi nhánh', levelType: 'BRANCH' },
    { id: 'id-sales', code: 'CN-HN-KD', name: 'Phòng Kinh doanh', levelType: 'DEPARTMENT' },
    { id: 'id-qa', code: 'CN-HN-GD', name: 'Phòng Giao dịch', levelType: 'DEPARTMENT' },
  ];
  const page = (list = [memberFixture()]) => ({
    items: list,
    totalCount: list.length,
    page: 1,
    pageSize: 20,
  });
  let query: Record<string, string>;
  let routeState: FakeRouteState;

  beforeEach(async () => {
    query = {};
    const state = provideRouteState();
    routeState = state.fake;
    for (const spy of [...Object.values(api), campaigns.list, evaluations.getPeriodFocusKpis]) {
      spy.calls.reset();
    }
    api.overview.and.returnValue(new Subject());
    api.members.and.returnValue(new Subject());
    api.list.and.returnValue(of({ items: [], totalCount: 0, page: 1, pageSize: 20 }));
    evaluations.getPeriodFocusKpis.and.returnValue(of({ periodId: 'p-cur', focusKpis: [] }));
    campaigns.list.and.returnValue(
      of({
        metrics: {
          totalCampaigns: 0,
          runningCampaigns: 0,
          plannedCampaigns: 0,
          completedCampaigns: 0,
          totalTasksGenerated: 0,
          totalCompletedTasks: 0,
          slowCampaignCount: 0,
        },
        canCreate: false,
        canReview: false,
        campaigns: { items: [], totalCount: 0, page: 1, pageSize: 100 },
      }),
    );
    await TestBed.configureTestingModule({
      imports: [DepartmentViewComponent],
      providers: [
        provideRouter([]),
        { provide: DepartmentService, useValue: api },
        { provide: CampaignService, useValue: campaigns },
        { provide: EvaluationService, useValue: evaluations },
        ...state.providers,
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              get queryParamMap() {
                return convertToParamMap(query);
              },
            },
          },
        },
      ],
    })
      .overrideComponent(DepartmentViewComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
  });

  const openWithData = (overview = overviewFixture()) => {
    api.list.and.returnValue(of({ items, totalCount: 3, page: 1, pageSize: 100 }));
    api.overview.and.returnValue(of(overview));
    api.members.and.returnValue(of(page()));
    const fixture = TestBed.createComponent(DepartmentViewComponent);
    fixture.detectChanges();
    return { fixture, root: fixture.nativeElement as HTMLElement };
  };

  it('renders a real empty response and updates text live across VI and EN', () => {
    const i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    const fixture = TestBed.createComponent(DepartmentViewComponent);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Chưa có phòng ban');
    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(root.textContent).toContain('No department in your scope');
  });

  it('shows an error and allows a retry without injecting sample records', () => {
    api.list.and.returnValue(throwError(() => new Error('403')));
    TestBed.inject(I18nService).setLanguage('en');
    const fixture = TestBed.createComponent(DepartmentViewComponent);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Could not load');
    api.list.and.returnValue(of({ items: [], totalCount: 0, page: 1, pageSize: 20 }));
    root.querySelector<HTMLButtonElement>('[role="alert"] button')?.click();
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();
  });

  it('a failing overview shows the error state, never numbers', () => {
    api.list.and.returnValue(of({ items, totalCount: 3, page: 1, pageSize: 100 }));
    api.overview.and.returnValue(throwError(() => new Error('500')));
    api.members.and.returnValue(of(page()));
    TestBed.inject(I18nService).setLanguage('en');
    const fixture = TestBed.createComponent(DepartmentViewComponent);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Could not load');
    expect(root.querySelector('app-perf-metric-card')).toBeNull();
  });

  it('renders redesigned metric cards, KPI table, trend chart, focus KPIs, campaigns, and members', () => {
    TestBed.inject(I18nService).setLanguage('en');
    const { root } = openWithData();
    const cards = Array.from(root.querySelectorAll('app-perf-metric-card')).map(
      (c) => c.textContent,
    );
    expect(cards[0]).toContain('81.25');
    expect(cards[0]).toContain('+1.25');
    expect(cards[1]).toContain('1 / 2');
    expect(cards[2]).toContain('1 / 2');
    expect(cards[3]).toContain('3');
    expect(root.textContent).toContain('Unit Alpha');
    expect(root.textContent).toContain('Person One');
    expect(root.querySelector('app-perf-period-filter')).not.toBeNull();
    expect(root.querySelector('app-perf-kpi-group-table')).not.toBeNull();
    expect(root.querySelector('app-perf-branch-line-chart')).not.toBeNull();
    expect(root.querySelector('app-perf-focus-kpi-card')).not.toBeNull();
    expect(root.querySelector('app-perf-campaign-pace')).not.toBeNull();
    expect(root.querySelector('app-perf-campaign-funnel')).not.toBeNull();
  });

  it('hides comparison labels when the API has no compare period', () => {
    TestBed.inject(I18nService).setLanguage('en');
    const { root } = openWithData(overviewFixture({ comparePeriod: null }));
    expect(root.textContent).toContain('No comparison period');
  });

  it('reloads overview and members when comparison changes, members only for member filters', async () => {
    const { fixture, root } = openWithData();
    expect(api.overview).toHaveBeenCalledWith('id-sales', undefined, 'PREVIOUS');
    await fixture.whenStable();
    api.overview.calls.reset();
    api.members.calls.reset();

    fixture.componentInstance['onCompareChange']('SAME_LAST_YEAR');
    fixture.detectChanges();
    expect(api.overview).toHaveBeenCalledWith('id-sales', 'p-cur', 'SAME_LAST_YEAR');
    expect(api.members.calls.mostRecent().args[1]).toEqual(
      jasmine.objectContaining({ compare: 'SAME_LAST_YEAR', sort: 'CHANGE_DESC', page: 1 }),
    );

    await fixture.whenStable();
    api.overview.calls.reset();
    const sort = root.querySelector<HTMLSelectElement>('select[name="sort"]')!;
    sort.value = sort.options[1].value;
    sort.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(api.overview).not.toHaveBeenCalled();
    expect(api.members.calls.mostRecent().args[1]).toEqual(
      jasmine.objectContaining({ sort: 'TOTAL_ASC' }),
    );
  });

  it('writes department and comparison into the address and keeps the period in history state', () => {
    openWithData();
    expect(TestBed.inject(Location).path()).toContain('department=UNIT-A');
    expect(TestBed.inject(Location).path()).not.toContain('periodId');
    expect(TestBed.inject(Location).getState()).toEqual(
      jasmine.objectContaining({ periodId: 'p-cur' }),
    );
    expect(TestBed.inject(Location).path()).toContain('compare=PREVIOUS');
  });

  it('a failing member list keeps the overview and offers a retry', () => {
    const { fixture, root } = openWithData();
    api.members.and.returnValue(throwError(() => new Error('500')));
    const search = root.querySelector<HTMLFormElement>('form.member-filters')!;
    search.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
    expect(root.querySelector('#members [role="alert"]')).not.toBeNull();
    expect(root.querySelector('app-perf-metric-card')).not.toBeNull();
  });

  it('exports the overview for the selected period and comparison', () => {
    api.exportOverview.and.returnValue(of(new Blob(['x'])));
    const save = spyOn(HTMLAnchorElement.prototype, 'click');
    const { root } = openWithData();
    root.querySelector<HTMLButtonElement>('.dv-actions button.btn-outline')!.click();
    expect(api.exportOverview).toHaveBeenCalledWith('id-sales', 'p-cur', 'PREVIOUS');
    expect(save).toHaveBeenCalled();
  });

  describe('choosing the department from the link', () => {
    const open = () => {
      api.list.and.returnValue(of({ items, totalCount: 3, page: 1, pageSize: 100 }));
      TestBed.createComponent(DepartmentViewComponent).detectChanges();
    };

    it('selects the department named by ?department=<code> with its period and comparison', () => {
      query = { department: 'CN-HN-GD', compare: 'SAME_LAST_YEAR' };
      routeState.set({ periodId: 'p-9' });
      open();
      expect(api.overview).toHaveBeenCalledWith('id-qa', 'p-9', 'SAME_LAST_YEAR');
    });

    it('still honours a legacy link (?departmentId=<guid>)', () => {
      query = { departmentId: 'id-qa' };
      open();
      expect(api.overview).toHaveBeenCalledWith('id-qa', undefined, 'PREVIOUS');
    });

    it('ignores an unknown comparison and falls back to the first department', () => {
      query = { department: 'NOPE', compare: 'WEEK' };
      open();
      expect(api.overview).toHaveBeenCalledWith('id-sales', undefined, 'PREVIOUS');
    });
  });
});
