import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { ReturnFormComponent } from './return-form.component';
import { TODAY } from './review-verify.testing';

describe('ReturnFormComponent', () => {
  let fixture: ComponentFixture<ReturnFormComponent>;
  const returned = jasmine.createSpy();
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');

  function type(selector: string, value: string): void {
    const field = root().querySelector<HTMLInputElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event('input'));
  }
  function send(): void {
    root().querySelector('form')!.dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  }

  beforeEach(async () => {
    TestBed.inject(I18nService).setLanguage('vi');
    returned.calls.reset();
    fixture = TestBed.createComponent(ReturnFormComponent);
    fixture.componentRef.setInput('dueDate', '2027-01-25');
    fixture.componentRef.setInput('today', TODAY);
    fixture.componentInstance.returned.subscribe(returned);
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('names every missing or wrong field and sends nothing', () => {
    expect(text()).toContain('hạn gốc 25/01/2027');
    send();
    expect(text()).toContain('Chọn nhóm lý do.');
    expect(text()).toContain('Nhập hạn bổ sung.');
    expect(text()).toContain('Ghi cụ thể phần cần bổ sung.');
    type('#return-until', '31/02/2027');
    type('#return-feedback', 'Thiếu');
    send();
    expect(text()).toContain('Nhập ngày dạng DD/MM/YYYY.');
    expect(text()).toContain('ít nhất 10 ký tự');
    type('#return-until', '17/01/2027');
    send();
    expect(text()).toContain('Ngày này đã qua.');
    expect(returned).not.toHaveBeenCalled();
  });

  it('sends the category, the end of the chosen day and the note', () => {
    root().querySelectorAll<HTMLInputElement>('input[type=radio]')[1].click();
    type('#return-until', '18/01/2027');
    type('#return-feedback', ' Bổ sung hợp đồng có chữ ký ');
    send();
    expect(returned).toHaveBeenCalledOnceWith({
      decision: 'REVISION_REQUIRED',
      feedback: 'Bổ sung hợp đồng có chữ ký',
      resubmitDeadline: '2027-01-18T23:59:59+07:00',
      reasonCategory: 'CUSTOMER_REQUEST',
    });
  });
});
