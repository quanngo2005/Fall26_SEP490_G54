import { HttpErrorResponse } from '@angular/common/http';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, withRouterConfig } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { CampaignApprovalIssue, CampaignDetail, CampaignSummary } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { CampaignApprovalComponent } from './campaign-approval.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const summary = (id: string, code: string): CampaignSummary => ({
  id,
  code,
  name: `Plan ${code}`,
  description: null,
  startDate: '2099-01-01',
  endDate: '2099-02-01',
  status: 'PLANNED',
  businessObjectiveId: 'o1',
  businessObjectiveCode: 'OBJ-1',
  businessObjectiveName: 'Objective',
  participantsCount: 2,
  workTypesCount: 1,
  generatedWorksCount: 0,
  completedWorksCount: 0,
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
  customerClosed: 0,
  blockingIssueCount: 0,
  warningIssueCount: 0,
});

const detail = (id: string, overrides: Partial<CampaignDetail> = {}): CampaignDetail => ({
  id,
  code: id === 'c1' ? 'CMP-1' : 'CMP-2',
  name: `Plan ${id}`,
  description: null,
  startDate: '2099-01-01',
  endDate: '2099-02-01',
  status: 'PLANNED',
  businessObjective: { id: 'o1', code: 'OBJ-1', name: 'Objective', description: null },
  workTypes: [
    {
      workTypeId: 'w1',
      code: 'WT-S01',
      name: 'Bán thẻ',
      process: null,
      expectedResult: null,
      requiredEvidence: null,
      targetUnit: null,
    },
  ],
  participants: [],
  metrics: {
    totalWorksCount: 0,
    completedWorksCount: 0,
    inExecutionWorksCount: 0,
    pendingWorksCount: 0,
    progressPercent: 0,
    customerTotal: 0,
    customerUnassigned: 0,
    customerClosed: 0,
    customerHandled: 0,
    customerVerified: 0,
    customerLost: 0,
    timeElapsedPercent: 0,
    daysLeft: 30,
  },
  canGenerateBatchWork: false,
  canApprove: true,
  updatedAt: '2026-10-20T10:00:00Z',
  kpiName: 'Số tài khoản thanh toán mở mới',
  targetUnit: 'TK',
  targetValue: 60,
  actualValue: 0,
  approvalIssues: [],
  ...overrides,
});

const targetMissing: CampaignApprovalIssue = {
  code: 'TARGET_MISSING',
  isBlocking: true,
  employeeId: null,
  employeeName: null,
  jobPositionTitle: null,
};

const overview = (items: CampaignSummary[]) => ({
  metrics: {
    totalCampaigns: items.length,
    runningCampaigns: 0,
    plannedCampaigns: items.length,
    completedCampaigns: 0,
    totalTasksGenerated: 0,
    totalCompletedTasks: 0,
  },
  canCreate: true,
  canReview: true,
  campaigns: { items, totalCount: items.length, page: 1, pageSize: 50 },
});

describe('CampaignApprovalComponent', () => {
  const api = {
    list: jasmine.createSpy('list'),
    detail: jasmine.createSpy('detail'),
    decide: jasmine.createSpy('decide'),
  };

  const open = async (state: Record<string, string> = {}) => {
    const harness = await RouterTestingHarness.create();
    await TestBed.inject(Router).navigate(['/campaigns/approval'], { state });
    harness.detectChanges();
    const component = harness.routeDebugElement!.componentInstance as CampaignApprovalComponent;
    return { harness, component, root: harness.routeNativeElement as HTMLElement };
  };

  const button = (root: HTMLElement, text: string) =>
    Array.from(root.querySelectorAll<HTMLButtonElement>('button')).find((b) =>
      b.textContent?.includes(text),
    );

  beforeEach(async () => {
    api.list.calls.reset();
    api.detail.calls.reset();
    api.decide.calls.reset();
    api.list.and.returnValue(of(overview([summary('c1', 'CMP-1'), summary('c2', 'CMP-2')])));
    api.detail.and.callFake((id: string) => of(detail(id)));
    await TestBed.configureTestingModule({
      imports: [CampaignApprovalComponent],
      providers: [
        provideRouter(
          [{ path: 'campaigns/approval', component: CampaignApprovalComponent }],
          withRouterConfig({ onSameUrlNavigation: 'reload' }),
        ),
        { provide: CampaignService, useValue: api },
      ],
    })
      .overrideComponent(CampaignApprovalComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('lists the pending plans with their target and opens none by itself', async () => {
    api.list.and.returnValue(
      of(
        overview([
          { ...summary('c1', 'CMP-1'), targetUnit: 'VND', targetValue: 45e9 },
          summary('c2', 'CMP-2'),
        ]),
      ),
    );
    const { root } = await open();

    expect(api.list).toHaveBeenCalledWith(jasmine.objectContaining({ status: 'PLANNED' }));
    const rows = root.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('45 tỷ đồng');
    expect(rows[1].textContent).toContain('Chưa đặt chỉ tiêu');
    expect(api.detail).not.toHaveBeenCalled();
  });

  it('opens a plan as its own history entry and returns to the list', async () => {
    const { harness, root } = await open();
    const router = TestBed.inject(Router);

    button(root, 'Thẩm định')?.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(router.url).toBe('/campaigns/approval?view=record');
    expect(api.detail).toHaveBeenCalledOnceWith('c1');
    expect(root.querySelector('h1')?.textContent).toContain('CMP-1 – Plan c1');
    expect(root.querySelector('.facts')?.textContent).toContain('60 tài khoản');

    root.querySelector<HTMLButtonElement>('.record-title button')!.click();
    await harness.fixture.whenStable();
    harness.detectChanges();
    expect(router.url).toBe('/campaigns/approval');
    expect(root.querySelectorAll('tbody tr').length).toBe(2);
  });

  it('breaks participants down by job position', async () => {
    const person = (employeeId: string, jobPositionTitle: string | null) => ({
      employeeId,
      employeeCode: employeeId,
      fullName: employeeId,
      jobPositionTitle,
      departmentName: null,
      assignedTasksCount: 0,
      completedTasksCount: 0,
    });
    api.detail.and.callFake((id: string) =>
      of(
        detail(id, {
          participants: [
            person('a', 'SO'),
            person('b', 'SO'),
            person('c', 'QA'),
            person('d', null),
          ],
        }),
      ),
    );

    const { root } = await open({ campaignId: 'c1' });

    expect(root.querySelector('.facts')?.textContent).toContain('(2 SO, 1 QA)');
  });

  it('opens the campaign passed in the navigation state, with no id in the URL', async () => {
    await open({ campaignId: 'c2' });

    expect(api.detail).toHaveBeenCalledWith('c2');
    expect(TestBed.inject(Router).url).toBe('/campaigns/approval');
  });

  it('approves without a note and returns to the reloaded queue', async () => {
    api.decide.and.returnValue(
      of({ campaignId: 'c1', status: 'RUNNING', decidedAt: '', message: 'Đã phê duyệt' }),
    );
    const { harness, root } = await open({ campaignId: 'c1' });
    api.list.and.returnValue(of(overview([summary('c2', 'CMP-2')])));

    button(root, 'Duyệt kế hoạch')?.click();
    await harness.fixture.whenStable();
    harness.detectChanges();

    expect(api.decide).toHaveBeenCalledWith('c1', { decision: 'APPROVE', note: null });
    expect(root.textContent).toContain('Đã phê duyệt');
    expect(root.querySelectorAll('tbody tr').length).toBe(1);
  });

  it('shows the result of the checks for each plan in the list', async () => {
    api.list.and.returnValue(
      of(
        overview([
          { ...summary('c1', 'CMP-1'), blockingIssueCount: 2, warningIssueCount: 1 },
          { ...summary('c2', 'CMP-2'), warningIssueCount: 1 },
          summary('c3', 'CMP-3'),
        ]),
      ),
    );
    const { root } = await open();

    const badges = [...root.querySelectorAll('tbody .status-badge')];
    expect(badges.map((badge) => badge.textContent?.trim())).toEqual([
      '2 lỗi chặn',
      '1 cảnh báo',
      'Đạt hết',
    ]);
  });

  it('locks approval while a blocking issue is left but still allows rejecting', async () => {
    api.detail.and.callFake((id: string) => of(detail(id, { approvalIssues: [targetMissing] })));
    const { harness, component, root } = await open({ campaignId: 'c1' });

    expect((button(root, 'Duyệt kế hoạch') as HTMLButtonElement).disabled).toBeTrue();
    expect(root.querySelector('#approval-blocked')?.textContent).toContain('Còn 1 lỗi chặn');
    expect(root.querySelector('app-campaign-check-panel')?.textContent).toContain(
      'Chưa đặt chỉ tiêu chiến dịch',
    );
    (component as unknown as { note: string }).note = 'Thiếu chỉ tiêu';
    harness.detectChanges();
    expect((button(root, 'Từ chối') as HTMLButtonElement).disabled).toBeFalse();
  });

  it('refreshes the checks when the server finds a new blocking issue', async () => {
    api.decide.and.returnValue(
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { errorCode: 'CAMPAIGN_NOT_READY' } }),
      ),
    );
    const { harness, root } = await open({ campaignId: 'c1' });
    api.detail.and.callFake((id: string) => of(detail(id, { approvalIssues: [targetMissing] })));

    button(root, 'Duyệt kế hoạch')?.click();
    await harness.fixture.whenStable();
    harness.detectChanges();

    expect(root.querySelector('.notice.is-error')?.textContent).toContain('dữ liệu vừa thay đổi');
    expect((button(root, 'Duyệt kế hoạch') as HTMLButtonElement).disabled).toBeTrue();
  });

  it('requires a note to reject', async () => {
    api.decide.and.returnValue(
      of({ campaignId: 'c1', status: 'CANCELLED', decidedAt: '', message: 'Đã từ chối' }),
    );
    const { harness, component, root } = await open({ campaignId: 'c1' });
    const reject = () => button(root, 'Từ chối') as HTMLButtonElement;

    expect(reject().disabled).toBeTrue();

    (component as unknown as { note: string }).note = 'Thiếu chỉ tiêu';
    harness.detectChanges();
    expect(reject().disabled).toBeFalse();

    reject().click();
    expect(api.decide).toHaveBeenCalledWith('c1', { decision: 'REJECT', note: 'Thiếu chỉ tiêu' });
  });

  it('disables the decision when the user cannot approve', async () => {
    api.detail.and.callFake((id: string) => of(detail(id, { canApprove: false })));
    const { root } = await open({ campaignId: 'c1' });

    expect((button(root, 'Duyệt kế hoạch') as HTMLButtonElement).disabled).toBeTrue();
    expect(root.querySelector('.hint')).not.toBeNull();
  });

  it('shows the server message when the decision fails', async () => {
    api.decide.and.returnValue(
      throwError(() => new HttpErrorResponse({ error: { message: 'Maker không được duyệt' } })),
    );
    const { harness, root } = await open({ campaignId: 'c1' });

    button(root, 'Duyệt kế hoạch')?.click();
    harness.detectChanges();

    expect(root.querySelector('.notice.is-error')?.textContent).toContain('Maker không được duyệt');
    expect(root.querySelector('h1')?.textContent).toContain('CMP-1');
  });

  it('shows an empty state when nothing is pending', async () => {
    api.list.and.returnValue(of(overview([])));
    const { root } = await open();

    expect(button(root, 'Thẩm định')).toBeUndefined();
    expect(root.textContent).toContain('Không có kế hoạch nào đang chờ duyệt');
  });

  it('shows an error state with retry when loading fails', async () => {
    api.list.and.returnValue(throwError(() => new Error('boom')));
    const { harness, root } = await open();

    expect(root.querySelector('.state-error')).not.toBeNull();
    api.list.and.returnValue(of(overview([summary('c1', 'CMP-1')])));
    button(root, 'Thử lại')?.click();
    harness.detectChanges();

    expect(root.querySelectorAll('tbody tr').length).toBe(1);
  });
});
