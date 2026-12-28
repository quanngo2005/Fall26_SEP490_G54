import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { I18nService } from '../../../core/i18n/i18n.service';
import { salesDashboard } from './sales-dashboard-fixtures.spec';
import { SalesInsightsComponent } from './sales-insights.component';

describe('SalesInsightsComponent', () => {
  function setup(dashboard = salesDashboard) {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(SalesInsightsComponent);
    fixture.componentRef.setInput('dashboard', dashboard);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('uses actual trend data, preserves null rates and links months to the targets page without other blocks', () => {
    const host = setup();
    expect(host.querySelectorAll('.column').length).toBe(2);
    expect(host.querySelectorAll('.bar').length).toBe(1);
    const emptySlot = host.querySelector('.column')!;
    expect(emptySlot.querySelector('.bar')).toBeNull();
    const noData = TestBed.inject(I18nService).localization.salesDashboard.unavailable;
    expect(emptySlot.querySelector('.rate')?.textContent).toBe(noData);
    expect(emptySlot.getAttribute('aria-label')).toContain(noData);
    expect(host.querySelector('.column')?.getAttribute('href')).toBe('/my-targets?year=2026');
    expect(host.querySelector('a[href="/notifications"], a[href="/my-campaigns"]')).toBeNull();
    expect(host.querySelector('.trend button, .trend ul')).toBeNull();
  });

  it('draws one 100% reference line and the expected rate only on the current month', () => {
    const host = setup();
    const columns = host.querySelectorAll('.column');
    expect(host.querySelectorAll('.reference').length).toBe(1);
    expect(columns[0].querySelector('.expected-mark')).toBeNull();
    expect(columns[1].querySelector('.expected-mark')).not.toBeNull();
    expect(Array.from(host.querySelectorAll('.tick'), (tick) => tick.textContent)).toEqual([
      '0%',
      '50%',
      '100%',
    ]);
  });

  it('explains each month against 100% when closed and against the expectation while running', () => {
    const host = setup();
    const text = TestBed.inject(I18nService).localization.salesDashboard;
    const current = host.querySelectorAll('.column')[1].getAttribute('title')!;
    expect(current).toContain(text.cumulativeTo.replace('{date}', '15/12/2026'));
    // The closed days (38,5%) are compared with the expectation, not the latest total.
    expect(current).toContain('38,5%');
    expect(current).toContain('−9,3');
    const closed = host.querySelectorAll('.column')[0].getAttribute('title')!;
    expect(closed).toContain(text.fullMonth);
    expect(closed).toContain(text.periodClosed);
    // The running month is never shown as closed.
    expect(current).toContain(text.periodOpen);
  });

  it('counts the month KPIs per status beside the trend', () => {
    const host = setup();
    const counts = Array.from(host.querySelectorAll('.summary strong'), (cell) => cell.textContent);
    expect(counts.length).toBe(6);
    const month = salesDashboard.scopes.find((scope) => scope.scope === 'MONTH')!;
    const total = counts.reduce((sum, count) => sum + Number(count), 0);
    expect(total).toBe(month.kpis.length);
  });

  it('adds the rarer statuses only when a KPI has them', () => {
    const [month, ...others] = salesDashboard.scopes;
    const [first, second] = month.kpis;
    const host = setup({
      ...salesDashboard,
      scopes: [
        {
          ...month,
          kpis: [
            { ...first, status: 'NOT_MET' },
            { ...second, status: 'UNCLASSIFIED' },
          ],
        },
        ...others,
      ],
    });
    const text = TestBed.inject(I18nService).localization.salesDashboard.status;
    const summary = host.querySelector('.summary')!;
    expect(summary.querySelectorAll('li').length).toBe(8);
    expect(summary.textContent).toContain(text.NOT_MET);
    expect(summary.textContent).toContain(text.UNCLASSIFIED);
    expect(summary.textContent).not.toContain(text.NOT_STARTED);
  });
});
