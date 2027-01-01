import { HttpErrorResponse } from '@angular/common/http';
import { Component, Input } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { CampaignDetail } from '../../core/campaign.models';
import { AuthService } from '../../core/auth.service';
import { CampaignService } from '../../core/campaign.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { CampaignBatchModalComponent } from './campaign-batch-modal.component';
import { CampaignCreateModalComponent } from './campaign-create-modal.component';
import { CampaignDetailComponent } from './campaign-detail.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}
@Component({ selector: 'app-campaign-batch-modal', template: '' })
class BatchModalStub {
  @Input() campaign?: CampaignDetail;
}
@Component({ selector: 'app-campaign-create-modal', template: '' })
class EditModalStub {
  @Input() campaign?: CampaignDetail;
}

const planned: Partial<CampaignDetail> = {
  status: 'PLANNED',
  startDate: '2027-01-05',
  canGenerateBatchWork: false,
  targetValue: null,
  approvalIssues: [
    {
      code: 'TARGET_MISSING',
      isBlocking: true,
      employeeId: null,
      employeeName: null,
      jobPositionTitle: null,
    },
  ],
};

const detail = (overrides: Partial<CampaignDetail> = {}): CampaignDetail => ({
  id: 'c1',
  code: 'CMP-2026-07',
  name: 'Đẩy mạnh thẻ tín dụng',
  description: 'Mô tả chiến dịch',
  startDate: '2026-10-01',
  endDate: '2099-11-30',
  status: 'RUNNING',
  businessObjective: { id: 'o1', code: 'OBJ-2026-03', name: 'Tăng trưởng', description: null },
  workTypes: [
    {
      workTypeId: 'w1',
      code: 'WT-S01',
      name: 'Bán thẻ',
      process: null,
      expectedResult: null,
      requiredEvidence: null,
      targetUnit: 'tài khoản',
    },
  ],
  participants: [
    {
      employeeId: 'e1',
      employeeCode: 'NV-1',
      fullName: 'Phạm Thu Hà',
      jobPositionTitle: 'Sales Officer',
      departmentName: 'KHCN',
      assignedTasksCount: 9,
      completedTasksCount: 4,
    },
  ],
  metrics: {
    totalWorksCount: 96,
    completedWorksCount: 41,
    inExecutionWorksCount: 30,
    pendingWorksCount: 25,
    progressPercent: 50,
    customerTotal: 48,
    customerUnassigned: 6,
    customerClosed: 9,
    customerHandled: 24,
    customerVerified: 7,
    customerLost: 5,
    timeElapsedPercent: 60,
    daysLeft: 12,
  },
  canGenerateBatchWork: true,
  canApprove: false,
  updatedAt: '2026-10-20T10:00:00Z',
  kpiName: 'Tiền gửi có kỳ hạn mở mới',
  targetUnit: 'VND',
  targetValue: 45e9,
  actualValue: 31.5e9,
  approvalIssues: [],
  ownerDepartmentName: 'Phòng Khách hàng',
  ownerDepartmentLevel: 'DEPARTMENT',
  createdByName: 'Trần Quản Lý',
  ...overrides,
});

describe('CampaignDetailComponent', () => {
  const api = { detail: jasmine.createSpy('detail') };
  let permissions: string[] = [];

  const open = async () => {
    const harness = await RouterTestingHarness.create();
    await TestBed.inject(Router).navigate(['/campaigns/detail'], { state: { campaignId: 'c1' } });
    harness.detectChanges();
    const component = harness.routeDebugElement!.componentInstance as CampaignDetailComponent;
    expect(TestBed.inject(Router).url).toBe('/campaigns/detail');
    return { harness, component, root: harness.routeNativeElement as HTMLElement };
  };

  beforeEach(async () => {
    permissions = [];
    api.detail.calls.reset();
    api.detail.and.returnValue(of(detail()));
    await TestBed.configureTestingModule({
      imports: [CampaignDetailComponent],
      providers: [
        provideRouter([{ path: 'campaigns/detail', component: CampaignDetailComponent }]),
        { provide: CampaignService, useValue: api },
        { provide: AuthService, useValue: { currentUser: () => ({ permissions }) } },
      ],
    })
      .overrideComponent(CampaignDetailComponent, {
        remove: {
          imports: [
            HeaderComponent,
            SidebarComponent,
            CampaignBatchModalComponent,
            CampaignCreateModalComponent,
          ],
        },
        add: { imports: [HeaderStub, SidebarStub, BatchModalStub, EditModalStub] },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('loads the campaign named by the route and shows its overview', async () => {
    const { root } = await open();

    expect(api.detail).toHaveBeenCalledWith('c1');
    expect(root.querySelector('h1')?.textContent).toContain('CMP-2026-07 – Đẩy mạnh thẻ tín dụng');
    const stats = Array.from(root.querySelectorAll('.stats article')).map((card) =>
      (card.textContent ?? '').replace(/\s+/g, ' ').trim(),
    );
    expect(stats[0]).toBe('Đã xử lý 24/48 khách · 50% Chậm 10 điểm · đã qua 60% thời gian');
    expect(stats[1]).toBe('Đã chốt 9 khách7 đã đối soát');
    expect(stats[2]).toBe('Kết quả 31,5/45 tỷ đồng · 70% Tiền gửi có kỳ hạn mở mới');
    expect(root.querySelector<HTMLElement>('.time-marker')?.style.left).toBe('60%');
    expect(root.querySelector('.overview')?.textContent).toContain('45 tỷ đồng');
    expect(root.textContent).toContain('Tăng trưởng');
    expect(root.textContent).not.toContain('OBJ-2026-03');
    expect(root.textContent).toContain('WT-S01');
  });

  it('measures a campaign without customers by its works and says when no target is set', async () => {
    const { metrics } = detail();
    api.detail.and.returnValue(
      of(
        detail({
          metrics: { ...metrics, customerTotal: 0, progressPercent: 60, timeElapsedPercent: 50 },
          targetUnit: 'TK',
          targetValue: null,
          actualValue: 28,
        }),
      ),
    );
    const { root } = await open();

    const stats = root.querySelector('.stats')?.textContent?.replace(/\s+/g, ' ') ?? '';
    expect(stats).toContain('Việc hoàn thành 41/96 việc · 60% Nhanh 10 điểm');
    expect(stats).toContain('Chưa có khách');
    expect(stats).toContain('28 tài khoản Chưa đặt chỉ tiêu');
  });

  it('shows the pace only while the campaign is running', async () => {
    api.detail.and.returnValue(of(detail({ status: 'COMPLETED' })));
    const { root } = await open();

    expect(root.querySelector('.time-marker')).toBeNull();
    expect(root.querySelector('.stats')?.textContent).not.toContain('Chậm');
  });

  it('names the code of a plan that was just created', async () => {
    const harness = await RouterTestingHarness.create();
    await TestBed.inject(Router).navigate(['/campaigns/detail'], {
      state: { campaignId: 'c1', createdCode: 'CMP-2027-001' },
    });
    harness.detectChanges();

    expect(harness.routeNativeElement?.querySelector('.notice')?.textContent).toContain(
      'Đã gửi duyệt kế hoạch CMP-2027-001',
    );
  });

  it('shows the checks of a plan instead of results it cannot have yet', async () => {
    api.detail.and.returnValue(of(detail(planned)));
    const { root } = await open();

    const stats = root.querySelector('.stats')?.textContent?.replace(/\s+/g, ' ') ?? '';
    expect(stats).toContain('Nhịp độ tính từ ngày bắt đầu 05/01/2027');
    expect(stats).toContain('Chia khách sau khi được duyệt');
    expect(stats).toContain('Chưa đặt chỉ tiêu');
    const checks = root.querySelector('app-campaign-check-panel')?.textContent;
    expect(checks).toContain('Chưa đặt chỉ tiêu chiến dịch');
    expect(checks).toContain('Giám đốc chi nhánh chưa duyệt được');
    expect(root.querySelector('.page-toolbar')?.textContent).not.toContain('Sửa kế hoạch');
  });

  it('edits a plan and reloads its checks after saving', async () => {
    permissions = ['campaign:manage'];
    api.detail.and.returnValue(of(detail(planned)));
    const { harness, component, root } = await open();

    [...root.querySelectorAll<HTMLButtonElement>('.page-toolbar button')]
      .find((button) => button.textContent?.includes('Sửa kế hoạch'))!
      .click();
    harness.detectChanges();
    expect(root.querySelector('app-campaign-create-modal')).not.toBeNull();

    api.detail.and.returnValue(of(detail({ ...planned, targetValue: 45e9, approvalIssues: [] })));
    component['onEdited']();
    harness.detectChanges();
    expect(root.querySelector('app-campaign-create-modal')).toBeNull();
    expect(root.querySelector('.notice')?.textContent).toContain('Đã lưu thay đổi');
    expect(root.querySelector('app-campaign-check-panel')?.textContent).toContain('Đạt hết');
    expect(root.querySelector('.stats')?.textContent).toContain('Chỉ tiêu 45 tỷ đồng');
  });

  it('does not offer to edit a running campaign', async () => {
    permissions = ['campaign:manage'];
    const { root } = await open();

    expect(root.querySelector('.page-toolbar')?.textContent).not.toContain('Sửa kế hoạch');
    expect(root.querySelector('app-campaign-check-panel')).toBeNull();
  });

  it('switches to the participants tab', async () => {
    const { harness, root } = await open();

    root.querySelectorAll<HTMLButtonElement>('[role="tab"]')[1].click();
    harness.detectChanges();

    expect(root.querySelector('tbody')?.textContent).toContain('Phạm Thu Hà');
    expect(root.querySelector('tbody')?.textContent).toContain('44%');
  });

  it('shows the work status breakdown on the works tab', async () => {
    const { harness, root } = await open();

    root.querySelectorAll<HTMLButtonElement>('[role="tab"]')[2].click();
    harness.detectChanges();

    const metrics = root.querySelector('.metrics')?.textContent ?? '';
    expect(metrics).toContain('96');
    expect(metrics).toContain('30');
    expect(metrics).toContain('25');
  });

  it('opens the batch work modal from the toolbar button', async () => {
    const { harness, root } = await open();

    root.querySelector<HTMLButtonElement>('.page-toolbar .button-primary')!.click();
    harness.detectChanges();

    expect(root.querySelector('app-campaign-batch-modal')).not.toBeNull();
  });

  it('hides the batch work button when the campaign does not allow it', async () => {
    api.detail.and.returnValue(of(detail({ canGenerateBatchWork: false })));
    const { root } = await open();

    expect(root.querySelector('.page-toolbar .button-primary')).toBeNull();
  });

  it('shows the result and reloads after batch work is generated', async () => {
    const { harness, component, root } = await open();

    component['onGenerated']({
      campaignId: 'c1',
      campaignCode: 'CMP-2026-07',
      totalGenerated: 36,
      participantCount: 3,
      message: 'Đã tạo 36 công việc',
    });
    harness.detectChanges();

    expect(api.detail).toHaveBeenCalledTimes(2);
    expect(root.querySelector('.notice')?.textContent).toContain('Đã tạo 36 công việc');
  });

  it('shows a not-found state when the API answers 404', async () => {
    api.detail.and.returnValue(throwError(() => new HttpErrorResponse({ status: 404 })));
    const { root } = await open();

    expect(root.querySelector('[role="alert"]')?.textContent).toContain(
      'Không tìm thấy chiến dịch',
    );
  });

  it('shows a retry state instead of not-found when the API fails with 500', async () => {
    api.detail.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    const { root } = await open();

    const alert = root.querySelector('[role="alert"]');
    expect(alert?.textContent).toContain('Không tải được chiến dịch');
    expect(alert?.textContent).not.toContain('Không tìm thấy');
    api.detail.and.returnValue(of(detail()));
    alert?.querySelector('button')?.click();
    expect(api.detail).toHaveBeenCalledTimes(2);
  });

  it('marks a campaign past its end date as overdue', async () => {
    api.detail.and.returnValue(of(detail({ metrics: { ...detail().metrics, daysLeft: -3 } })));
    const { root } = await open();

    expect(root.querySelector('.is-overdue')?.textContent).toContain('Quá hạn 3 ngày');
  });
});
