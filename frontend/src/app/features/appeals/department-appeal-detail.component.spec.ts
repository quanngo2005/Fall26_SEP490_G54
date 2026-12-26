import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { BehaviorSubject } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AppealDetail } from '../../core/appeal.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { RouteStateService } from '../../core/route-state.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { DepartmentAppealDetailComponent } from './department-appeal-detail.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const base = `${environment.apiUrl}/appeals`;
const envelope = <T>(data: T) => ({ success: true, status: 200, data });

const detail = (over: Partial<AppealDetail> = {}): AppealDetail => ({
  id: 'a1b2c3d4-0000-0000-0000-000000000001',
  performanceEvaluationId: 'ev1',
  evaluationPeriodId: 'p1',
  evaluationPeriodName: 'Tháng 10/2026',
  appealType: 'WORK',
  workId: 'w1',
  workCode: 'WK-1018',
  workTitle: 'Mở thẻ tín dụng',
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
  status: 'OPEN',
  filedAt: '2026-10-20T09:00:00+07:00',
  forwardedByEmployeeId: null,
  forwardedByEmployeeName: null,
  forwardedAt: null,
  dmNote: null,
  decidedAt: null,
  submittedToHoAt: null,
  updatedAt: '2026-10-20T09:00:00+07:00',
  reason: 'Lệch mã CIF trên Core Banking',
  note: null,
  resolvedByEmployeeId: null,
  resolvedByEmployeeName: null,
  evidences: [],
  responseEvidences: [],
  transactions: [
    {
      transactionCode: 'TX-01',
      status: 'NOT_MATCHED',
      reason: 'CUSTOMER_CIF_MISMATCH',
      productCode: 'CC-GOLD',
      coreCustomerCif: 'CIF-999',
    },
  ],
  discrepancyCodes: ['CUSTOMER_CIF_MISMATCH'],
  canDmReview: true,
  canQaDecide: false,
  canBmAct: false,
  ...over,
});

describe('DepartmentAppealDetailComponent', () => {
  let http: HttpTestingController;
  let routeState$: BehaviorSubject<string | null>;

  beforeEach(async () => {
    routeState$ = new BehaviorSubject<string | null>('a1b2c3d4-0000-0000-0000-000000000001');
    await TestBed.configureTestingModule({
      imports: [DepartmentAppealDetailComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: RouteStateService, useValue: { watch: () => routeState$.asObservable() } },
      ],
    })
      .overrideComponent(DepartmentAppealDetailComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  it('shows DM actions when canDmReview is true and forwards WORK appeal to BM', () => {
    const fixture = TestBed.createComponent(DepartmentAppealDetailComponent);
    fixture.detectChanges();
    const d = detail();
    http.expectOne(`${base}/${d.id}`).flush(envelope(d));
    fixture.detectChanges();

    const forwardBtn: HTMLButtonElement = fixture.nativeElement.querySelector('.action-dm-forward');
    expect(forwardBtn.textContent).toContain('Chuyển Giám đốc chi nhánh');
    forwardBtn.click();
    fixture.detectChanges();

    const confirmBtn: HTMLButtonElement = fixture.nativeElement.querySelector(
      '.modal-footer .btn-primary',
    );
    confirmBtn.click();

    const req = http.expectOne(`${base}/${d.id}/dm-review`);
    expect(req.request.body).toEqual({ action: 'FORWARD', note: null });
    req.flush(envelope({ ...d, status: 'FORWARDED_TO_BM', canDmReview: false }));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Đã chuyển Giám đốc');
  });

  it('shows QA actions when canQaDecide is true and accepts RISK_EVENT appeal', () => {
    const fixture = TestBed.createComponent(DepartmentAppealDetailComponent);
    fixture.detectChanges();
    const d = detail({
      appealType: 'RISK_EVENT',
      status: 'FORWARDED_TO_QA',
      canDmReview: false,
      canQaDecide: true,
      riskEventId: 'r1',
      riskEvent: {
        riskEventId: 'r1',
        code: 'RE-01',
        eventType: 'COMPLIANCE',
        severity: 'MEDIUM',
        status: 'ACTIVE',
        description: 'Thiếu hồ sơ',
        penaltyPoints: 5,
        occurredAt: '2026-10-10T00:00:00+07:00',
        recordedAt: '2026-10-11T00:00:00+07:00',
        recordedByName: 'QA Staff',
      },
    });
    http.expectOne(`${base}/${d.id}`).flush(envelope(d));
    fixture.detectChanges();

    const acceptBtn: HTMLButtonElement = fixture.nativeElement.querySelector('.action-qa-accept');
    expect(acceptBtn.textContent).toContain('Xác nhận & Rút sự kiện rủi ro');
    acceptBtn.click();
    fixture.detectChanges();

    fixture.nativeElement.querySelector('.modal-footer .btn-primary').click();
    const req = http.expectOne(`${base}/${d.id}/qa-decision`);
    expect(req.request.method).toBe('POST');
    expect((req.request.body as FormData).get('decision')).toBe('ACCEPT');
    req.flush(envelope({ ...d, status: 'ACCEPTED', canQaDecide: false }));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Chấp nhận');
  });

  it('shows BM actions when canBmAct is true, requires note for reject, and switches VI/EN', () => {
    const fixture = TestBed.createComponent(DepartmentAppealDetailComponent);
    fixture.detectChanges();
    const d = detail({
      status: 'FORWARDED_TO_BM',
      canDmReview: false,
      canBmAct: true,
    });
    http.expectOne(`${base}/${d.id}`).flush(envelope(d));
    fixture.detectChanges();

    const rejectBtn: HTMLButtonElement = fixture.nativeElement.querySelector('.action-bm-reject');
    expect(rejectBtn).toBeTruthy();
    rejectBtn.click();
    fixture.detectChanges();

    // Confirm without note shows validation error and sends no HTTP call
    fixture.nativeElement.querySelector('.modal-footer .btn-primary').click();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Ý kiến xử lý là bắt buộc.');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('A decision note is required.');
  });

  it('labels an appeal decided after the period locked', () => {
    const fixture = TestBed.createComponent(DepartmentAppealDetailComponent);
    fixture.detectChanges();
    const d = detail({ isPostLockException: true });
    http.expectOne(`${base}/${d.id}`).flush(envelope(d));
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Ngoại lệ sau khóa kỳ');
  });
});
