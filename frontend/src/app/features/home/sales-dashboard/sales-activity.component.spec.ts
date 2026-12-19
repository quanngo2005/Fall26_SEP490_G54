import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { I18nService } from '../../../core/i18n/i18n.service';
import { SalesActivityComponent } from './sales-activity.component';
import { salesDashboard } from './sales-dashboard-fixtures.spec';

describe('SalesActivityComponent', () => {
  function setup(dashboard = salesDashboard) {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(SalesActivityComponent);
    fixture.componentRef.setInput('dashboard', dashboard);
    fixture.componentRef.setInput('month', salesDashboard.scopes[0]);
    fixture.detectChanges();
    return { fixture, host: fixture.nativeElement as HTMLElement };
  }

  it('shows the first five works and links to the full overdue plus due-today count', () => {
    const todayWorks = Array.from({ length: 7 }, (_, index) => ({
      ...salesDashboard.todayWorks[0],
      workId: String(index),
      title: 'Work ' + (index + 1),
      timing: index === 0 ? ('TODAY' as const) : ('OVERDUE' as const),
    }));
    const { fixture, host } = setup({
      ...salesDashboard,
      todayWorks,
      overview: { ...salesDashboard.overview, overdueWorkCount: 10, dueTodayWorkCount: 4 },
    });
    const works = host.querySelector('section')!;
    expect(Array.from(works.querySelectorAll('li a'), (link) => link.textContent?.trim())).toEqual([
      'Work 1',
      'Work 2',
      'Work 3',
      'Work 4',
      'Work 5',
    ]);
    // One heading per group with the group's full count, due today before overdue.
    const text = TestBed.inject(I18nService).localization.salesDashboard;
    expect(Array.from(works.querySelectorAll('li.group h3'), (h) => h.textContent?.trim())).toEqual(
      [text.groupToday.replace('{count}', '4'), text.groupOverdue.replace('{count}', '10')],
    );
    expect(works.querySelector('select')).toBeNull();
    expect(works.querySelector('section > a')?.getAttribute('href')).toBe('/my-work');
    expect(works.querySelector('section > a')?.textContent).toContain('(14)');
    fixture.componentRef.setInput('timing', 'OVERDUE');
    fixture.detectChanges();
    expect(Array.from(works.querySelectorAll('li a'), (link) => link.textContent?.trim())).toEqual([
      'Work 2',
      'Work 3',
      'Work 4',
      'Work 5',
      'Work 6',
    ]);
  });

  it('routes work, result, target confirmation and waiting items to their respective screens', () => {
    const { host } = setup();
    const links = Array.from(host.querySelectorAll('a'), (link) => link.getAttribute('href'));
    expect(links).toContain('/my-work');
    expect(links).toContain('/submissions');
    expect(links).toContain('/my-targets?year=2027');
    expect(links).toContain('/appeals/mine');
    const waiting = host.querySelector('details');
    expect(waiting?.open).toBeFalse();
    waiting?.querySelector('summary')?.click();
    expect(waiting?.open).toBeTrue();
    expect(waiting?.textContent).toContain('(5)');
    expect(waiting?.textContent).toContain('(1)');
  });

  it('says how many days an overdue work is late, counted to the system date', () => {
    const { host } = setup({
      ...salesDashboard,
      todayWorks: [{ ...salesDashboard.todayWorks[0], plannedEndDate: '2026-11-14' }],
    });
    const text = TestBed.inject(I18nService).localization.salesDashboard;
    expect(host.querySelector('.due app-status-badge')?.textContent?.trim()).toBe(
      text.overdueDays.replace('{count}', '32'),
    );
  });
});
