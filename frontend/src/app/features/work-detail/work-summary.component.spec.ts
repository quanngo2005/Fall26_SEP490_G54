import { ComponentFixture, TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { SubmissionDetail } from '../../core/result-submission.models';
import { WorkDetail } from '../../core/work.models';
import { code, detail, submitted, TODAY } from './work-panel.testing';
import { WorkSummaryComponent } from './work-summary.component';

describe('WorkSummaryComponent', () => {
  let fixture: ComponentFixture<WorkSummaryComponent>;

  function show(work: WorkDetail, latest: SubmissionDetail | null = null, mine = true): string {
    fixture = TestBed.createComponent(WorkSummaryComponent);
    fixture.componentRef.setInput('work', work);
    fixture.componentRef.setInput('submissions', latest ? [latest] : []);
    fixture.componentRef.setInput('latest', latest);
    fixture.componentRef.setInput('today', TODAY);
    fixture.componentRef.setInput('isAssignee', mine);
    fixture.detectChanges();
    return text();
  }
  const text = (): string =>
    (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');

  beforeEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  it('shows the time left, the three statuses and what is missing', () => {
    const content = show(detail());
    expect(content).toContain('Còn 7 ngày');
    expect(content).toContain('Chưa nộp');
    expect(content).toContain('Chưa có mã');
    expect(content.match(/Còn thiếu/g)?.length).toBe(2);
  });

  it('shows the returned reason, its deadline and how on-time is judged', () => {
    const latest = submitted({
      status: 'UNDER_REVIEW',
      returnReason: 'Ảnh mờ',
      returnCategory: 'CUSTOMER_REQUEST',
      resubmitDeadline: '2027-01-20',
    });
    const content = show(detail({ status: 'REJECTED', effectiveDeadline: '2027-01-20' }), latest);
    expect(content).toContain('Cần bổ sung trước 20/01/2027 (còn 2 ngày). Ảnh mờ');
    expect(content).toContain('Đúng hạn tính theo hạn bổ sung.');
  });

  it('says what Core recorded for a wrong code, and who fixes it', () => {
    const wrong = {
      ...code('FT9', 'NOT_MATCHED', 'PRODUCT_MISMATCH'),
      coreWorkTypeName: 'Sổ tiết kiệm',
    };
    const work = detail({
      transactions: [wrong],
      kpi: { status: 'NEEDS_REVIEW', matchedCount: 0, totalCount: 1, reason: 'PRODUCT_MISMATCH' },
    });
    expect(show(work)).toContain('Mã FT9 sai sản phẩm. Core ghi “Sổ tiết kiệm”');
    expect(show(work, null, false)).toContain('Nhân viên cần sửa mã.');
  });

  it('puts the reason and the reopen button of a stopped work together', () => {
    const work = detail({
      status: 'CANCELLED',
      outcome: 'UNREACHABLE',
      canReopen: true,
      closing: { byName: 'Nguyễn Văn A', at: '2027-01-17T09:00:00+07:00', reason: 'Gọi 5 lần' },
    });
    const content = show(work);
    expect(content).toContain('Gọi 5 lần');
    expect(content).toContain('Vẫn tính trong tỷ lệ đúng hạn');
    const reopen = jasmine.createSpy();
    fixture.componentInstance.reopen.subscribe(reopen);
    (fixture.nativeElement as HTMLElement).querySelector('button')!.click();
    expect(reopen).toHaveBeenCalled();
    expect(show({ ...work, canReopen: false }, null, false)).toContain(
      'Nhân viên xử lý mở lại được.',
    );
  });

  it('lists risk events only on open work, in the current language', () => {
    const riskEvents: WorkDetail['riskEvents'] = [
      {
        id: 'r1',
        code: 'RSK-0001',
        eventType: 'DATA_ERROR',
        description: 'Sai mã',
        severity: 'HIGH',
        status: 'CONFIRMED',
        occurredAt: '2027-01-12T00:00:00+07:00',
        penaltyPoints: 2,
      },
    ];
    expect(show(detail({ riskEvents }))).toContain('RSK-0001');
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(text()).toContain('Penalty −2');
    expect(show(detail({ riskEvents, status: 'DONE', outcome: 'SUCCESS' }))).not.toContain(
      'RSK-0001',
    );
  });

  it('explains partial, waiting and reopened work', () => {
    const kpi = { status: 'PARTIAL', matchedCount: 1, totalCount: 2, reason: null } as const;
    expect(show(detail({ kpi, transactions: [code('FT1', 'MATCHED'), code('FT2')] }))).toContain(
      '1/2 mã đã khớp. Còn FT2 chờ file Core',
    );
    expect(show(detail({ status: 'SUBMITTED' }), submitted())).toContain(
      'Chờ trưởng phòng thẩm định.',
    );
    expect(show(detail({ completedAt: '2027-01-10T09:00:00+07:00' }))).toContain(
      'Ngày hoàn thành vẫn là 10/01/2027',
    );
    expect(show(detail({ effectiveDeadline: '2027-01-16' }))).toContain('Quá hạn 2 ngày.');
  });
});
