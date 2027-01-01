import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { CustomerImportPreview } from '../../core/campaign-customer.models';
import { CampaignCustomerService } from '../../core/campaign-customer.service';
import { CampaignDetail } from '../../core/campaign.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { CampaignCustomerImportModalComponent } from './campaign-customer-import-modal.component';

const campaign = { id: 'c1', code: 'CMP-2026-06', status: 'PLANNED' } as unknown as CampaignDetail;

const preview = (invalid: number, valid: number): CustomerImportPreview => ({
  fileName: 'khach-hang.xlsx',
  summary: { totalRows: valid + invalid, valid, invalid, create: valid, update: 0 },
  rows: [
    {
      rowNumber: 2,
      action: 'CREATE',
      data: {
        'Customer CIF': '0012345',
        'Tên khách hàng*': 'Nguyễn Văn B',
        'Số điện thoại': '0901234567',
      },
      errors: [],
    },
    {
      rowNumber: 15,
      action: 'INVALID',
      data: { 'Tên khách hàng*': 'Lê Văn F' },
      errors: [{ column: 'Customer CIF', code: 'DATA_IMPORT_REQUIRED', message: 'bắt buộc' }],
    },
  ],
});

describe('CampaignCustomerImportModalComponent', () => {
  const api = jasmine.createSpyObj<CampaignCustomerService>('CampaignCustomerService', [
    'importPreview',
    'importCommit',
    'downloadTemplate',
  ]);

  const open = async (status = 'PLANNED') => {
    const fixture = TestBed.createComponent(CampaignCustomerImportModalComponent);
    fixture.componentRef.setInput('campaign', { ...campaign, status });
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture;
  };

  const chooseFile = (root: HTMLElement, name: string, size = 10) => {
    const input = root.querySelector<HTMLInputElement>('input[type="file"]')!;
    const file = new File([new Uint8Array(size)], name);
    Object.defineProperty(input, 'files', { value: [file], configurable: true });
    input.dispatchEvent(new Event('change'));
  };

  const primary = (root: HTMLElement) =>
    root.querySelector<HTMLButtonElement>('.modal-footer .button-primary')!;

  beforeEach(async () => {
    api.importPreview.calls.reset();
    api.importCommit.calls.reset();
    api.importPreview.and.returnValue(of(preview(1, 1)));
    api.importCommit.and.returnValue(of({ created: 1, updated: 0, skipped: 1 }));
    await TestBed.configureTestingModule({
      imports: [CampaignCustomerImportModalComponent],
      providers: [{ provide: CampaignCustomerService, useValue: api }],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('rejects a file that is not .xlsx', async () => {
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;

    chooseFile(root, 'khach-hang.csv');
    fixture.detectChanges();

    expect(root.querySelector('[role="alert"]')?.textContent).toContain('.xlsx');
    expect(primary(root).disabled).toBe(true);
  });

  it('previews the rows and points every error at its row and column', async () => {
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;

    chooseFile(root, 'khach-hang.xlsx');
    fixture.detectChanges();
    primary(root).click();
    fixture.detectChanges();

    expect(api.importPreview).toHaveBeenCalled();
    const rows = root.querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('Thêm mới');
    expect(rows[1].querySelector('td')?.textContent).toBe('15');
    expect(rows[1].querySelector('.row-error')?.textContent).toBe('Customer CIF: bắt buộc');
    expect(root.querySelector('.import-summary')?.textContent).toMatch(/Thêm mới 1 .*Lỗi\s+1/s);
    expect(root.querySelector('.check-row')?.textContent).toContain('Bỏ qua 1 dòng lỗi');
  });

  it('only commits error rows when the skip box is ticked', async () => {
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    chooseFile(root, 'khach-hang.xlsx');
    fixture.detectChanges();
    primary(root).click();
    fixture.detectChanges();

    expect(primary(root).disabled).toBe(true);

    root.querySelector<HTMLInputElement>('.check-row input')!.click();
    fixture.detectChanges();
    primary(root).click();
    fixture.detectChanges();

    expect(api.importCommit).toHaveBeenCalled();
    expect(root.querySelector('.notice')?.textContent).toContain(
      'Đã thêm 1 khách, cập nhật 0, bỏ qua 1 dòng lỗi',
    );
  });

  it('shows how customers without a CIF are identified', async () => {
    const base = preview(0, 2);
    const row = (rowNumber: number, action: 'CREATE' | 'UPDATE') => ({
      rowNumber,
      action,
      data: { 'Customer CIF': null, 'Tên khách hàng*': 'K', 'Số điện thoại': '0936552018' },
      errors: [],
    });
    api.importPreview.and.returnValue(
      of({ ...base, rows: [base.rows[0], row(3, 'CREATE'), row(4, 'UPDATE')] }),
    );
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    chooseFile(root, 'khach-hang.xlsx');
    fixture.detectChanges();
    primary(root).click();
    fixture.detectChanges();

    const rows = [...root.querySelectorAll('tbody tr')].map((tr) => tr.textContent);
    expect(rows[0]).not.toContain('Chưa có CIF');
    expect(rows[1]).toContain('Chưa có CIF');
    expect(rows[1]).not.toContain('Khớp khách');
    expect(rows[2]).toContain('Khớp khách đã có theo số điện thoại 0936552018');
  });

  it('marks a row the API warns about, which is still imported', async () => {
    const base = preview(0, 1);
    const warning = { column: 'Customer CIF', code: 'X', message: 'Đang có trong CMP-2' };
    api.importPreview.and.returnValue(
      of({ ...base, rows: [{ ...base.rows[0], warnings: [warning] }] }),
    );
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    chooseFile(root, 'khach-hang.xlsx');
    fixture.detectChanges();
    primary(root).click();
    fixture.detectChanges();

    expect(root.querySelector('tbody .status-badge')?.textContent).toBe('Cảnh báo');
    expect(root.querySelector('tbody')?.textContent).toContain('Đang có trong CMP-2');
    expect(primary(root).textContent).toContain('Nhập 1 khách');
    expect(primary(root).disabled).toBe(false);
  });

  it('offers to allocate after importing into a running campaign only', async () => {
    api.importPreview.and.returnValue(of(preview(0, 1)));
    for (const [status, label, event] of [
      ['RUNNING', 'Phân bổ', 'allocate'],
      ['PLANNED', 'Đóng', 'committed'],
    ] as const) {
      const fixture = await open(status);
      const root: HTMLElement = fixture.nativeElement;
      const emitted = jasmine.createSpy(event);
      fixture.componentInstance[event].subscribe(emitted);
      chooseFile(root, 'khach-hang.xlsx');
      fixture.detectChanges();
      primary(root).click();
      fixture.detectChanges();
      primary(root).click();
      fixture.detectChanges();

      expect(primary(root).textContent).toContain(label);
      primary(root).click();
      expect(emitted).toHaveBeenCalledTimes(1);
    }
  });

  it('cannot commit a file with no valid rows', async () => {
    api.importPreview.and.returnValue(of(preview(2, 0)));
    const fixture = await open();
    const root: HTMLElement = fixture.nativeElement;
    chooseFile(root, 'khach-hang.xlsx');
    fixture.detectChanges();
    primary(root).click();
    fixture.detectChanges();

    expect(primary(root).disabled).toBe(true);
    expect(root.textContent).toContain('không có dòng hợp lệ');
  });
});
