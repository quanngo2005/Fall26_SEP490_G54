import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { KpiDeactivateBatchModalComponent } from './kpi-deactivate-batch-modal.component';

describe('KpiDeactivateBatchModalComponent', () => {
  let fixture: ComponentFixture<KpiDeactivateBatchModalComponent>;
  let element: HTMLElement;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [KpiDeactivateBatchModalComponent],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(KpiDeactivateBatchModalComponent);
    fixture.componentRef.setInput('items', [
      { id: 'k1', code: 'KPI-1', name: 'Mở thẻ', meta: 'Kết thúc sau Q4/2026' },
      { id: 'k2', code: 'KPI-2', name: 'Tiền gửi', meta: 'Kết thúc sau Q4/2026' },
    ]);
    fixture.componentRef.setInput('quarterLabel', 'Q4/2026');
    element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
  });

  it('requires a reason before confirming and emits the trimmed reason', () => {
    let emitted = '';
    fixture.componentInstance.confirmed.subscribe((value) => (emitted = value));

    element.querySelector<HTMLButtonElement>('#kpi-deactivate-confirm')?.click();
    fixture.detectChanges();
    expect(emitted).toBe('');
    expect(element.querySelector('.field-error')?.textContent).toContain('Vui lòng nhập lý do');

    const reason = element.querySelector<HTMLTextAreaElement>('#kpi-deactivate-reason')!;
    reason.value = '  Dừng theo kế hoạch  ';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    element.querySelector<HTMLButtonElement>('#kpi-deactivate-confirm')?.click();
    expect(emitted).toBe('Dừng theo kế hoạch');
  });

  it('closes on Escape and switches labels live between VI and EN', () => {
    let closed = false;
    fixture.componentInstance.closed.subscribe(() => (closed = true));

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(element.querySelector('h2')?.textContent).toContain('Confirm stopping 2 KPI(s)');

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toBeTrue();
  });
});
