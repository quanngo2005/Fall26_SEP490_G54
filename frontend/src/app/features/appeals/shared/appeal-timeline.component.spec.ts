import { TestBed } from '@angular/core/testing';
import { AppealDetail } from '../../../core/appeal.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AppealTimelineComponent } from './appeal-timeline.component';

const mockDetail = (): AppealDetail => ({
  id: 'a1',
  performanceEvaluationId: 'ev1',
  evaluationPeriodId: 'p1',
  evaluationPeriodName: 'Tháng 10/2026',
  appealType: 'WORK',
  workId: 'w1',
  workCode: 'WRK-101',
  workTitle: 'Mở thẻ',
  workStatus: 'COMPLETED',
  workTypeName: null,
  workProductCode: null,
  workCustomerName: null,
  workCustomerCif: null,
  workTargetValue: null,
  riskEventId: null,
  riskEvent: null,
  employeeId: 'e1',
  employeeCode: 'NV001',
  employeeName: 'Nguyễn Văn A',
  status: 'ACCEPTED',
  filedAt: '2026-10-20T09:00:00+07:00',
  forwardedByEmployeeId: 'dm1',
  forwardedByEmployeeName: 'Trưởng phòng',
  forwardedAt: '2026-10-21T09:00:00+07:00',
  dmNote: 'Xác nhận đúng',
  decidedAt: '2026-10-22T09:00:00+07:00',
  submittedToHoAt: '2026-10-22T09:00:00+07:00',
  updatedAt: '2026-10-22T09:00:00+07:00',
  reason: 'Lệch CIF',
  note: 'Đã đồng bộ',
  resolvedByEmployeeId: 'bm1',
  resolvedByEmployeeName: 'Giám đốc',
  evidences: [],
  responseEvidences: [],
  discrepancyCodes: [],
  transactions: [],
  canDmReview: false,
  canQaDecide: false,
  canBmAct: false,
  workKpis: [],
});

describe('AppealTimelineComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppealTimelineComponent],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('renders filed, forwarded, and decided timeline steps', () => {
    const fixture = TestBed.createComponent(AppealTimelineComponent);
    fixture.componentRef.setInput('appeal', mockDetail());
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Nguyễn Văn A');
    expect(text).toContain('Trưởng phòng');
    expect(text).toContain('Xác nhận đúng');
    expect(text).toContain('Giám đốc');
    expect(text).toContain('Đã đồng bộ');
  });
});
