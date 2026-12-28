import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AppealDetail, AppealListItem } from '../../core/appeal.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { MyAppealDrawerComponent } from './my-appeal-drawer.component';

const baseItem = (over: Partial<AppealListItem> = {}): AppealListItem => ({
  id: 'a1b2c3d4-0000-0000-0000-000000000001',
  performanceEvaluationId: 'ev1',
  evaluationPeriodId: 'p1',
  evaluationPeriodName: 'Tháng 10/2026',
  appealType: 'WORK',
  workId: 'w1',
  workCode: 'WK-1018',
  workTitle: 'Mở thẻ',
  riskEventId: null,
  riskEventCode: null,
  riskEventType: null,
  riskEventSeverity: null,
  employeeId: 'e1',
  employeeCode: 'NV01',
  employeeName: 'Nguyễn Văn A',
  status: 'FORWARDED_TO_BM',
  filedAt: '2026-10-20T09:00:00+07:00',
  forwardedAt: '2026-10-21T09:00:00+07:00',
  decidedAt: null,
  submittedToHoAt: null,
  updatedAt: '2026-10-21T09:00:00+07:00',
  jobPositionTitle: 'CVKD',
  forwardedByEmployeeName: 'Trưởng phòng',
  dmNote: 'Đúng lệch CIF',
  resolvedByEmployeeName: null,
  note: null,
  ...over,
});

const baseDetail = (over: Partial<AppealDetail> = {}): AppealDetail => ({
  id: 'a1b2c3d4-0000-0000-0000-000000000001',
  performanceEvaluationId: 'ev1',
  evaluationPeriodId: 'p1',
  evaluationPeriodName: 'Tháng 10/2026',
  appealType: 'WORK',
  workId: 'w1',
  workCode: 'WK-1018',
  workTitle: 'Mở thẻ',
  workStatus: 'COMPLETED',
  workTypeName: 'Thẻ tín dụng',
  workProductCode: 'CC-GOLD',
  workCustomerName: 'KH A',
  workCustomerCif: 'CIF-001',
  workTargetValue: 50000000,
  riskEventId: null,
  riskEvent: null,
  employeeId: 'e1',
  employeeCode: 'NV01',
  employeeName: 'Nguyễn Văn A',
  status: 'FORWARDED_TO_BM',
  filedAt: '2026-10-20T09:00:00+07:00',
  forwardedByEmployeeId: 'dm1',
  forwardedByEmployeeName: 'Trưởng phòng',
  forwardedAt: '2026-10-21T09:00:00+07:00',
  dmNote: 'Đúng lệch CIF',
  decidedAt: null,
  submittedToHoAt: null,
  updatedAt: '2026-10-21T09:00:00+07:00',
  reason: 'CIF trên Core bị sai',
  note: 'Cần đối chiếu thêm',
  resolvedByEmployeeId: null,
  resolvedByEmployeeName: null,
  evidences: [
    {
      id: 'ev-1',
      fileName: 'emp.pdf',
      fileSize: 2048,
      mimeType: 'application/pdf',
      previewUrl: '/evidence/ev-1/preview',
      downloadUrl: '/evidence/ev-1/download',
      isResponseEvidence: false,
    },
  ],
  responseEvidences: [
    {
      id: 'ev-2',
      fileName: 'resp.pdf',
      fileSize: 1024,
      mimeType: 'application/pdf',
      previewUrl: '/evidence/ev-2/preview',
      downloadUrl: '/evidence/ev-2/download',
      isResponseEvidence: true,
    },
  ],
  transactions: [],
  discrepancyCodes: ['CUSTOMER_CIF_MISMATCH'],
  canDmReview: false,
  canQaDecide: false,
  canBmAct: false,
  ...over,
});

describe('MyAppealDrawerComponent', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [MyAppealDrawerComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  it('renders WORK details, DM note, response evidences, and disables withdraw when not OPEN', () => {
    const fixture = TestBed.createComponent(MyAppealDrawerComponent);
    fixture.componentRef.setInput('appeal', baseItem());
    fixture.componentRef.setInput('detail', baseDetail());
    fixture.detectChanges();

    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('CIF-001');
    expect(text).toContain('Đúng lệch CIF');
    expect(text).toContain('emp.pdf');
    expect(text).toContain('resp.pdf');
    expect(text).toContain('Lệch mã CIF khách hàng');

    const withdrawBtn: HTMLButtonElement = fixture.nativeElement.querySelector('.withdraw-button');
    expect(withdrawBtn.disabled).toBeTrue();

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Customer CIF mismatch');
  });

  it('renders RISK_EVENT details when appealType is RISK_EVENT', () => {
    const fixture = TestBed.createComponent(MyAppealDrawerComponent);
    fixture.componentRef.setInput('appeal', baseItem({ appealType: 'RISK_EVENT', status: 'OPEN' }));
    fixture.componentRef.setInput(
      'detail',
      baseDetail({
        appealType: 'RISK_EVENT',
        status: 'OPEN',
        riskEventId: 'r1',
        riskEvent: {
          riskEventId: 'r1',
          code: 'RE-2026-01',
          eventType: 'COMPLIANCE',
          severity: 'HIGH',
          status: 'ACTIVE',
          description: 'Vi phạm quy trình',
          penaltyPoints: 10,
          occurredAt: '2026-10-10T00:00:00+07:00',
          recordedAt: '2026-10-11T00:00:00+07:00',
          recordedByName: 'QA Staff',
        },
      }),
    );
    fixture.detectChanges();

    const text: string = fixture.nativeElement.textContent;
    expect(text).toContain('RE-2026-01');
    expect(text).toContain('Vi phạm quy trình');
    const withdrawBtn: HTMLButtonElement = fixture.nativeElement.querySelector('.withdraw-button');
    expect(withdrawBtn.disabled).toBeFalse();
  });

  it('labels an appeal decided after the period locked', () => {
    const fixture = TestBed.createComponent(MyAppealDrawerComponent);
    fixture.componentRef.setInput('appeal', baseItem({ isPostLockException: true }));
    fixture.componentRef.setInput('detail', baseDetail({ isPostLockException: true }));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Ngoại lệ sau khóa kỳ');
  });
});
