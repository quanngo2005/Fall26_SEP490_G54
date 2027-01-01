import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { MySubmissionService } from '../../core/my-submission.service';
import { SubmissionDetail } from '../../core/result-submission.models';
import { VerificationDossier } from '../../core/verification.models';
import { WorkService } from '../../core/work.service';
import { code, submitted } from '../work-detail/work-panel.testing';
import { ReviewDossierComponent } from './review-dossier.component';
import { dossier, TODAY } from './review-verify.testing';
import { reviewRecord } from './review-verify.utils';

describe('ReviewDossierComponent', () => {
  let fixture: ComponentFixture<ReviewDossierComponent>;
  const works = jasmine.createSpyObj<WorkService>('WorkService', ['serviceHistory']);
  const root = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const text = (): string => root().textContent!.replace(/\s+/g, ' ');
  const button = (label: string): HTMLButtonElement | undefined =>
    Array.from(root().querySelectorAll('button')).find(
      (item) => item.textContent?.trim() === label,
    );

  function show(
    value: VerificationDossier,
    submissions: SubmissionDetail[] = [submitted()],
    inputs: { own?: boolean; canOpenWork?: boolean } = {},
  ): void {
    fixture = TestBed.createComponent(ReviewDossierComponent);
    fixture.componentRef.setInput('record', reviewRecord(value, submissions));
    fixture.componentRef.setInput('today', TODAY);
    fixture.componentRef.setInput('own', inputs.own ?? false);
    fixture.componentRef.setInput('canOpenWork', inputs.canOpenWork ?? true);
    fixture.componentRef.setInput('hasNext', true);
    fixture.detectChanges();
    fixture.detectChanges();
  }

  beforeEach(() => {
    works.serviceHistory.calls.reset();
    works.serviceHistory.and.returnValue(
      of({ customerCif: '0001', unavailableReason: null, items: [] }),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: WorkService, useValue: works },
        { provide: MySubmissionService, useValue: {} },
      ],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('shows the facts, says what is missing and approves in one click', () => {
    const decide = jasmine.createSpy();
    show(dossier());
    fixture.componentInstance.decide.subscribe(decide);
    expect(text()).toContain('Nguyễn Văn A (NV001)');
    expect(text()).toContain('25/01/2027');
    expect(text()).toContain('Không có mô tả.');
    expect(text()).toContain('Không có tệp minh chứng.');
    expect(text()).toContain('Không có mã.');
    expect(text()).toContain('KPI lấy từ file Core.');
    button('Duyệt hồ sơ')!.click();
    expect(decide).toHaveBeenCalledOnceWith(jasmine.objectContaining({ decision: 'APPROVED' }));
  });

  it('warns about a wrong code and lists earlier versions', () => {
    show(
      dossier(
        { transactions: [code('FT9', 'NOT_MATCHED', 'PRODUCT_MISMATCH')] },
        { submissionId: 's2', submissionNo: 2 },
      ),
      [
        submitted({ status: 'UNDER_REVIEW', returnReason: 'Thiếu chữ ký', reviewedByName: 'Lê C' }),
        submitted({ id: 's2', submissionNo: 2 }),
      ],
    );
    expect(text()).toContain('Mã FT9 sai sản phẩm. Vẫn duyệt được');
    expect(text()).toContain('Các lần nộp trước');
    expect(text()).toContain('Lê C: Thiếu chữ ký');
  });

  it('keeps work links and service history from a reviewer who cannot read works', () => {
    show(dossier({ kpi: null }), [submitted()], { canOpenWork: false });
    expect(button('WRK-1')).toBeUndefined();
    expect(works.serviceHistory).not.toHaveBeenCalled();
    expect(text()).toContain('Loại công việc này không tính KPI.');
  });

  it('blocks an own submission', () => {
    show(dossier(), [submitted()], { own: true });
    expect(text()).toContain('Giám đốc chi nhánh sẽ xử lý.');
    expect(button('Trả lại')!.disabled).toBeTrue();
    expect(button('Duyệt hồ sơ')!.disabled).toBeTrue();
  });

  it('needs no decision once Core approved it', () => {
    const next = jasmine.createSpy();
    show(dossier({ status: 'DONE' }, { status: 'APPROVED' }), [
      submitted({ status: 'APPROVED', approvedBy: 'CORE' }),
    ]);
    fixture.componentInstance.next.subscribe(next);
    expect(text()).toContain('Core đã khớp đủ mã và tự duyệt');
    expect(button('Duyệt hồ sơ')).toBeUndefined();
    button('Hồ sơ kế tiếp')!.click();
    expect(next).toHaveBeenCalled();
  });

  it('opens and leaves the return form; another submission starts without it', () => {
    show(dossier());
    button('Trả lại')!.click();
    fixture.detectChanges();
    expect(root().querySelector('app-return-form')).not.toBeNull();
    fixture.componentRef.setInput('record', reviewRecord(dossier(), [submitted()]));
    fixture.detectChanges();
    expect(root().querySelector('app-return-form')).toBeNull();
  });
});
