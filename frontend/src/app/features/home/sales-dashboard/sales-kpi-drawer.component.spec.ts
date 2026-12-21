import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { SalesKpi } from '../../../core/sales-dashboard.models';
import { SalesDashboardService } from '../../../core/sales-dashboard.service';
import { salesDashboard, salesKpi, salesKpiDetail } from './sales-dashboard-fixtures.spec';
import { SalesKpiDrawerComponent } from './sales-kpi-drawer.component';

describe('SalesKpiDrawerComponent', () => {
  let api: jasmine.SpyObj<SalesDashboardService>;

  beforeEach(() => {
    api = jasmine.createSpyObj<SalesDashboardService>('SalesDashboardService', ['getKpi']);
    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: SalesDashboardService, useValue: api }],
    });
  });

  function setup(kpi: SalesKpi) {
    const fixture = TestBed.createComponent(SalesKpiDrawerComponent);
    fixture.componentRef.setInput('kpi', kpi);
    fixture.componentRef.setInput('view', salesDashboard.scopes[1]);
    fixture.componentRef.setInput('dashboard', salesDashboard);
    fixture.detectChanges();
    return { fixture, host: fixture.nativeElement as HTMLElement };
  }

  it('renders the current scope summary and monthly results with navigation and a close control', () => {
    api.getKpi.and.returnValue(of(salesKpiDetail));
    const { fixture, host } = setup(salesDashboard.scopes[1].kpis[0]);
    expect(host.querySelector('[role="dialog"]')?.getAttribute('aria-label')).toBe('New deposits');
    expect(host.querySelector('.stats')?.textContent).toContain('650');
    const summaryLinks = host.querySelectorAll<HTMLAnchorElement>('.stats a[href="/submissions"]');
    expect(summaryLinks.length).toBe(2);
    expect(summaryLinks[0].closest('div')?.querySelector('dd')?.textContent?.trim()).toBe('4');
    expect(summaryLinks[0].closest('div')?.textContent).toContain('500.000.000 VND');
    expect(summaryLinks[1].closest('div')?.querySelector('dd')?.textContent?.trim()).toBe('1');
    expect(summaryLinks[1].closest('div')?.textContent).toContain('200.000.000 VND');
    expect(host.querySelector('details ul')?.childElementCount).toBe(6);
    expect(host.querySelector('table a[href="/submissions"]')?.textContent).toContain('W-001');
    expect(host.querySelector('a[href="/my-work"]')?.textContent).toContain('(3)');
    const closed = jasmine.createSpy('closed');
    fixture.componentInstance.closed.subscribe(closed);
    host.querySelector<HTMLButtonElement>('.drawer-close')?.click();
    expect(closed).toHaveBeenCalledTimes(1);
  });

  it('shows a detail error with trace ID and retries to display service feedback', () => {
    api.getKpi.and.returnValues(
      throwError(() => new HttpErrorResponse({ status: 404, error: { traceId: 'detail-404' } })),
      of({
        ...salesKpiDetail,
        results: [],
        feedback: [
          {
            ratingDate: '2026-12-14',
            score: 3,
            transactionCode: '88412093',
            comment: 'Clear explanation',
          },
        ],
      }),
    );
    const { fixture, host } = setup({
      ...salesKpi,
      source: 'SERVICE_RATING',
      unit: 'điểm',
      actual: 4.5,
      sampleCount: 4,
      ratingDistribution: [0, 0, 0, 2, 2],
    });
    expect(host.querySelector('.stats dd')?.textContent?.trim()).toBe('4,50');
    expect(
      Array.from(host.querySelectorAll<HTMLMeterElement>('.ratings meter'), (bar) => bar.value),
    ).toEqual([0, 0, 0, 2, 2]);
    expect(host.querySelector('.ratings meter')?.hasAttribute('aria-label')).toBeTrue();
    expect(host.querySelector('[role="alert"]')?.textContent).toContain('detail-404');
    host.querySelector<HTMLButtonElement>('[role="alert"] button')?.click();
    fixture.detectChanges();
    expect(host.querySelector('table')?.textContent).toContain('14/12/2026');
    expect(host.querySelector('table')?.textContent).toContain('88412093');
    expect(host.querySelector('table')?.textContent).toContain('Clear explanation');
    expect(host.querySelector('table a[href="/submissions"]')).toBeNull();
  });
});
