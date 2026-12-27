import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { CampaignCustomer } from '../../core/campaign-customer.models';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { UpdateContactModalComponent } from './update-contact-modal.component';

const customer: CampaignCustomer = {
  id: 'k1',
  customerCif: '0012345',
  customerName: 'Nguyễn Văn B',
  phone: '0901234567',
  note: 'VIP',
  assigneeEmployeeId: 'e1',
  assigneeEmployeeName: 'Đỗ Minh Khang',
  contactStatus: 'CALLED',
  callAnswered: false,
  missedCallCount: 2,
  appointmentAt: null,
  metAt: null,
  closedWorkTypeId: null,
  closedWorkTypeName: null,
  lostReason: null,
  lostNote: null,
  workId: 'w1',
  workStatus: 'IN_PROGRESS',
  updatedAt: '2026-11-23T10:00:00Z',
};

describe('UpdateContactModalComponent', () => {
  const api = jasmine.createSpyObj<CampaignCustomerService>('CampaignCustomerService', [
    'updateContact',
  ]);
  let fixture: ComponentFixture<UpdateContactModalComponent>;
  let root: HTMLElement;
  let saved: CampaignCustomer[];

  const open = async (value: CampaignCustomer = customer) => {
    fixture = TestBed.createComponent(UpdateContactModalComponent);
    fixture.componentRef.setInput('campaignId', 'c1');
    fixture.componentRef.setInput('customer', value);
    saved = [];
    fixture.componentInstance.saved.subscribe((item) => saved.push(item));
    fixture.detectChanges();
    await fixture.whenStable();
    root = fixture.nativeElement;
  };

  const choose = (value: string) => {
    root.querySelector<HTMLInputElement>(`input[value="${value}"]`)!.click();
    fixture.detectChanges();
  };

  const save = () => {
    root.querySelector<HTMLButtonElement>('.modal-footer .button-primary')!.click();
    fixture.detectChanges();
  };

  const type = async (selector: string, value: string) => {
    const field = root.querySelector<HTMLInputElement | HTMLTextAreaElement>(selector)!;
    field.value = value;
    field.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    await fixture.whenStable();
  };

  beforeEach(async () => {
    api.updateContact.calls.reset();
    api.updateContact.and.returnValue(of(customer));
    await TestBed.configureTestingModule({
      imports: [UpdateContactModalComponent],
      providers: [{ provide: CampaignCustomerService, useValue: api }],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('shows the current status and the missed-call count', async () => {
    await open();

    expect(root.textContent).toContain('Đã gọi');
    expect(root.textContent).toContain('Không nghe máy 2 lần');
    expect(root.textContent).toContain('Đã gọi không nghe máy: 2 lần');
  });

  it('requires the call result before saving a call', async () => {
    await open();

    save();

    expect(api.updateContact).not.toHaveBeenCalled();
    expect(root.querySelector('.field-error')?.textContent).toContain('bắt buộc');
  });

  it('saves a missed call with callAnswered false', async () => {
    await open();

    root.querySelectorAll<HTMLInputElement>('input[name="call-result"]')[1].click();
    fixture.detectChanges();
    save();

    expect(api.updateContact).toHaveBeenCalledWith('c1', 'k1', {
      status: 'CALLED',
      callAnswered: false,
      appointmentAt: null,
      metAt: null,
      transactionCodes: null,
      note: null,
      lostReason: null,
      customerCif: null,
    });
    expect(saved.length).toBe(1);
  });

  it('requires a date and time for a meeting', async () => {
    await open();
    choose('APPOINTMENT_SET');

    save();

    expect(api.updateContact).not.toHaveBeenCalled();
    expect(root.querySelector('#contact-when')).not.toBeNull();
    expect(root.querySelector('.field-error')?.textContent).toContain('bắt buộc');
  });

  it('asks for transaction codes, then confirms before closing', async () => {
    await open();
    choose('CLOSED');
    expect(root.textContent).toContain('Không sửa lại được sau khi lưu');

    save();
    expect(api.updateContact).not.toHaveBeenCalled();
    expect(root.querySelector('.field-error')?.textContent).toContain('1 đến 10 mã');

    await type('#contact-codes', 'TX-1\nTX-2, TX-1');
    save();
    expect(api.updateContact).not.toHaveBeenCalled();
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('2 mã giao dịch');

    save();
    expect(api.updateContact).toHaveBeenCalledWith('c1', 'k1', {
      status: 'CLOSED',
      callAnswered: null,
      appointmentAt: null,
      metAt: null,
      transactionCodes: ['TX-1', 'TX-2'],
      note: null,
      lostReason: null,
      customerCif: null,
    });
  });

  it('asks for the CIF before closing a customer that has none', async () => {
    await open({ ...customer, customerCif: null });
    expect(root.querySelector('.customer-card')?.textContent).toContain('Chưa có CIF');
    expect(root.querySelector('#contact-cif')).toBeNull();

    choose('CLOSED');
    await type('#contact-codes', 'TX-1');
    save();
    expect(root.querySelector('.field-error')?.textContent).toContain('Nhập CIF của khách');

    await type('#contact-cif', ' 0099 ');
    save();
    save();
    const payload = api.updateContact.calls.mostRecent().args[2];
    expect([payload.status, payload.customerCif]).toEqual(['CLOSED', '0099']);
  });

  it('points at the CIF field when the CIF is already in the campaign', async () => {
    api.updateContact.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { success: false, errorCode: 'CAMPAIGN_CUSTOMER_CIF_TAKEN' },
          }),
      ),
    );
    await open({ ...customer, customerCif: null });
    choose('CLOSED');
    await type('#contact-codes', 'TX-1');
    await type('#contact-cif', '0012345');
    save();
    save();

    expect(root.querySelector('.field-error')?.textContent).toContain('CIF 0012345 đã có');
    expect(root.querySelector('.notice.is-error')).toBeNull();
    await type('#contact-cif', '0012346');
    expect(root.querySelector('.field-error')).toBeNull();
  });

  it('does not ask for a CIF when the customer has one', async () => {
    await open();
    choose('CLOSED');

    expect(root.querySelector('#contact-cif')).toBeNull();
  });

  it('rejects more than ten transaction codes', async () => {
    await open();
    choose('CLOSED');

    await type('#contact-codes', Array.from({ length: 11 }, (_, i) => `TX-${i}`).join(' '));
    save();

    expect(api.updateContact).not.toHaveBeenCalled();
    expect(root.querySelector('.field-error')?.textContent).toContain('Tối đa 10');
  });

  it('shows the server error for a duplicate transaction code and leaves the confirm step', async () => {
    api.updateContact.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { success: false, errorCode: 'WORK_TRANSACTION_DUPLICATE' },
          }),
      ),
    );
    await open();
    choose('CLOSED');
    await type('#contact-codes', 'TX-1');
    save();
    save();

    expect(root.querySelector('.notice.is-error')?.textContent).toContain('đã được dùng');
    expect(saved.length).toBe(0);
    expect(root.querySelector('#contact-codes')).not.toBeNull();
  });

  it('asks for a reason, then confirms before marking a customer unsuccessful', async () => {
    await open();
    choose('LOST');
    save();
    expect(root.querySelector('.field-error')?.textContent).toContain('Chọn một lý do.');

    choose('REFUSED');
    await type('#contact-note', ' Đang dùng ngân hàng khác ');
    save();
    expect(api.updateContact).not.toHaveBeenCalled();
    expect(root.querySelector('h2')?.textContent).toContain('không thành công?');
    expect(root.textContent).toContain('việc của khách này sẽ bị hủy');
    expect(root.textContent).toContain('Từ chối');

    save();
    expect(api.updateContact).toHaveBeenCalledWith('c1', 'k1', {
      status: 'LOST',
      callAnswered: null,
      appointmentAt: null,
      metAt: null,
      transactionCodes: null,
      note: 'Đang dùng ngân hàng khác',
      lostReason: 'REFUSED',
      customerCif: null,
    });
    expect(saved.length).toBe(1);
  });

  it('requires a note when the reason is Other', async () => {
    await open();
    choose('LOST');
    choose('OTHER');

    save();

    expect(root.querySelector('.field-error')?.textContent).toContain('Ghi rõ lý do');
    expect(root.querySelector('h2')?.textContent).not.toContain('không thành công?');
  });

  it('only offers to reload when someone else already recorded a final result', async () => {
    api.updateContact.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({
            status: 409,
            error: { success: false, errorCode: 'CAMPAIGN_CUSTOMER_CLOSED' },
          }),
      ),
    );
    await open();
    let stale = 0;
    fixture.componentInstance.stale.subscribe(() => stale++);
    choose('LOST');
    choose('REFUSED');
    save();
    save();

    expect(root.querySelector('.notice.is-error')?.textContent).toContain('chưa được lưu');
    expect(root.querySelectorAll('.modal-footer button').length).toBe(1);
    save();
    expect(stale).toBe(1);
  });
});
