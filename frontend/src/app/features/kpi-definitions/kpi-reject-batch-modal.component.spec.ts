import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { KpiRejectBatchModalComponent } from './kpi-reject-batch-modal.component';

describe('KpiRejectBatchModalComponent', () => {
  let fixture: ComponentFixture<KpiRejectBatchModalComponent>;
  let el: HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [KpiRejectBatchModalComponent],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(KpiRejectBatchModalComponent);
    fixture.componentRef.setInput('items', [
      { id: 'k1', code: 'KPI-1', name: 'One' },
      { id: 'k2', code: 'KPI-2', name: 'Two' },
    ]);
    el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
  });

  it('requires a reason before emitting confirmed', () => {
    const emitted: string[] = [];
    fixture.componentInstance.confirmed.subscribe((value) => emitted.push(value));

    el.querySelector<HTMLButtonElement>('#kpi-reject-batch-confirm')!.click();
    fixture.detectChanges();

    expect(emitted).toEqual([]);
    expect(el.querySelector('.field-error')?.textContent).toContain('Vui lòng nhập lý do từ chối.');
  });

  it('emits trimmed reason when valid and closes on Escape', () => {
    const emitted: string[] = [];
    let closed = 0;
    fixture.componentInstance.confirmed.subscribe((value) => emitted.push(value));
    fixture.componentInstance.closed.subscribe(() => closed++);

    const textarea = el.querySelector<HTMLTextAreaElement>('#kpi-reject-batch-reason')!;
    textarea.value = '  Chưa đủ dữ liệu  ';
    textarea.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    el.querySelector<HTMLButtonElement>('#kpi-reject-batch-confirm')!.click();
    expect(emitted).toEqual(['Chưa đủ dữ liệu']);

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toBe(1);
  });
});
