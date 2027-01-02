import { TestBed } from '@angular/core/testing';
import { CustomerAssigneeSummary } from '../../core/campaign-customer.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignStaffChartComponent } from './campaign-staff-chart.component';

const person = (overrides: Partial<CustomerAssigneeSummary> = {}): CustomerAssigneeSummary => ({
  employeeId: 'e1',
  employeeCode: 'NV-1',
  employeeName: 'Phạm Thu Hà',
  assigned: 10,
  handled: 8,
  closed: 4,
  departmentId: 'd1',
  departmentName: 'KHCN',
  reached: 6,
  confirmed: 3,
  appointmentLate: 2,
  unattended: 0,
  ...overrides,
});

describe('CampaignStaffChartComponent', () => {
  it('puts the lowest reach first and opens the customers of an employee', () => {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(CampaignStaffChartComponent);
    fixture.componentRef.setInput('rows', [
      person(),
      person({ employeeId: 'e2', employeeName: 'Lê An', assigned: 4, reached: 1, confirmed: 0 }),
    ]);
    let opened = '';
    fixture.componentInstance.opened.subscribe((id) => (opened = id));
    fixture.detectChanges();

    const columns = (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>(
      '.columns button',
    );
    expect(columns[0].textContent).toContain('Lê An');
    expect(columns[0].textContent).toContain('25%');
    expect(columns[1].textContent).toContain('60%');
    expect(columns[1].textContent).toContain('30%');
    columns[1].click();
    expect(opened).toBe('e1');
  });
});
