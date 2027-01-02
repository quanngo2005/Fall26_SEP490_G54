import { TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { CampaignDetail } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignOverviewComponent, CustomerPreset } from './campaign-overview.component';

const metrics = {
  customerTotal: 48,
  customerUnassigned: 6,
  customerAssigned: 40,
  customerHandled: 24,
  customerReached: 20,
  customerClosed: 10,
  customerVerified: 7,
  customerWaitingCore: 1,
  progressPercent: 50,
  timeElapsedPercent: 60,
  daysLeft: 12,
  completedWorksCount: 41,
  totalWorksCount: 96,
};
const department = (departmentId: string, departmentName: string, confirmed: number) => ({
  departmentId,
  departmentName,
  assigned: 20,
  reached: 10,
  closed: 5,
  confirmed,
  actualValue: 2e9,
});
const campaign = (overrides: object = {}) =>
  ({
    id: 'c1',
    status: 'RUNNING',
    endDate: '2099-11-30',
    workTypes: [{ name: 'Bán thẻ' }],
    businessObjective: { code: 'OBJ-1', name: 'Tăng trưởng' },
    description: '',
    targetUnit: 'VND',
    targetValue: 45e9,
    actualValue: 31.5e9,
    canManage: true,
    byDepartment: [department('d1', 'Phòng A', 2), department('d2', 'Phòng B', 8)],
    metrics,
    ...overrides,
  }) as CampaignDetail;

describe('CampaignOverviewComponent', () => {
  const customers = { list: jasmine.createSpy('list') };
  const campaigns = { weeklyProgress: jasmine.createSpy('weeklyProgress') };
  let opened: CustomerPreset[];

  const render = (value: CampaignDetail) => {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(CampaignOverviewComponent);
    fixture.componentRef.setInput('campaign', value);
    opened = [];
    fixture.componentInstance.opened.subscribe((preset) => opened.push(preset));
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const numbers = () => root.querySelector('.numbers')!.textContent!.replace(/\s+/g, ' ');
    return { fixture, root, numbers };
  };

  beforeEach(() => {
    const summary = { total: 46, unassigned: 6, byLostReason: [], byAssignee: [], byGroup: [] };
    customers.list.and.returnValue(of({ summary }));
    campaigns.weeklyProgress.and.returnValue(of({ customerAssigned: 40, weeks: [] }));
    TestBed.configureTestingModule({
      providers: [
        { provide: CampaignCustomerService, useValue: customers },
        { provide: CampaignService, useValue: campaigns },
      ],
    });
  });

  it('shows the four figures, pace included, and opens the customers waiting for Core', () => {
    const { root, numbers } = render(campaign());

    expect(numbers()).toContain('24/48 khách · 50%');
    expect(numbers()).toContain('Chậm 10 điểm');
    expect(numbers()).toContain('31,5/45 tỷ đồng');
    expect(numbers()).toContain('10 · 25%');
    expect(numbers()).toContain('chưa nộp mã 2');
    expect(numbers()).toContain('12 ngày');
    root.querySelector<HTMLButtonElement>('.numbers .link')!.click();
    expect(opened).toEqual([{ waitingCore: true }]);
  });

  it('compares departments by conversion, best first', () => {
    const { root } = render(campaign());

    const rows = root.querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('Phòng B');
    expect(rows[0].textContent).toContain('40%');
    rows[0].querySelector('button')!.click();
    expect(opened).toEqual([{ departmentId: 'd2' }]);
  });

  it('has no department part for a department manager', () => {
    const { root } = render(campaign({ byDepartment: null }));

    expect(root.textContent).not.toContain('So sánh các phòng');
  });

  it('offers the allocation only to who manages the campaign', () => {
    expect(render(campaign()).root.querySelector('.unassigned button')).not.toBeNull();
    const { root } = render(campaign({ canManage: false }));
    expect(root.querySelector('.unassigned')?.textContent).toContain('6 khách chưa phân bổ');
    expect(root.querySelector('.unassigned button')).toBeNull();
  });

  it('measures a campaign without customers by its works and hides the pace once ended', () => {
    const none = { ...metrics, customerTotal: 0, customerUnassigned: 0, customerAssigned: 0 };
    const { root, numbers } = render(
      campaign({ status: 'COMPLETED', metrics: none, targetValue: null }),
    );

    expect(numbers()).toContain('41/96 việc');
    expect(numbers()).not.toContain('Chậm');
    expect(numbers()).toContain('Chưa đặt chỉ tiêu');
    expect(root.textContent).toContain('Chưa có khách nào được phân bổ');
  });

  it('offers a retry when the figures do not load', () => {
    customers.list.and.returnValue(throwError(() => new Error('down')));
    const { fixture, root } = render(campaign());
    expect(root.querySelector('[role="alert"]')).not.toBeNull();

    customers.list.and.returnValue(
      of({ summary: { total: 46, unassigned: 6, byLostReason: [], byAssignee: [], byGroup: [] } }),
    );
    root.querySelector<HTMLButtonElement>('[role="alert"] button')!.click();
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();
  });
});
