import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../../core/i18n/i18n.service';
import { PlanFiltersComponent } from './plan-filters.component';

@Component({
  imports: [PlanFiltersComponent],
  template: `
    <app-plan-filters
  placeholder="Tìm KPI, phòng"
  unitLabel="Phòng"
  [segments]="segments"
  [groups]="['Tuân thủ', 'Kinh doanh']"
  [units]="[{ value: 'd1', label: 'PGD Một' }]"
  [result]="{ n: 4, total: 26, label: '{n}/{total} KPI' }"
  [(query)]="query"
  [(status)]="status"
  [(group)]="group"
  [(unit)]="unit"
/>
  `,
})
class HostComponent {
  readonly segments = [
    { id: 'all', label: 'Tất cả', n: 26 },
    { id: 'open', label: 'Chưa xong', n: 5 },
  ];
  readonly query = signal('');
  readonly status = signal('all');
  readonly group = signal('');
  readonly unit = signal('');
}

describe('PlanFiltersComponent', () => {
  let fixture: ComponentFixture<HostComponent>;
  let page: HTMLElement;

  beforeEach(() => {
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  });

  /** Opens the dropdown and picks the option. */
  function choose(dropdown: string, option: string): void {
    page.querySelector<HTMLElement>(`[role="combobox"][aria-label="${dropdown}"]`)!.click();
    fixture.detectChanges();
    [...page.querySelectorAll<HTMLElement>('[role="option"]')]
      .find((o) => o.textContent?.includes(option))!
      .click();
    fixture.detectChanges();
  }

  it('counts each status and picks one in a click', () => {
    const [, open] = page.querySelectorAll<HTMLButtonElement>('[role="radio"]');
    expect(open.textContent?.replace(/\s+/g, ' ').trim()).toBe('Chưa xong 5');
    expect(page.querySelector('.clear')).toBeNull();

    open.click();
    fixture.detectChanges();

    expect(fixture.componentInstance.status()).toBe('open');
    expect(open.getAttribute('aria-checked')).toBe('true');
    expect(page.querySelector('.result')?.textContent).toBe('4/26 KPI');
  });

  it('picks a group and a department, then clears everything', () => {
    const host = fixture.componentInstance;
    choose('Nhóm', 'Kinh doanh');
    choose('Phòng', 'PGD Một');
    const search = page.querySelector<HTMLInputElement>('input')!;
    search.value = 'thẻ';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect([host.group(), host.unit(), host.query()]).toEqual(['Kinh doanh', 'd1', 'thẻ']);
    expect(page.querySelectorAll('app-ui-select.on').length).toBe(2);

    page.querySelector<HTMLButtonElement>('.clear')!.click();
    fixture.detectChanges();

    expect([host.group(), host.unit(), host.query(), host.status()]).toEqual(['', '', '', 'all']);
    expect(page.querySelector('.clear')).toBeNull();
  });
});
