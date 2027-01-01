import { TestBed } from '@angular/core/testing';
import { CampaignDetail } from '../../core/campaign.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignPlanInfoComponent } from './campaign-plan-info.component';

const person = (employeeId: string) => ({ employeeId, fullName: employeeId });
const plan = {
  id: 'c1',
  code: 'CMP-1',
  description: null,
  startDate: '2027-02-01',
  endDate: '2027-02-28',
  businessObjective: { name: 'Tăng trưởng' },
  workTypes: [{ name: 'Mở tài khoản' }],
  participants: [person('An'), person('Bình'), person('Chi')],
  metrics: { customerTotal: 100, daysLeft: 41 },
  updatedAt: '2027-01-10T03:00:00Z',
  targetUnit: 'TK',
  targetValue: 60,
  ownerDepartmentName: 'Phòng Khách hàng',
  createdByName: 'Trần Quản Lý',
} as unknown as CampaignDetail;

describe('CampaignPlanInfoComponent', () => {
  const open = (overrides: Partial<CampaignDetail> = {}) => {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(CampaignPlanInfoComponent);
    fixture.componentRef.setInput('campaign', { ...plan, ...overrides });
    fixture.detectChanges();
    return { fixture, root: fixture.nativeElement as HTMLElement };
  };

  it('shows the figures to decide by, with the averages per person', () => {
    const { fixture, root } = open();
    const shown = jasmine.createSpy('showCustomers');
    fixture.componentInstance.showCustomers.subscribe(shown);

    const [target, period, people, customers] = [...root.querySelectorAll('.key > div')].map(
      (item) => item.textContent,
    );
    expect(target).toContain('Mở tài khoản · bình quân 20 tài khoản/người');
    expect(period).toMatch(/28\s+ngày/);
    expect(period).toContain('bắt đầu sau 14 ngày');
    expect(people).toContain('bình quân 33,3 khách/người');
    expect(customers).toMatch(/100\s+khách/);
    expect(root.querySelector('.more')?.textContent).toContain('Trần Quản Lý');

    root.querySelector('button')!.click();
    expect(shown).toHaveBeenCalledTimes(1);
  });

  it('says what is missing and hides the customer list when there is none', () => {
    const { root } = open({
      targetValue: null,
      metrics: { ...plan.metrics, customerTotal: 0, daysLeft: 20 },
    });

    expect(root.querySelector('.key')?.textContent).toContain('Chưa đặt');
    expect(root.textContent).not.toContain('bắt đầu sau');
    expect(root.querySelector('button')).toBeNull();
  });
});
