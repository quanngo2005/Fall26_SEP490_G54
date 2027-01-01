import { ComponentFixture, fakeAsync, TestBed, tick } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkListItem } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { work } from '../my-work/my-work.testing';
import { CustomerChoice } from './customer-choice.utils';
import { CustomerPickerComponent } from './customer-picker.component';

describe('CustomerPickerComponent', () => {
  let fixture: ComponentFixture<CustomerPickerComponent>;
  let api: jasmine.SpyObj<WorkService>;
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const choice = (): CustomerChoice | null => fixture.componentInstance.choice();

  function found(...items: WorkListItem[]): void {
    api.list.and.returnValue(of({ items, totalCount: items.length, page: 1, pageSize: 100 }));
  }
  function type(selector: string, value: string): void {
    const input = root().querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    tick(300);
    fixture.detectChanges();
  }

  beforeEach(() => {
    api = jasmine.createSpyObj<WorkService>('WorkService', ['list']);
    found();
    TestBed.configureTestingModule({
      imports: [CustomerPickerComponent],
      providers: [{ provide: WorkService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(CustomerPickerComponent);
    fixture.componentRef.setInput('choice', null);
    fixture.detectChanges();
  });

  it('searches once typing stops and picks the customer', fakeAsync(() => {
    found(work({ customerName: 'Khách A', customerCif: '0011', customerPhone: '0900000001' }));
    type('#customer-search', 'khach');

    expect(api.list).toHaveBeenCalledOnceWith(jasmine.objectContaining({ keyword: 'khach' }));
    const list = root().querySelector('#customer-list')!;
    expect(list.textContent).toContain('•••001');
    expect(list.textContent).not.toContain('0900000001');
    list.querySelector('button')!.click();
    expect(choice()).toEqual(
      jasmine.objectContaining({
        kind: 'known',
        customer: jasmine.objectContaining({ cif: '0011' }),
      }),
    );
  }));

  it('says so when the search fails', fakeAsync(() => {
    api.list.and.returnValue(throwError(() => new Error('offline')));
    type('#customer-search', 'khach');

    expect(root().querySelector('#customer-list [role="alert"]')).not.toBeNull();
  }));

  it('points out a customer who already has the phone typed for a new one', fakeAsync(() => {
    fixture.componentRef.setInput('choice', {
      kind: 'new',
      name: 'Khách B',
      phone: '',
      cif: '',
      duplicate: null,
    });
    fixture.detectChanges();
    found(work({ customerName: 'Khách A', customerCif: '0011', customerPhone: '0900000001' }));
    type('#new-phone', '0900 000 001');

    expect(choice()).toEqual(
      jasmine.objectContaining({ duplicate: jasmine.objectContaining({ name: 'Khách A' }) }),
    );
    root().querySelector<HTMLButtonElement>('.warning button')!.click();
    expect(choice()?.kind).toBe('known');
  }));
});
