import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { I18nService } from '../../core/i18n/i18n.service';
import { MySubmissionService } from '../../core/my-submission.service';
import { SubmissionDetail } from '../../core/result-submission.models';
import { WorkDetail } from '../../core/work.models';
import { code, detail, submitted } from './work-panel.testing';
import { WorkResultsComponent } from './work-results.component';

describe('WorkResultsComponent', () => {
  let fixture: ComponentFixture<WorkResultsComponent>;
  const files = jasmine.createSpyObj<MySubmissionService>('MySubmissionService', ['evidence']);

  function show(
    work: WorkDetail,
    submissions: SubmissionDetail[] | null = [],
    mine = true,
  ): string {
    fixture = TestBed.createComponent(WorkResultsComponent);
    fixture.componentRef.setInput('work', work);
    fixture.componentRef.setInput('submissions', submissions);
    fixture.componentRef.setInput('isAssignee', mine);
    fixture.detectChanges();
    return (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');
  }
  const buttons = (): HTMLButtonElement[] =>
    Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('button'));

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [{ provide: MySubmissionService, useValue: files }],
    });
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('removes a code only while another one stays', () => {
    const removed = jasmine.createSpy();
    show(detail({ transactions: [code('FT1'), code('FT2', 'MATCHED')] }));
    fixture.componentInstance.remove.subscribe(removed);
    expect(buttons().length).toBe(1);
    buttons()[0].click();
    expect(removed).toHaveBeenCalledWith(jasmine.objectContaining({ transactionCode: 'FT1' }));

    expect(show(detail({ transactions: [code('FT1')] }))).toContain('Mã cuối cùng chỉ thay được');
    expect(buttons().length).toBe(0);
    show(detail({ transactions: [code('FT1'), code('FT2')] }), [], false);
    expect(buttons().length).toBe(0);
  });

  it('says where each code stands', () => {
    const matched = { ...code('FT1', 'MATCHED'), transactionDate: '2027-01-12', amount: 5_000_000 };
    const content = show(
      detail({
        transactions: [
          matched,
          code('FT2', 'NOT_MATCHED', 'ENTERED_BY_MISTAKE'),
          code('FT3', 'NOT_MATCHED', 'NO_IMPORT_TIMEOUT'),
          code('FT4', 'IN_REVIEW', 'PERIOD_LOCKED'),
          code('FT5', 'NOT_MATCHED', 'REVIEW_DISMISSED'),
        ],
      }),
    );
    expect(content).toContain('12/01/2027 · 5.000.000');
    expect(content).toContain('Nhập nhầm');
    expect(content).toContain('chờ file Core quá lâu');
    expect(content).toContain('Chờ kiểm tra');
    expect(content).toContain('trưởng phòng đã bác');
  });

  it('lists the versions newest first, with who decided', () => {
    const metric = { kpiDefinitionId: 'k', kpiCode: 'K', kpiName: 'K', denominator: null };
    const content = show(detail(), [
      submitted({ status: 'UNDER_REVIEW', returnReason: 'Ảnh mờ', reviewedByName: 'Lê C' }),
      submitted({
        id: 's2',
        submissionNo: 2,
        status: 'APPROVED',
        approvedBy: 'CORE',
        comment: 'Đã xong',
        metrics: [{ ...metric, unit: 'thẻ', value: 2 }],
      }),
    ]);
    expect(content.indexOf('Lần nộp 2')).toBeLessThan(content.indexOf('Lần nộp 1'));
    expect(content).toContain('Core khớp đủ mã, tự duyệt');
    expect(content).toContain('Giá trị đạt được: 2 thẻ');
    expect(content).toContain('Đã xong');
    expect(content).toContain('Lê C: Ảnh mờ');
    expect(
      show(detail(), [
        submitted({ status: 'APPROVED', approvedBy: 'MANAGER', reviewedByName: 'Lê C' }),
      ]),
    ).toContain('Lê C duyệt');
  });

  it('opens a file and says when it cannot', () => {
    const evidence = {
      id: 'f1',
      fileName: 'a.pdf',
      filePath: '',
      mimeType: null,
      fileSize: 1,
      uploadedAt: '',
    };
    show(detail(), [submitted({ evidences: [evidence] })]);
    const open = spyOn(window, 'open');
    files.evidence.and.returnValue(of(new Blob(['x'])));
    buttons()[0].click();
    expect(open).toHaveBeenCalled();
    files.evidence.and.returnValue(throwError(() => new Error()));
    buttons()[0].click();
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Chưa mở được tệp');
  });

  it('separates "none yet" from "could not load", and work without a KPI', () => {
    expect(show(detail({ relatedKpis: [] }))).toContain('Chưa nộp kết quả.');
    expect(show(detail({ relatedKpis: [] }))).toContain('không tính KPI');
    expect(show(detail(), null)).toContain('Chưa tải được các lần nộp.');
  });
});
