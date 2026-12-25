import { ComponentFixture, TestBed } from '@angular/core/testing';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { KpiReactivateBatchModalComponent } from './kpi-reactivate-batch-modal.component';

const PERIODS = [
  {
    id: 'q4',
    code: '2026-Q4',
    name: 'Quý 4/2026',
    periodType: 'QUARTER',
    startDate: '2026-10-01',
    endDate: '2026-12-31',
    status: 'OPEN',
    isActive: true,
  },
  {
    id: 'q1',
    code: '2027-Q1',
    name: 'Quý 1/2027',
    periodType: 'QUARTER',
    startDate: '2027-01-01',
    endDate: '2027-03-31',
    status: 'OPEN',
    isActive: true,
  },
] as EvaluationPeriodOption[];

describe('KpiReactivateBatchModalComponent', () => {
  let fixture: ComponentFixture<KpiReactivateBatchModalComponent>;
  let el: HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [KpiReactivateBatchModalComponent],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(KpiReactivateBatchModalComponent);
    fixture.componentRef.setInput('items', [{ id: 'k1', code: 'KPI-OLD', name: 'Old KPI' }]);
    fixture.componentRef.setInput('quarterLabel', 'Q4/2026');
    fixture.componentRef.setInput('endPeriods', PERIODS);
    el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
  });

  it('shows the current quarter as read-only start and emits null for open-ended', () => {
    const emitted: (string | null)[] = [];
    fixture.componentInstance.confirmed.subscribe((value) => emitted.push(value));

    expect(el.querySelector<HTMLInputElement>('#kpi-reactivate-from')?.value).toBe('Q4/2026');
    el.querySelector<HTMLButtonElement>('#kpi-reactivate-confirm')!.click();
    expect(emitted).toEqual([null]);
  });

  it('emits the selected end quarter id when chosen and closes on Escape', () => {
    const emitted: (string | null)[] = [];
    let closed = 0;
    fixture.componentInstance.confirmed.subscribe((value) => emitted.push(value));
    fixture.componentInstance.closed.subscribe(() => closed++);

    const select = el.querySelector<HTMLSelectElement>('#kpi-reactivate-to')!;
    select.value = 'q1';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    el.querySelector<HTMLButtonElement>('#kpi-reactivate-confirm')!.click();
    expect(emitted).toEqual(['q1']);

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toBe(1);
  });
});
