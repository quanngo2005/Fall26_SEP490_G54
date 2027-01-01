import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { SubmissionDetail, WorkTransactions } from '../../core/result-submission.models';
import { ResultSubmissionService } from '../../core/result-submission.service';
import { WorkDetail } from '../../core/work.models';
import {
  fileExtension,
  parseTransactionCodes,
  ResultSubmitted,
  SubmitResultDialogComponent,
} from './submit-result-dialog.component';
import { code, detail, submissionContext, submitted } from './work-panel.testing';

const CODES: WorkTransactions = { workId: 'w1', workStatus: 'SUBMITTED', items: [] };

describe('SubmitResultDialogComponent', () => {
  let fixture: ComponentFixture<SubmitResultDialogComponent>;
  let api: jasmine.SpyObj<ResultSubmissionService>;
  let saved: jasmine.Spy<(result: ResultSubmitted) => void>;
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');
  const sent = (): FormData => api.createSubmission.calls.mostRecent().args[1];

  async function settle(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }
  async function show(work: WorkDetail, latest: SubmissionDetail | null = null): Promise<void> {
    fixture = TestBed.createComponent(SubmitResultDialogComponent);
    fixture.componentRef.setInput('work', work);
    fixture.componentRef.setInput('latest', latest);
    saved = jasmine.createSpy();
    fixture.componentInstance.submittedResult.subscribe(saved);
    await settle();
  }
  async function type(selector: string, value: string): Promise<void> {
    const box = root().querySelector<HTMLInputElement>(selector)!;
    box.value = value;
    box.dispatchEvent(new Event('input'));
    await settle();
  }
  async function pick(...files: File[]): Promise<void> {
    const box = root().querySelector<HTMLInputElement>('input[type=file]')!;
    const list = new DataTransfer();
    files.forEach((file) => list.items.add(file));
    box.files = list.files;
    box.dispatchEvent(new Event('change'));
    await settle();
  }
  async function save(): Promise<void> {
    root().querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
  }

  beforeEach(() => {
    api = jasmine.createSpyObj<ResultSubmissionService>('ResultSubmissionService', [
      'getSubmissionContext',
      'createSubmission',
      'addTransactionCodes',
      'removeTransactionCode',
    ]);
    api.getSubmissionContext.and.returnValue(of(submissionContext()));
    api.createSubmission.and.returnValue(
      of({ submissionId: 's', workId: 'w1', status: 'SUBMITTED' }),
    );
    api.addTransactionCodes.and.returnValue(of(CODES));
    api.removeTransactionCode.and.returnValue(of(CODES));
    TestBed.configureTestingModule({
      providers: [{ provide: ResultSubmissionService, useValue: api }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('reads one code per line and file extensions', () => {
    expect(parseTransactionCodes(' ft1 \nFT1\n\nft2')).toEqual(['FT1', 'FT2']);
    expect(fileExtension('A.PDF')).toBe('.pdf');
    expect(fileExtension('none')).toBe('');
  });

  it('needs a value and a code or a file, then sends all of it at once', async () => {
    await show(detail());
    await save();
    expect(text()).toContain('Nhập giá trị đạt được.');
    expect(text()).toContain('Nhập ít nhất một mã giao dịch hoặc đính kèm một tệp.');
    expect(api.createSubmission).not.toHaveBeenCalled();

    await type('#metric-value-0', '12000000');
    expect(root().querySelector<HTMLInputElement>('#metric-value-0')!.value).toBe('12.000.000');
    await type('#submit-codes', 'ft1\nft2');
    await type('#submit-note', ' Xong ');
    await save();
    expect(sent().getAll('transactionCodes')).toEqual(['FT1', 'FT2']);
    expect(sent().get('comment')).toBe('Xong');
    expect(sent().get('customerCif')).toBeNull();
    expect(JSON.parse(sent().get('metricItemsJson') as string)).toEqual([
      { kpiDefinitionId: 'k0', value: 12000000 },
    ]);
    expect(saved).toHaveBeenCalledWith({ mode: 'submit', oldCodeKept: false });
  });

  it('asks one value for each required KPI, with its unit', async () => {
    api.getSubmissionContext.and.returnValue(of(submissionContext(['VND', 'HĐ'])));
    await show(detail());
    expect(text()).toContain('KPI 0 (đồng)');
    expect(text()).toContain('KPI 1 (HĐ)');

    await type('#submit-codes', 'FT1');
    await type('#metric-value-0', '5000000');
    await save();
    expect(text()).toContain('Nhập giá trị đạt được.');
    expect(api.createSubmission).not.toHaveBeenCalled();

    await type('#metric-value-1', '1');
    await save();
    expect(JSON.parse(sent().get('metricItemsJson') as string)).toEqual([
      { kpiDefinitionId: 'k0', value: 5000000 },
      { kpiDefinitionId: 'k1', value: 1 },
    ]);
  });

  it('asks the first CIF of a campaign customer once there is a code', async () => {
    await show(detail({ customerCif: null, businessCampaignId: 'c1' }));
    await type('#metric-value-0', '1');
    await type('#submit-codes', 'FT1');
    await save();
    expect(text()).toContain('Trường này bắt buộc.');
    await type('#submit-cif', '0099');
    await save();
    expect(sent().get('customerCif')).toBe('0099');
  });

  it('resubmits only new codes and takes the dropped one off afterwards', async () => {
    await show(
      detail({ status: 'REJECTED', transactions: [code('FT1'), code('FT2')] }),
      submitted({ status: 'UNDER_REVIEW', returnReason: 'Ảnh mờ' }),
    );
    expect(text()).toContain('Nộp lại kết quả');
    expect(text()).toContain('Ảnh mờ');
    api.removeTransactionCode.and.returnValue(throwError(() => new Error()));
    await type('#metric-value-0', '1');
    await type('#submit-codes', 'FT1\nFT3');
    await save();
    expect(sent().getAll('transactionCodes')).toEqual(['FT3']);
    expect(api.removeTransactionCode).toHaveBeenCalledOnceWith('w1', 'id-FT2');
    expect(saved).toHaveBeenCalledWith({ mode: 'resubmit', oldCodeKept: true });
  });

  it('clears the codes before sending files only', async () => {
    const order: string[] = [];
    const track = <T>(name: string, value: T): Observable<T> =>
      new Observable((subscriber) => {
        order.push(name);
        subscriber.next(value);
        subscriber.complete();
      });
    api.removeTransactionCode.and.returnValue(track('remove', CODES));
    api.createSubmission.and.returnValue(
      track('send', { submissionId: 's', workId: 'w1', status: 'SUBMITTED' }),
    );
    await show(detail({ transactions: [code('FT1')] }));
    await type('#metric-value-0', '1');
    await type('#submit-codes', '');
    await pick(new File(['x'], 'a.pdf'));
    await save();
    expect(order).toEqual(['remove', 'send']);
    expect((sent().get('files') as File).name).toBe('a.pdf');
  });

  it('replaces a wrong code: new one first, then the old one goes', async () => {
    const wrong = code('BAD', 'NOT_MATCHED', 'PRODUCT_MISMATCH');
    await show(detail({ transactions: [wrong] }));
    expect(api.getSubmissionContext).not.toHaveBeenCalled();
    expect(text()).toContain('Mã BAD sai sản phẩm.');
    await save();
    expect(text()).toContain('Nhập mã đúng để thay mã cũ.');
    await type('#submit-codes', 'bad');
    expect(text()).toContain('Mã BAD đã báo không khớp.');
    await type('#submit-codes', 'GOOD');
    await save();
    expect(api.addTransactionCodes).toHaveBeenCalledWith('w1', ['GOOD']);
    expect(api.removeTransactionCode).toHaveBeenCalledWith('w1', 'id-BAD');
    expect(saved).toHaveBeenCalledWith({ mode: 'fix', oldCodeKept: false });
  });

  it('refuses files of the wrong type, empty, too big or too many', async () => {
    await show(detail());
    await pick(
      new File(['x'], 'a.exe'),
      new File([], 'b.pdf'),
      new File([new Uint8Array(1_048_577)], 'c.pdf'),
      new File(['x'], 'd.pdf'),
      new File(['x'], 'e.pdf'),
      new File(['x'], 'f.pdf'),
    );
    expect(text()).toContain('Tệp a.exe không đúng định dạng.');
    expect(text()).toContain('Tệp b.pdf đang trống.');
    expect(text()).toContain('Tệp c.pdf lớn hơn 1 MB.');
    expect(text()).toContain('Tối đa 2 tệp.');
    root().querySelector<HTMLButtonElement>('.file button')!.click();
    await settle();
    expect(root().querySelectorAll('.file').length).toBe(1);
  });

  it('limits the codes and explains what the server refused', async () => {
    await show(detail());
    await type('#metric-value-0', '1');
    await type('#submit-codes', Array.from({ length: 11 }, (_, i) => `C${i}`).join('\n'));
    await save();
    expect(text()).toContain('Tối đa 10 mã giao dịch.');
    await type('#submit-codes', 'FT1');
    const cases: [number, string | null, string][] = [
      [409, 'WORK_TRANSACTION_DUPLICATE', 'Có mã đã được dùng'],
      [409, 'CAMPAIGN_CUSTOMER_CIF_TAKEN', 'CIF này đã có ở khách khác'],
      [409, 'WORK_TRANSACTION_LIMIT', 'Tối đa 10 mã'],
      [409, null, 'Công việc vừa thay đổi'],
      [403, null, 'Chỉ người xử lý'],
      [400, null, 'chưa hợp lệ'],
      [500, null, 'Thử lại sau'],
    ];
    for (const [status, errorCode, message] of cases) {
      api.createSubmission.and.returnValue(
        throwError(() => new HttpErrorResponse({ status, error: { errorCode } })),
      );
      await save();
      expect(text()).toContain(message);
    }
    expect(saved).not.toHaveBeenCalled();
  });

  it('says when the form could not be loaded', async () => {
    api.getSubmissionContext.and.returnValue(throwError(() => new Error()));
    await show(detail());
    expect(text()).toContain('Chưa tải được thông tin để nộp.');
  });
});
