import { TestBed } from '@angular/core/testing';
import { AppealDetail } from '../../../core/appeal.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AppealWorkSnapshotCardComponent } from './appeal-work-snapshot-card.component';

const mockWorkAppeal = (over: Partial<AppealDetail> = {}): AppealDetail => ({
  id: 'a1',
  performanceEvaluationId: 'ev1',
  evaluationPeriodId: 'p1',
  evaluationPeriodName: 'Tháng 10/2026',
  appealType: 'WORK',
  workId: 'w1',
  workCode: 'WRK-101',
  workTitle: 'Mở thẻ tín dụng',
  workStatus: 'COMPLETED',
  workTypeName: 'Thẻ tín dụng',
  workProductCode: 'CC-GOLD',
  workCustomerName: 'Trần Văn B',
  workCustomerCif: 'CIF999',
  workTargetValue: 50000000,
  riskEventId: null,
  riskEvent: null,
  employeeId: 'e1',
  employeeCode: 'NV001',
  employeeName: 'Nguyễn Văn A',
  status: 'FORWARDED_TO_BM',
  filedAt: '2026-10-20T09:00:00+07:00',
  forwardedByEmployeeId: 'dm1',
  forwardedByEmployeeName: 'Trưởng phòng',
  forwardedAt: '2026-10-21T09:00:00+07:00',
  dmNote: 'Sai CIF',
  decidedAt: null,
  submittedToHoAt: null,
  updatedAt: '2026-10-21T09:00:00+07:00',
  reason: 'Thiếu giao dịch Core',
  note: null,
  resolvedByEmployeeId: null,
  resolvedByEmployeeName: null,
  evidences: [],
  responseEvidences: [],
  discrepancyCodes: [],
  transactions: [
    {
      transactionCode: 'TX-001',
      status: 'NOT_MATCHED',
      reason: 'CIF mismatch',
      productCode: 'CC-GOLD',
      amount: 50000000,
      coreCustomerCif: 'CIF888',
    },
  ],
  canDmReview: false,
  canQaDecide: false,
  canBmAct: true,
  workKpis: [
    {
      kpiDefinitionId: 'k1',
      kpiCode: 'KPI-CC',
      kpiName: 'Phát hành thẻ',
      unit: 'thẻ',
      isRequired: true,
      multiplier: 1,
    },
  ],
  ...over,
});

describe('AppealWorkSnapshotCardComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppealWorkSnapshotCardComponent],
    }).compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  it('renders work info, linked KPIs, and core reconciliation table', () => {
    const fixture = TestBed.createComponent(AppealWorkSnapshotCardComponent);
    fixture.componentRef.setInput('appeal', mockWorkAppeal());
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('WRK-101');
    expect(text).toContain('CIF999');
    expect(text).toContain('KPI-CC');
    expect(text).toContain('TX-001');
    expect(text).toContain('CIF888');
  });
});
