import { HttpErrorResponse } from '@angular/common/http';
import { Component, EventEmitter, Input, Output } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { of, throwError } from 'rxjs';
import { CampaignDetail } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { CampaignCreateModalComponent } from './campaign-create-modal.component';
import { CampaignCustomerAllocateModalComponent } from './campaign-customer-allocate-modal.component';
import { CampaignCustomersTabComponent } from './campaign-customers-tab.component';
import { CampaignDetailComponent } from './campaign-detail.component';
import { CampaignOverviewComponent, CustomerPreset } from './campaign-overview.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}
@Component({ selector: 'app-campaign-overview', template: '' })
class OverviewStub {
  @Input() campaign?: CampaignDetail;
  @Output() opened = new EventEmitter<CustomerPreset>();
  @Output() allocate = new EventEmitter<void>();
}
@Component({ selector: 'app-campaign-customers-tab', template: '{{ preset?.group }}' })
class CustomersTabStub {
  @Input() campaign?: CampaignDetail;
  @Input() canManage?: boolean;
  @Input() preset?: CustomerPreset;
}
@Component({ selector: 'app-campaign-customer-allocate-modal', template: '' })
class AllocateModalStub {
  @Input() campaign?: CampaignDetail;
  @Input() unassigned?: number;
  @Output() allocated = new EventEmitter<void>();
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
    customerAssigned: 42,
    customerReached: 20,
    customerWaitingCore: 1,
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
  canManage: false,
  endedAt: null,
  endReason: null,
  byDepartment: null,
  ...overrides,
});

describe('CampaignDetailComponent', () => {
  const api = { detail: jasmine.createSpy('detail') };

  const open = async () => {
    const harness = await RouterTestingHarness.create();
    await TestBed.inject(Router).navigate(['/campaigns/detail'], { state: { campaignId: 'c1' } });
    harness.detectChanges();
    const component = harness.routeDebugElement!.componentInstance as CampaignDetailComponent;
    expect(TestBed.inject(Router).url).toBe('/campaigns/detail');
    return { harness, component, root: harness.routeNativeElement as HTMLElement };
  };

  beforeEach(async () => {
    api.detail.calls.reset();
    api.detail.and.returnValue(of(detail()));
    await TestBed.configureTestingModule({
      imports: [CampaignDetailComponent],
      providers: [
        provideRouter([{ path: 'campaigns/detail', component: CampaignDetailComponent }]),
        { provide: CampaignService, useValue: api },
      ],
    })
      .overrideComponent(CampaignDetailComponent, {
        remove: {
          imports: [
            HeaderComponent,
            SidebarComponent,
            CampaignOverviewComponent,
            CampaignCustomersTabComponent,
            CampaignCustomerAllocateModalComponent,
            CampaignCreateModalComponent,
          ],
        },
        add: {
          imports: [
            HeaderStub,
            SidebarStub,
            OverviewStub,
            CustomersTabStub,
            AllocateModalStub,
            EditModalStub,
          ],
        },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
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

  const button = (root: HTMLElement, label: string) =>
    [...root.querySelectorAll<HTMLButtonElement>('button')].find((b) =>
      b.textContent?.includes(label),
    );

  it('loads the campaign named by the route and opens on the overview', async () => {
    const { root } = await open();

    expect(api.detail).toHaveBeenCalledWith('c1');
    expect(root.querySelector('h1')?.textContent).toContain('Đẩy mạnh thẻ tín dụng');
    expect(root.querySelector('.meta')?.textContent).toContain('CMP-2026-07');
    expect(root.querySelector('app-campaign-overview')).not.toBeNull();
    expect(root.querySelector('a.back')?.getAttribute('href')).toBe('/campaigns');
  });

  it('offers no change to a caller who may not manage the campaign', async () => {
    const { root } = await open();

    expect(root.querySelectorAll('.ui-page-actions > *').length).toBe(0);
  });

  it('offers a manager to edit, cancel and complete a running campaign', async () => {
    api.detail.and.returnValue(of(detail({ canManage: true })));
    const { root } = await open();

    expect(root.querySelectorAll('.ui-page-actions button').length).toBe(3);
  });

  it('shows the checks of a plan, edits it and reloads them after saving', async () => {
    api.detail.and.returnValue(of(detail({ ...planned, canManage: true })));
    const { harness, component, root } = await open();
    expect(root.querySelector('app-campaign-check-panel')?.textContent).toContain(
      'Chưa đặt chỉ tiêu chiến dịch',
    );
    expect(root.querySelectorAll('.ui-page-actions button').length).toBe(2);

    root.querySelector<HTMLButtonElement>('.ui-page-actions button')!.click();
    harness.detectChanges();
    expect(root.querySelector('app-campaign-create-modal')).not.toBeNull();

    api.detail.and.returnValue(of(detail({ ...planned, approvalIssues: [] })));
    component['onEdited']();
    harness.detectChanges();
    expect(root.querySelector('app-campaign-create-modal')).toBeNull();
    expect(root.querySelector('.notice')?.textContent).toContain('Đã lưu thay đổi');
    expect(root.querySelector('app-campaign-check-panel')?.textContent).toContain('Đạt hết');
  });

  it('opens the customers behind a figure, and all of them from the tab itself', async () => {
    const { harness, root } = await open();
    const overview = harness.routeDebugElement!.query(By.directive(OverviewStub));
    (overview.componentInstance as OverviewStub).opened.emit({ group: 'LOST' });
    harness.detectChanges();
    expect(root.querySelector('app-campaign-customers-tab')?.textContent).toContain('LOST');

    button(root, 'Khách hàng và công việc')!.click();
    harness.detectChanges();
    expect(root.querySelector('app-campaign-customers-tab')?.textContent).not.toContain('LOST');
  });

  it('opens the allocation from the overview and reloads afterwards', async () => {
    const { harness, root } = await open();
    const overview = harness.routeDebugElement!.query(By.directive(OverviewStub));
    (overview.componentInstance as OverviewStub).allocate.emit();
    harness.detectChanges();

    const modal = harness.routeDebugElement!.query(By.directive(AllocateModalStub));
    expect((modal.componentInstance as AllocateModalStub).unassigned).toBe(6);
    (modal.componentInstance as AllocateModalStub).allocated.emit();
    harness.detectChanges();
    expect(root.querySelector('app-campaign-customer-allocate-modal')).toBeNull();
    expect(api.detail).toHaveBeenCalledTimes(2);
  });

  it('says when a campaign is overdue and how it ended', async () => {
    api.detail.and.returnValue(of(detail({ metrics: { ...detail().metrics, daysLeft: -3 } })));
    const { harness, component, root } = await open();
    expect(root.querySelector('.is-warning')?.textContent).toContain('Quá hạn 3 ngày');

    api.detail.and.returnValue(
      of(detail({ status: 'CANCELLED', endedAt: '2026-11-02T03:00:00Z', endReason: 'Hết vốn' })),
    );
    component['reload'].next();
    harness.detectChanges();
    expect(root.querySelector('.is-warning')).toBeNull();
    expect(root.querySelector('.notice')?.textContent).toContain('Đã hủy 02/11/2026');
    expect(root.querySelector('.notice')?.textContent).toContain('Hết vốn');
  });
});
