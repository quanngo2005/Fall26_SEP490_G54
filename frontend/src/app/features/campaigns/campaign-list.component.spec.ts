import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { CampaignDetail, CampaignListOverview, CampaignSummary } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { CampaignCreateModalComponent } from './campaign-create-modal.component';
import { CampaignListComponent } from './campaign-list.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}
@Component({ selector: 'app-campaign-create-modal', template: '' })
class CreateModalStub {}

const campaign = (overrides: Partial<CampaignSummary> = {}): CampaignSummary => ({
  id: 'c1',
  code: 'CMP-2026-06',
  name: 'Tiền gửi cuối năm',
  description: null,
  startDate: '2026-10-01',
  endDate: '2026-12-31',
  status: 'RUNNING',
  businessObjectiveId: 'o1',
  businessObjectiveCode: 'OBJ-2026-03',
  businessObjectiveName: 'Tăng trưởng',
  participantsCount: 12,
  workTypesCount: 2,
  generatedWorksCount: 36,
  completedWorksCount: 9,
  updatedAt: '2026-10-20T10:00:00Z',
  progressPercent: 0,
  timeElapsedPercent: 0,
  paceGap: 0,
  kpiCode: null,
  kpiName: null,
  targetUnit: null,
  targetValue: null,
  actualValue: null,
  customerTotal: 0,
  customerHandled: 0,
  blockingIssueCount: 0,
  warningIssueCount: 0,
  customerClosed: 0,
  ownerDepartmentName: 'Phòng Khách hàng',
  ownerDepartmentLevel: 'DEPARTMENT',
  ...overrides,
});

const overview = (items: CampaignSummary[], totalCount = items.length): CampaignListOverview => ({
  metrics: {
    totalCampaigns: 7,
    runningCampaigns: 2,
    plannedCampaigns: 1,
    completedCampaigns: 2,
    totalTasksGenerated: 54,
    slowCampaignCount: 0,
    totalCompletedTasks: 20,
  },
  canCreate: true,
  canReview: true,
  businessDate: '2026-12-04',
  pendingApprovalCount: 3,
  workTypeOptions: [{ id: 'w1', name: 'Mở tài khoản' }],
  departmentOptions: [
    { id: 'd1', name: 'Phòng Khách hàng', level: 'DEPARTMENT' },
    { id: 'd2', name: 'PGD Hoàn Kiếm', level: 'DEPARTMENT' },
  ],
  campaigns: { items, totalCount, page: 1, pageSize: 10 },
});

describe('CampaignListComponent', () => {
  const api = {
    list: jasmine.createSpy('list'),
    objectives: jasmine.createSpy('objectives'),
  };

  const create = async () => {
    const fixture = TestBed.createComponent(CampaignListComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  };

  beforeEach(async () => {
    Object.values(api).forEach((spy) => spy.calls.reset());
    api.list.and.returnValue(
      of(
        overview(
          [
            campaign({
              progressPercent: 79.2,
              customerTotal: 906,
              customerHandled: 718,
              targetUnit: 'TK',
              targetValue: 320,
              actualValue: 282,
            }),
            campaign({
              id: 'c2',
              code: 'CMP-2026-07',
              status: 'PLANNED',
              generatedWorksCount: 0,
              completedWorksCount: 0,
            }),
          ],
          12,
        ),
      ),
    );
    api.objectives.and.returnValue(
      of([{ id: 'o1', code: 'OBJ-2026-03', name: 'Tăng trưởng', description: null }]),
    );
    await TestBed.configureTestingModule({
      imports: [CampaignListComponent],
      providers: [provideRouter([]), { provide: CampaignService, useValue: api }],
    })
      .overrideComponent(CampaignListComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent, CampaignCreateModalComponent] },
        add: { imports: [HeaderStub, SidebarStub, CreateModalStub] },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('loads the first page and shows the status counts, rows and progress', async () => {
    const fixture = await create();
    const root: HTMLElement = fixture.nativeElement;

    expect(api.list).toHaveBeenCalledWith({
      search: '',
      status: '',
      objectiveId: '',
      workTypeId: '',
      departmentId: '',
      from: '',
      to: '',
      page: 1,
      pageSize: 10,
    });
    const tabs = [...root.querySelectorAll('[role="tab"]')].map((tab) => tab.textContent);
    expect(tabs[0]).toMatch(/Tất cả\s*7/);
    expect(tabs[1]).toMatch(/Chờ duyệt\s*1/);
    expect(root.querySelector('a[href="/campaigns/approval"]')?.textContent).toContain('(3)');
    const [running, planned] = [...root.querySelectorAll('tbody tr')].map((tr) => tr.textContent);
    expect(running).toContain('CMP-2026-06');
    expect(running).toContain('còn 27 ngày');
    expect(running).toContain('718/906 khách');
    expect(running).toContain('282/320 tài khoản');
    expect(running).toContain('Tăng trưởng');
    expect(running).not.toContain('OBJ-2026-03');
    expect(running).toMatch(/Phòng Khách hàng\s*Phòng/);
    expect(planned).toContain('Chưa có khách');
    expect(planned).toContain('Chưa đặt chỉ tiêu');
    expect(root.textContent).toContain('1–10 / 12 chiến dịch');
    expect(root.querySelectorAll('tbody tr').length).toBe(2);
  });

  it('filters by the selected status tab and returns to page 1', async () => {
    const fixture = await create();
    const root: HTMLElement = fixture.nativeElement;
    const next = root.querySelector<HTMLButtonElement>('button[aria-label="Next page"]')!;
    next.click();
    fixture.detectChanges();
    expect(api.list.calls.mostRecent().args[0].page).toBe(2);

    root.querySelectorAll<HTMLButtonElement>('[role="tab"]')[2].click();
    fixture.detectChanges();

    expect(api.list.calls.mostRecent().args[0]).toEqual(
      jasmine.objectContaining({ status: 'RUNNING', page: 1 }),
    );
  });

  it('sends every filter to the API, fills a preset from the server day and clears them', async () => {
    const fixture = await create();
    const page = fixture.componentInstance;
    const last = () => api.list.calls.mostRecent().args[0];

    page['workTypeId'] = 'w1';
    page['departmentId'] = 'd1';
    page['selectPeriod']('quarter');
    expect(last()).toEqual(
      jasmine.objectContaining({
        workTypeId: 'w1',
        departmentId: 'd1',
        from: '2026-10-01',
        to: '2026-12-31',
        page: 1,
      }),
    );

    fixture.detectChanges();
    const clear = [...fixture.nativeElement.querySelectorAll('.ui-filter-bar button')].find(
      (button: HTMLElement) => button.textContent?.includes('Xóa bộ lọc'),
    );
    clear.click();
    expect(last()).toEqual(
      jasmine.objectContaining({ workTypeId: '', departmentId: '', from: '', to: '' }),
    );
  });

  it('does not filter by a date range that ends before it starts', async () => {
    const fixture = await create();
    const page = fixture.componentInstance;
    page['selectPeriod']('custom');
    page['from'] = '2026-12-10';
    page['to'] = '2026-12-01';
    const calls = api.list.calls.count();
    page['selectRange']();
    fixture.componentRef.changeDetectorRef.markForCheck();
    fixture.detectChanges();

    expect(api.list.calls.count()).toBe(calls);
    expect(fixture.nativeElement.textContent).toContain('Đến ngày phải sau Từ ngày.');
  });

  it('hides the department filter from a caller who reads one department', async () => {
    api.list.and.returnValue(of({ ...overview([campaign()]), departmentOptions: [] }));
    const fixture = await create();

    expect(fixture.nativeElement.querySelectorAll('app-ui-select').length).toBe(3);
  });

  it('marks an overdue campaign and a slow pace', async () => {
    api.list.and.returnValue(
      of(overview([campaign({ endDate: '2026-12-01', customerTotal: 10, paceGap: -12 })])),
    );
    const fixture = await create();

    const late = [...fixture.nativeElement.querySelectorAll('.late')].map((e) => e.textContent);
    expect(late).toEqual(['quá 3 ngày', 'Chậm 12 điểm']);
  });

  it('opens the campaign detail when a row is clicked', async () => {
    const fixture = await create();
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);

    fixture.nativeElement.querySelector('tbody tr').click();

    expect(navigate).toHaveBeenCalledWith(['/campaigns/detail'], { state: { campaignId: 'c1' } });
  });

  it('opens a plan waiting for approval on the approval screen', async () => {
    const fixture = await create();
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);

    fixture.nativeElement.querySelectorAll('tbody tr')[1].click();

    expect(navigate).toHaveBeenCalledWith(['/campaigns/approval'], {
      queryParams: { view: 'record' },
      state: { campaignId: 'c2', from: 'list' },
    });
  });

  it('shows a department manager neither approval nor the department, and opens a plan in its detail', async () => {
    api.list.and.returnValue(
      of({
        ...overview([campaign({ status: 'PLANNED' })]),
        canReview: false,
        departmentOptions: [],
      }),
    );
    const fixture = await create();
    const root: HTMLElement = fixture.nativeElement;
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);

    root.querySelector<HTMLElement>('tbody tr')!.click();

    expect(root.querySelector('a[href="/campaigns/approval"]')).toBeNull();
    expect(root.textContent).not.toContain('Phòng Khách hàng');
    expect(root.querySelectorAll('thead th').length).toBe(6);
    expect(navigate).toHaveBeenCalledWith(['/campaigns/detail'], { state: { campaignId: 'c1' } });
  });

  it('shows an empty state when nothing matches', async () => {
    api.list.and.returnValue(of(overview([])));
    const fixture = await create();

    expect(fixture.nativeElement.textContent).toContain('Chưa có chiến dịch nào.');
  });

  it('shows a load error with retry', async () => {
    api.list.and.returnValue(throwError(() => new Error('500')));
    const fixture = await create();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Không tải được');

    api.list.and.returnValue(of(overview([campaign()])));
    root.querySelector<HTMLButtonElement>('[role="alert"] button')!.click();
    fixture.detectChanges();

    expect(root.querySelector('[role="alert"]')).toBeNull();
    expect(root.textContent).toContain('CMP-2026-06');
  });

  it('opens the plan modal and shows the waiting plans once one is created', async () => {
    const fixture = await create();
    const root: HTMLElement = fixture.nativeElement;

    root.querySelector<HTMLButtonElement>('.ui-page-actions button')!.click();
    fixture.detectChanges();
    expect(root.querySelector('app-campaign-create-modal')).not.toBeNull();

    fixture.componentInstance['onCreated']({ id: 'c9', code: 'CMP-2027-001' } as CampaignDetail);
    fixture.detectChanges();

    expect(api.list.calls.mostRecent().args[0].status).toBe('PLANNED');
    expect(root.querySelector('.notice')?.textContent).toContain('CMP-2027-001');
    expect(root.querySelector('app-campaign-create-modal')).toBeNull();
  });
});
