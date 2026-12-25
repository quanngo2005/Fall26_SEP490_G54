import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, Subject, throwError } from 'rxjs';
import { I18nService } from '../../../core/i18n/i18n.service';
import { SalesDashboard } from '../../../core/sales-dashboard.models';
import { SalesDashboardService } from '../../../core/sales-dashboard.service';
import { KPI_ID, MONTH_ID, salesDashboard, salesKpiDetail } from './sales-dashboard-fixtures.spec';
import { SalesDashboardComponent } from './sales-dashboard.component';

describe('SalesDashboardComponent', () => {
  let fixture: ComponentFixture<SalesDashboardComponent>;
  let service: jasmine.SpyObj<SalesDashboardService>;
  let host: HTMLElement;

  beforeEach(() => {
    service = jasmine.createSpyObj<SalesDashboardService>('SalesDashboardService', [
      'get',
      'getKpi',
      'export',
    ]);
    service.get.and.returnValue(of(salesDashboard));
    service.getKpi.and.returnValue(of(salesKpiDetail));
    TestBed.configureTestingModule({
      imports: [SalesDashboardComponent],
      providers: [provideRouter([]), { provide: SalesDashboardService, useValue: service }],
    });
    fixture = TestBed.createComponent(SalesDashboardComponent);
    host = fixture.nativeElement;
  });

  it('names the risk card after the final result once the month is over', () => {
    service.get.and.returnValue(
      of({
        ...salesDashboard,
        overview: { ...salesDashboard.overview, isPeriodEnded: true, slowKpiCount: 0 },
      }),
    );
    fixture = TestBed.createComponent(SalesDashboardComponent);
    fixture.detectChanges();
    const text = TestBed.inject(I18nService).localization.salesDashboard;
    const overview = (fixture.nativeElement as HTMLElement).querySelector('.overview')!;
    expect(overview.textContent).toContain(text.riskCardEnded);
    expect(overview.textContent).not.toContain(text.noSlow);
  });

  it('renders loading, monthly overview, Vietnamese formats and live language changes', () => {
    const pending = new Subject<SalesDashboard>();
    service.get.and.returnValue(pending);
    // The dashboard starts reading at construction.
    fixture = TestBed.createComponent(SalesDashboardComponent);
    host = fixture.nativeElement;
    const i18n = TestBed.inject(I18nService);
    const previous = i18n.currentLanguage();
    try {
      i18n.setLanguage('vi');
      fixture.detectChanges();
      expect(host.querySelector('[aria-busy="true"]')).not.toBeNull();
      pending.next(salesDashboard);
      fixture.detectChanges();
      expect(host.textContent).toContain('Dashboard của tôi');
      expect(host.textContent).toContain('Phạm Thu Trang');
      expect(host.textContent).toContain('Hòa Lạc');
      expect(host.textContent).toContain('16/12/2026');
      expect(host.textContent).toContain('41,3%');
      expect(host.textContent).toContain('−9,3 điểm %');
      expect(host.textContent).toContain('Đến hết 15/12/2026: 38,5% · kỳ vọng 47,8%');
      expect(host.textContent).toContain('3 tỷ');
      const tooltip = host.querySelector('#sales-business-partial')!;
      expect(tooltip.textContent).toContain('Core Banking');
      expect(tooltip.textContent).toContain('14/12/2026');
      expect(
        host.querySelector('[aria-describedby="sales-business-partial"]')?.textContent,
      ).toContain('Tạm tính');
      expect(host.textContent).toContain('Không có KPI hơi chậm');
      expect(host.textContent).toContain('6 đang chờ phản hồi');
      expect(host.querySelector('.metric.alert .alert-icon')).not.toBeNull();
      expect(host.querySelector('.metric strong small')?.textContent).toContain(
        '/ 2 KPI đang đánh giá',
      );
      expect(host.querySelector('.scope-note')?.textContent?.trim()).toBe(
        '0 chưa có dữ liệu · 0 chưa giao · 0 chưa phân loại',
      );
      const dates = host.querySelector('.dates')!;
      expect(dates.childElementCount).toBe(3);
      expect(dates.textContent).toContain('13/12/2026');
      i18n.setLanguage('en');
      fixture.detectChanges();
      expect(host.textContent).toContain('My dashboard');
      expect(host.textContent).toContain('At risk');
      expect(host.textContent).toContain('16/12/2026');
    } finally {
      i18n.setLanguage(previous);
    }
  });

  it('exports the shown period and reports a failed export without leaving the dashboard', () => {
    const blob = new Blob(['xlsx']);
    service.export.and.returnValues(
      of(blob),
      throwError(() => new HttpErrorResponse({ status: 500 })),
    );
    spyOn(URL, 'createObjectURL').and.returnValue('blob:report');
    const click = spyOn(HTMLAnchorElement.prototype, 'click');
    fixture.detectChanges();
    const button = host.querySelector<HTMLButtonElement>('.titlebar button')!;
    button.click();
    fixture.detectChanges();
    expect(service.export).toHaveBeenCalledWith(salesDashboard.period.id);
    expect(URL.createObjectURL).toHaveBeenCalledWith(blob);
    expect(click).toHaveBeenCalledTimes(1);
    expect(host.querySelector('.export-error')).toBeNull();
    button.click();
    fixture.detectChanges();
    expect(host.querySelector('.export-error')?.getAttribute('role')).toBe('alert');
    expect(button.disabled).toBeFalse();
    expect(host.querySelector('h1')).not.toBeNull();
  });

  it('explains the business rate with counted and excluded KPIs', () => {
    fixture.detectChanges();
    const text = TestBed.inject(I18nService).localization.salesDashboard;
    const trigger = host.querySelector<HTMLButtonElement>('.formula-trigger')!;
    const formula = host.querySelector<HTMLElement>('#sales-formula')!;
    // A popover overlays the page, so opening it never stretches the overview cards.
    expect(trigger.getAttribute('popovertarget')).toBe('sales-formula');
    expect(formula.hasAttribute('popover')).toBeTrue();
    expect(formula.querySelector('h2')?.textContent).toContain(text.formula);
    trigger.click();
    expect(formula.matches(':popover-open')).toBeTrue();
    formula.hidePopover();
    const lines = formula.querySelectorAll('li');
    expect(lines.length).toBe(2);
    expect(lines[0].textContent).toContain('Tiền gửi có kỳ hạn');
    expect(lines[0].textContent).toContain('100,0%');
    expect(lines[1].textContent).toContain(text.excluded.NOT_VOLUME);
  });

  it('shows a non-403 error with the trace and retries the same read', () => {
    service.get.and.returnValues(
      throwError(() => new HttpErrorResponse({ status: 500, error: { traceId: 'request-123' } })),
      of(salesDashboard),
    );
    fixture = TestBed.createComponent(SalesDashboardComponent);
    host = fixture.nativeElement;
    fixture.detectChanges();
    expect(host.querySelector('[role="alert"]')?.textContent).toContain('request-123');
    host.querySelector<HTMLButtonElement>('[role="alert"] button')?.click();
    fixture.detectChanges();
    expect(host.querySelector('[role="alert"]')).toBeNull();
    expect(host.querySelector('h1')).not.toBeNull();
  });

  it('scrolls overview cards to their blocks without changing scope or visibility', () => {
    fixture.detectChanges();
    const cards = host.querySelectorAll<HTMLButtonElement>('button.metric');
    const works = host.querySelector<HTMLElement>('app-sales-activity')!.parentElement!;
    const table = host.querySelector<HTMLElement>('app-sales-kpi-table')!.parentElement!;
    const requests = host.querySelector<HTMLElement>('.requests')!;
    const scrollToWorks = spyOn(works, 'scrollIntoView');
    const scrollToTable = spyOn(table, 'scrollIntoView');
    const scrollToRequests = spyOn(requests, 'scrollIntoView');
    const week = host.querySelectorAll<HTMLButtonElement>('.scopes button')[1];
    week.click();
    fixture.detectChanges();

    cards[0].click();
    host.querySelector<HTMLButtonElement>('.metric-trigger')!.click();
    cards[1].click();
    fixture.detectChanges();
    expect(scrollToTable).toHaveBeenCalledTimes(1);
    expect(scrollToWorks).toHaveBeenCalledTimes(1);
    expect(scrollToRequests).toHaveBeenCalledTimes(1);
    expect(week.getAttribute('aria-pressed')).toBe('true');
    const list = host.querySelector('app-sales-activity ul')!;
    expect(list.textContent).toContain('Renew deposit');
    expect(list.textContent).not.toContain('Issue card');
    const due = host.querySelector<HTMLButtonElement>('.due-trigger')!;
    due.click();
    fixture.detectChanges();
    expect(due.getAttribute('aria-pressed')).toBe('true');
    expect(list.textContent).toContain('Issue card');
    expect(list.textContent).not.toContain('Renew deposit');
    host.querySelector<HTMLButtonElement>('.active-filter button')!.click();
    fixture.detectChanges();
    expect(list.textContent).toContain('Issue card');
    expect(list.textContent).toContain('Renew deposit');
    expect(host.querySelector('.active-filter')).toBeNull();
    due.click();
    fixture.detectChanges();
    due.click();
    fixture.detectChanges();
    expect(due.getAttribute('aria-pressed')).toBe('false');
  });

  it('opens a KPI from its name or alert and restores focus on Escape', async () => {
    fixture.detectChanges();
    for (const selector of ['.kpi-name', 'app-sales-priority button']) {
      const opener = host.querySelector<HTMLButtonElement>(selector)!;
      spyOn(opener, 'focus').and.callThrough();
      opener.click();
      fixture.detectChanges();
      await fixture.whenStable();
      expect(host.querySelector('app-sales-kpi-drawer [role="dialog"]')?.textContent).toContain(
        'W-001',
      );
      expect(service.getKpi).toHaveBeenCalledWith(KPI_ID, MONTH_ID);
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', cancelable: true }));
      fixture.detectChanges();
      expect(host.querySelector('app-sales-kpi-drawer')).toBeNull();
      expect(opener.focus).toHaveBeenCalled();
    }
  });

  it('shows "not enough data" instead of a ratio when no KPI can be evaluated', () => {
    service.get.and.returnValue(
      of({
        ...salesDashboard,
        overview: {
          ...salesDashboard.overview,
          atRiskKpiCount: 0,
          evaluatedKpiCount: 0,
          noDataKpiCount: 2,
          noTargetKpiCount: 1,
        },
      }),
    );
    fixture = TestBed.createComponent(SalesDashboardComponent);
    host = fixture.nativeElement;
    fixture.detectChanges();
    const text = TestBed.inject(I18nService).localization.salesDashboard;
    const card = host.querySelector('.overview button.metric')!;
    expect(card.querySelector('.no-evaluation')?.textContent?.trim()).toBe(text.notEnoughData);
    expect(card.querySelector('strong')).toBeNull();
    expect(card.textContent).not.toMatch(/NaN|Infinity|0%/);
    expect(card.querySelector('.scope-note')?.textContent?.trim()).toBe(
      text.kpiScope
        .replace('{noData}', '2')
        .replace('{unassigned}', '1')
        .replace('{unclassified}', '0'),
    );
  });

  it('filters the month table by a picked status and keeps the cards', () => {
    fixture.detectChanges();
    const table = () => host.querySelector('app-sales-kpi-table')!;
    host.querySelectorAll<HTMLButtonElement>('app-sales-kpi-table .scopes button')[1].click();
    fixture.detectChanges();
    const onTrack = Array.from(host.querySelectorAll<HTMLButtonElement>('.summary button')).find(
      (button) =>
        button.textContent?.includes('Đúng tiến độ') || button.textContent?.includes('On track'),
    )!;
    onTrack.click();
    fixture.detectChanges();
    expect(onTrack.getAttribute('aria-pressed')).toBe('true');
    expect(table().querySelector('.scopes button[aria-pressed="true"]')?.textContent?.trim()).toBe(
      TestBed.inject(I18nService).localization.salesDashboard.scope.MONTH,
    );
    expect(table().querySelectorAll('tbody .kpi-name').length).toBe(1);
    expect(table().querySelector('.filter-chip')).not.toBeNull();
    // Statuses with no KPI cannot be picked.
    expect(host.querySelectorAll('.summary button').length).toBe(2);
    expect(host.querySelector('.metric strong')?.textContent).toContain('1');
  });
});
