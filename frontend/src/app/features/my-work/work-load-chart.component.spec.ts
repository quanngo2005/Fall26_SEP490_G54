import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { summary } from './my-work.testing';
import { WorkLoadChartComponent } from './work-load-chart.component';

describe('WorkLoadChartComponent', () => {
  it('lists the employee with late works first and picks an employee or one of their parts', () => {
    const fixture = TestBed.createComponent(WorkLoadChartComponent);
    TestBed.inject(I18nService).setLanguage('vi');
    fixture.componentRef.setInput('loads', summary().openByAssignee);
    const pick = jasmine.createSpy();
    fixture.componentInstance.pick.subscribe(pick);
    fixture.detectChanges();
    const rows = (fixture.nativeElement as HTMLElement).querySelectorAll('.row:not(.head)');

    expect(rows[0].textContent).toContain('Phạm Văn D');
    expect(rows[0].querySelector<HTMLElement>('.bar')!.style.width).toBe('100%');
    expect(rows[1].querySelector<HTMLElement>('.bar')!.style.width).toBe('50%');
    expect(rows[1].querySelectorAll('.bar button').length).toBe(1);
    rows[0].querySelector<HTMLButtonElement>('.person')!.click();
    rows[0].querySelector<HTMLButtonElement>('.bar .DOING')!.click();
    expect(pick.calls.allArgs()).toEqual([
      [{ employeeId: 'e2', column: null }],
      [{ employeeId: 'e2', column: 'DOING' }],
    ]);
  });
});
