import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { SalesKpi, SalesScope } from '../../../core/sales-dashboard.models';
import { KPI_ID, salesDashboard, salesKpi } from './sales-dashboard-fixtures.spec';
import { SalesPriorityComponent } from './sales-priority.component';

describe('SalesPriorityComponent', () => {
  function setup(month: SalesScope | undefined, priorityIds: string[] = []) {
    const fixture = TestBed.createComponent(SalesPriorityComponent);
    fixture.componentRef.setInput('month', month);
    fixture.componentRef.setInput('priorityIds', priorityIds);
    fixture.detectChanges();
    return {
      fixture,
      host: fixture.nativeElement as HTMLElement,
      text: TestBed.inject(I18nService).localization.salesDashboard,
    };
  }

  const actions = (host: HTMLElement) =>
    Array.from(host.querySelectorAll('li span.muted'), (item) => item.textContent?.trim());

  it('follows the API priority order, shows the top 3 and expands to the full list', () => {
    const kpis: SalesKpi[] = ['a', 'b', 'c', 'd'].map((id) => ({
      ...salesKpi,
      kpiId: id,
      name: id.toUpperCase(),
    }));
    const { fixture, host, text } = setup({ ...salesDashboard.scopes[0], kpis }, [
      'd',
      'b',
      'a',
      'c',
    ]);
    const names = () =>
      Array.from(host.querySelectorAll('li > button'), (button) => button.textContent?.trim());
    expect(names()).toEqual(['D', 'B', 'A']);
    const more = host.querySelector<HTMLButtonElement>('section > button')!;
    expect(more.textContent).toContain(text.allWorks.replace('{count}', '4'));
    more.click();
    fixture.detectChanges();
    expect(names()).toEqual(['D', 'B', 'A', 'C']);
    // Provisional figures keep their "Tạm tính" badge.
    expect(host.querySelectorAll('li app-status-badge').length).toBe(4);
  });

  it('states only the quantified step left for each KPI and opens the KPI', () => {
    const { fixture, host, text } = setup(
      {
        ...salesDashboard.scopes[0],
        kpis: [
          { ...salesKpi, unit: 'VND', gap: 136_167_555, requiredDailyPace: 15_129_728 },
          {
            ...salesKpi,
            kpiId: 'rate',
            aggregationType: 'AVG',
            unit: '%',
            direction: 'LOWER_BETTER',
            gap: 0.7,
            requiredDailyPace: null,
          },
          { ...salesKpi, kpiId: 'count', unit: 'KH', gap: 1, requiredDailyPace: 0.11 },
        ],
      },
      [KPI_ID, 'rate', 'count'],
    );
    const [money, rate, count] = actions(host);
    expect(money).toBe(
      `${text.needMore.replace('{value}', '136.167.555 VND')} · ${text.paceAction.replace('{value}', '15.129.728 VND')}`,
    );
    expect(rate).toBe(
      text.needLess.replace('{value}', text.percentPoints.replace('{value}', '0,7')),
    );
    // A pace below one customer a day is not shown.
    expect(count).toBe(text.needMore.replace('{value}', '1 KH'));
    const selections = jasmine.createSpy('selections');
    fixture.componentInstance.kpiOpened.subscribe(selections);
    const opener = host.querySelector<HTMLButtonElement>('li > button')!;
    opener.click();
    expect(selections).toHaveBeenCalledOnceWith({ kpiId: KPI_ID, opener });
  });

  it('shows the API score and says once which part is missing', () => {
    const kpis: SalesKpi[] = [
      { ...salesKpi, kpiId: 'scored', priorityScore: 72.5 },
      { ...salesKpi, kpiId: 'a', priorityScore: null, priorityMissing: ['FOCUS'] },
      { ...salesKpi, kpiId: 'b', priorityScore: null, priorityMissing: ['FOCUS', 'WEIGHT'] },
    ];
    const { host, text } = setup({ ...salesDashboard.scopes[0], kpis }, ['scored', 'a', 'b']);
    const scores = Array.from(host.querySelectorAll('li small'), (item) => item.textContent);
    expect(scores).toEqual([text.priorityScore.replace('{score}', '72,5')]);
    expect(host.querySelector('.note')?.textContent).toBe(
      text.priorityMissing.replace(
        '{parts}',
        `${text.priorityPart.FOCUS}, ${text.priorityPart.WEIGHT}`,
      ),
    );
  });

  it('shows the empty message without a month or priority KPIs', () => {
    const { host, text } = setup(undefined);
    expect(host.querySelector('li')?.textContent?.trim()).toBe(text.emptyAlerts);
    expect(host.querySelector('button')).toBeNull();
  });
});
