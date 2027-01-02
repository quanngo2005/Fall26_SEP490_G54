import { TestBed } from '@angular/core/testing';
import { CampaignWeeklyProgress } from '../../core/campaign.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignWeeklyChartComponent } from './campaign-weekly-chart.component';

const week = (from: string, to: string, reached: number, agreed: number) => ({
  from,
  to,
  contacts: 0,
  handled: 0,
  agreed,
  timeElapsedPercent: 0,
  reached,
});

describe('CampaignWeeklyChartComponent', () => {
  const render = (weeks: CampaignWeeklyProgress['weeks']) => {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(CampaignWeeklyChartComponent);
    fixture.componentRef.setInput('progress', {
      customerTotal: 12,
      customersWithoutHistory: 1,
      customerAssigned: 10,
      weeks,
    });
    fixture.componentRef.setInput('agreed', 4);
    fixture.componentRef.setInput('reached', 7);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  };
  const rows = (root: HTMLElement) =>
    [...root.querySelectorAll('tbody tr')].map((row) =>
      [...row.querySelectorAll('td')].slice(1).map((cell) => cell.textContent),
    );

  it('stacks the layers to the assigned customers and ends on the counts of today', () => {
    const root = render([
      week('2026-10-01', '2026-10-07', 3, 1),
      week('2026-10-08', '2026-10-14', 6, 3),
    ]);

    expect(rows(root)).toEqual([
      ['1', '2', '7'],
      ['4', '3', '3'],
    ]);
    expect(root.querySelector('path')?.getAttribute('d')).toBe('M0 90L100 60L100 100L0 100Z');
  });

  it('draws one week as a flat band and nothing before the first week', () => {
    const root = render([week('2026-10-01', '2026-10-03', 3, 1)]);
    expect(root.querySelector('path')?.getAttribute('d')).toBe('M0 60L100 60L100 100L0 100Z');

    TestBed.resetTestingModule();
    expect(render([]).querySelector('section')).toBeNull();
  });
});
