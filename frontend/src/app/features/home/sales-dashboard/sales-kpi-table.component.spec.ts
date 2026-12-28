import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { SalesScope } from '../../../core/sales-dashboard.models';
import { salesDashboard, salesKpi } from './sales-dashboard-fixtures.spec';
import { SalesKpiTableComponent } from './sales-kpi-table.component';

describe('SalesKpiTableComponent', () => {
  function setup(view: SalesScope) {
    const fixture = TestBed.createComponent(SalesKpiTableComponent);
    fixture.componentRef.setInput('dashboard', salesDashboard);
    fixture.componentRef.setInput('view', view);
    // The dashboard owns the filter; mirror it like the parent binding does.
    fixture.componentInstance.filterChanged.subscribe((filter) => {
      fixture.componentRef.setInput('filter', filter);
      fixture.detectChanges();
    });
    fixture.detectChanges();
    return {
      fixture,
      host: fixture.nativeElement as HTMLElement,
      text: TestBed.inject(I18nService).localization.salesDashboard,
    };
  }

  it('shows attention KPIs by weight and name, and toggles all rows on and off', () => {
    const month = salesDashboard.scopes[0];
    const view = {
      ...month,
      kpis: [
        ...month.kpis,
        { ...salesKpi, name: 'Zeta', kpiId: 'zeta', weight: 50 },
        { ...salesKpi, name: 'Alpha', kpiId: 'alpha', weight: 50, status: 'SLOW' as const },
        { ...salesKpi, name: 'Missing weight', kpiId: 'no-weight', weight: null },
      ],
    };
    const { fixture, host, text } = setup(view);
    const names = () =>
      Array.from(host.querySelectorAll('.kpi-name'), (button) => button.textContent?.trim());
    const toggle = host.querySelector<HTMLButtonElement>('.panel-header > button')!;
    expect(names()).toEqual(['Alpha', 'Zeta', 'New deposits', 'Missing weight']);
    expect(toggle.textContent).toContain(text.showAllKpis.replace('{count}', '5'));
    toggle.click();
    fixture.detectChanges();
    expect(names()).toContain('Credit cards');
    expect(toggle.textContent).toContain(text.attentionOnly);
    toggle.click();
    fixture.detectChanges();
    expect(names()).not.toContain('Credit cards');
  });

  it('uses the selected scope status, shows positive empty copy, and keeps the toggle available', () => {
    const { fixture, host, text } = setup(salesDashboard.scopes[0]);
    const changed = jasmine.createSpy('changed');
    fixture.componentInstance.scopeChanged.subscribe(changed);
    const buttons = host.querySelectorAll<HTMLButtonElement>('.scopes button');
    expect(buttons[2].getAttribute('aria-pressed')).toBe('true');
    buttons[1].click();
    expect(changed).toHaveBeenCalledWith('WEEK');
    fixture.componentRef.setInput('view', salesDashboard.scopes[1]);
    fixture.detectChanges();
    expect(host.textContent).toContain(text.referenceNote);
    expect(host.textContent).toContain(text.noAttention);
    expect(host.querySelector('.kpi-name')).toBeNull();
    host.querySelector<HTMLButtonElement>('.panel-header > button')!.click();
    fixture.detectChanges();
    expect(host.querySelector('.kpi-name')?.textContent).toContain('New deposits');
  });

  it('rounds prorated VND targets to whole dong', () => {
    const { host } = setup({
      ...salesDashboard.scopes[1],
      kpis: [{ ...salesKpi, unit: 'VND', actual: 70_000_000, target: 21_739_130.43 }],
    });
    host.querySelector<HTMLButtonElement>('.panel-header > button')?.click();
    const cells = host.querySelectorAll('tbody td');
    expect(cells[0].textContent).toContain('70.000.000 VND');
    expect(cells[1].textContent).toContain('21.739.130 VND');
  });

  it('keeps the percent sign on both sides of a threshold', () => {
    const { host } = setup({
      ...salesDashboard.scopes[0],
      kpis: [
        {
          ...salesKpi,
          aggregationType: 'AVG',
          direction: 'LOWER_BETTER',
          unit: '%',
          actual: 2.7,
          target: 2,
          status: 'AT_RISK',
        },
      ],
    });
    const cells = host.querySelectorAll('tbody td');
    expect([cells[0].textContent?.trim(), cells[1].textContent?.trim()]).toEqual([
      '2,7%',
      '≤ 2,0%',
    ]);
  });

  it('shows lower-is-better KPIs against the threshold with the excess, without progress', () => {
    const { host, text } = setup({
      ...salesDashboard.scopes[0],
      kpis: [
        {
          ...salesKpi,
          direction: 'LOWER_BETTER',
          unit: 'cards',
          actual: 12,
          target: 10,
          gap: 2,
          adherenceRate: null,
        },
      ],
    });
    const cells = host.querySelectorAll('tbody td');
    expect(host.querySelectorAll('thead th').length).toBe(6);
    expect(cells[0].textContent?.trim()).toBe('12 cards');
    expect(cells[1].textContent?.trim()).toBe('≤ 10 cards');
    expect(cells[2].textContent?.trim()).toBe('—');
    expect(cells[3].textContent?.trim()).toBe(text.gapOver.replace('{value}', '2 cards'));
    const partial = cells[4].querySelector('[aria-describedby]')!;
    const tooltip = host.querySelector('#' + partial.getAttribute('aria-describedby'));
    expect(tooltip?.textContent).toContain('Core Banking');
    expect(tooltip?.textContent).toContain('14/12/2026');
    expect(host.querySelector('details')).toBeNull();
  });

  it('shows an unassigned KPI without the expected rate or progress bar', () => {
    const { fixture, host } = setup({
      ...salesDashboard.scopes[0],
      kpis: [
        {
          ...salesKpi,
          status: 'NO_TARGET',
          target: 0,
          actual: null,
          achievementRate: null,
          gap: null,
          adherenceRate: null,
        },
      ],
    });
    host.querySelector<HTMLButtonElement>('.panel-header > button')!.click();
    fixture.detectChanges();
    const cell = host.querySelectorAll('tbody td')[2];
    expect(cell.querySelector('.progress')).toBeNull();
    expect(cell.textContent?.trim()).toBe('—');
  });

  it('compares the closed result with the expected value, and explains an unclassified KPI', () => {
    const { host, text } = setup({
      ...salesDashboard.scopes[0],
      kpis: [
        { ...salesKpi, kpiId: 'volume', name: 'A' },
        {
          ...salesKpi,
          kpiId: 'balance',
          name: 'B',
          aggregationType: 'BALANCE',
          adherenceRate: 88,
          isLowSample: true,
        },
      ],
    });
    const rows = host.querySelectorAll('tbody tr');
    expect(rows[0].querySelectorAll('td')[2].textContent).toContain('36,7% / 47,8%');
    expect(rows[1].querySelectorAll('td')[2].textContent?.trim()).toBe(
      text.adherenceShort.replace('{rate}', '88,0%'),
    );
    expect(rows[1].textContent).toContain(text.lowSample);
    expect(host.querySelector('.table-note')?.textContent).toContain('15/12/2026');
  });

  it('states why a KPI is not classified', () => {
    const { fixture, host, text } = setup({
      ...salesDashboard.scopes[2],
      kpis: [{ ...salesKpi, status: 'UNCLASSIFIED', statusReason: 'NO_CLOSED_DAY' }],
    });
    fixture.componentRef.setInput('filter', 'ALL');
    fixture.detectChanges();
    expect(host.querySelector('tbody')?.textContent).toContain(text.statusReason.NO_CLOSED_DAY);
    expect(host.querySelector('.table-note')?.textContent).toContain(text.noClosedDay);
  });

  it('words the gap by direction, in percentage points for % KPIs, and marks a met threshold', () => {
    const ratio = {
      ...salesKpi,
      aggregationType: 'RATIO' as const,
      unit: '%',
      actual: 24,
      target: 25,
    };
    const { host, text } = setup({
      ...salesDashboard.scopes[0],
      kpis: [
        { ...ratio, kpiId: 'short', name: 'A', gap: 1 },
        { ...ratio, kpiId: 'over', name: 'B', direction: 'LOWER_BETTER', gap: 0.7 },
        { ...ratio, kpiId: 'off', name: 'C', direction: 'ON_TARGET', gap: 0.5 },
        { ...ratio, kpiId: 'met', name: 'D', gap: 0 },
        { ...ratio, kpiId: 'none', name: 'E', gap: null },
      ],
    });
    const gaps = Array.from(host.querySelectorAll('tbody tr'), (row) =>
      row.querySelectorAll('td')[3].textContent?.trim(),
    );
    const points = (value: string) => text.percentPoints.replace('{value}', value);
    expect(gaps).toEqual([
      text.gapShort.replace('{value}', points('1')),
      text.gapOver.replace('{value}', points('0,7')),
      text.gapOff.replace('{value}', points('0,5')),
      text.gapMet,
      '—',
    ]);
  });

  it('titles the table with the month instead of the period code and explains the empty progress cells', () => {
    const { host, text } = setup(salesDashboard.scopes[0]);
    expect(host.querySelector('h2')?.textContent).toContain(
      text.monthLabel.replace('{month}', '12/2026'),
    );
    expect(host.querySelector('h2')?.textContent).not.toContain('2026-12');
    expect(host.querySelector('.table-note')?.textContent).toContain(text.progressNote);
    // The month scope names the evaluation month and says separately that the period is not closed yet.
    expect(host.querySelector('.table-note')?.textContent).toContain(text.basis.MONTH);
    expect(host.querySelector('.table-note')?.textContent).toContain(text.periodOpen);
  });

  it('shows one picked status with a chip and its count, and clears to every KPI', () => {
    const month = salesDashboard.scopes[0];
    const { fixture, host, text } = setup({
      ...month,
      kpis: [...month.kpis, { ...salesKpi, kpiId: 'met', name: 'Met one', status: 'MET' }],
    });
    fixture.componentRef.setInput('filter', 'MET');
    fixture.detectChanges();
    const names = () =>
      Array.from(host.querySelectorAll('.kpi-name'), (button) => button.textContent?.trim());
    expect(names()).toEqual(['Met one']);
    expect(host.querySelector('.filter-chip')?.textContent).toContain(
      text.statusFilter.replace('{status}', text.status.MET).replace('{count}', '1'),
    );
    host.querySelector<HTMLButtonElement>('.filter-chip button')!.click();
    expect(names().length).toBe(month.kpis.length + 1);
    expect(host.querySelector('.filter-chip')).toBeNull();
  });

  it('keeps VND under 1 tỷ in full and uses the shared billion format from 1 tỷ (GB-1058)', () => {
    const { host } = setup({
      ...salesDashboard.scopes[0],
      kpis: [15_129_728, 999_999_999, 1_000_000_000].map((actual, index) => ({
        ...salesKpi,
        kpiId: String(index),
        name: String(index),
        unit: 'VND',
        actual,
      })),
    });
    const actuals = Array.from(host.querySelectorAll('tbody tr'), (row) =>
      row.querySelectorAll('td')[0].textContent?.trim(),
    );
    expect(actuals).toEqual(['15.129.728 VND', '999.999.999 VND', '1 tỷ']);
  });

  it('marks the figures final only when the period is closed', () => {
    const fixture = TestBed.createComponent(SalesKpiTableComponent);
    fixture.componentRef.setInput('dashboard', {
      ...salesDashboard,
      period: { ...salesDashboard.period, isClosed: true },
    });
    fixture.componentRef.setInput('view', salesDashboard.scopes[0]);
    fixture.detectChanges();
    const text = TestBed.inject(I18nService).localization.salesDashboard;
    const note = (fixture.nativeElement as HTMLElement).querySelector('.table-note')?.textContent;
    expect(note).toContain(text.periodClosed);
    expect(note).not.toContain(text.periodOpen);
  });
});
