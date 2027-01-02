import { TestBed } from '@angular/core/testing';
import { CampaignCustomerSummary } from '../../core/campaign-customer.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignGroupsChartComponent } from './campaign-groups-chart.component';

const summary = (overrides: Partial<CampaignCustomerSummary> = {}): CampaignCustomerSummary => ({
  total: 12,
  unassigned: 2,
  byStatus: [],
  byLostReason: [
    { status: 'OTHER', count: 1 },
    { status: 'REFUSED', count: 2 },
  ],
  byAssignee: [],
  byGroup: [
    { status: 'AGREED', count: 7 },
    { status: 'LOST', count: 3 },
  ],
  ...overrides,
});

describe('CampaignGroupsChartComponent', () => {
  const render = (value: CampaignCustomerSummary) => {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(CampaignGroupsChartComponent);
    fixture.componentRef.setInput('summary', value);
    fixture.detectChanges();
    return { fixture, root: fixture.nativeElement as HTMLElement };
  };

  it('shares the assigned customers out over the five groups and opens one', () => {
    const { fixture, root } = render(summary());
    const opened: unknown[] = [];
    fixture.componentInstance.opened.subscribe((value) => opened.push(value));

    const groups = root.querySelectorAll<HTMLButtonElement>('.donut button');
    expect(groups.length).toBe(5);
    expect(root.querySelector('.total')?.textContent).toBe('10');
    expect(groups[3].textContent).toContain('70%');
    groups[3].click();
    const reasons = root.querySelectorAll<HTMLButtonElement>('.reasons button');
    expect(reasons[0].querySelector('b')?.textContent).toBe('2');
    reasons[0].click();
    expect(opened).toEqual([{ group: 'AGREED' }, { lostReason: 'REFUSED' }]);
  });

  it('draws a full circle when one group holds everyone', () => {
    const { root } = render(
      summary({ byGroup: [{ status: 'AGREED', count: 10 }], byLostReason: [] }),
    );

    expect(root.querySelector('circle.is-AGREED')).not.toBeNull();
    expect(root.querySelectorAll('path').length).toBe(0);
    expect(root.textContent).toContain('Chưa có khách nào không thành công');
  });
});
