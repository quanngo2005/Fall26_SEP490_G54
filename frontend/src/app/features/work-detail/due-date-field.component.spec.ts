import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { DueDateFieldComponent } from './due-date-field.component';
import { addDays, monthEnd, parseDay, showDay } from './due-date.utils';

describe('DueDateFieldComponent', () => {
  let fixture: ComponentFixture<DueDateFieldComponent>;
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;

  beforeEach(() => {
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(DueDateFieldComponent);
    fixture.componentRef.setInput('value', '');
    fixture.componentRef.setInput('today', '2027-01-30');
    fixture.detectChanges();
  });

  it('reads typed days and refuses days that do not exist', () => {
    expect(parseDay(' 5/2/2027 ')).toBe('2027-02-05');
    expect(parseDay('31/02/2027')).toBeNull();
    expect(parseDay('2027-02-05')).toBeNull();
    expect(showDay('2027-02-05')).toBe('05/02/2027');
    expect(addDays('2027-12-30', 3)).toBe('2028-01-02');
    expect(monthEnd('2028-02-10')).toBe('2028-02-29');
  });

  it('sets the day by typing, with a quick choice or on the calendar', () => {
    const [typed, calendar] = root().querySelectorAll('input');
    typed.value = '02/02/2027';
    typed.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(fixture.componentInstance.value()).toBe('02/02/2027');
    expect(root().querySelector('.on')!.textContent).toContain('3 ngày · 02/02');

    root().querySelector<HTMLButtonElement>('.chips button')!.click();
    expect(fixture.componentInstance.value()).toBe('30/01/2027');

    const picker = spyOn(calendar, 'showPicker');
    root().querySelector<HTMLButtonElement>('.calendar button')!.click();
    expect(picker).toHaveBeenCalled();
    calendar.value = '2027-03-01';
    calendar.dispatchEvent(new Event('change'));
    expect(fixture.componentInstance.value()).toBe('01/03/2027');
  });

  it('shows the message of the form', () => {
    fixture.componentRef.setInput('error', 'Chọn hạn');
    fixture.detectChanges();
    expect(root().querySelector('[role=alert]')!.textContent).toContain('Chọn hạn');
  });
});
