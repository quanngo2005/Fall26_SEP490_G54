import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AppealListItem } from '../../core/appeal.models';
import { AuthenticatedUser } from '../../core/auth.models';
import { AuthService } from '../../core/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { DepartmentAppealsComponent } from './department-appeals.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const base = `${environment.apiUrl}/appeals`;
const envelope = <T>(data: T) => ({ success: true, status: 200, data });

const item = (over: Partial<AppealListItem> = {}): AppealListItem => ({
  id: 'a1b2c3d4-0000-0000-0000-000000000001',
  performanceEvaluationId: 'ev1',
  evaluationPeriodId: 'p1',
  evaluationPeriodName: 'Tháng 10/2026',
  appealType: 'WORK',
  workId: 'w1',
  workCode: 'WK-1018',
  workTitle: 'Mở thẻ tín dụng',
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
  dmNote: 'Xác nhận lệch CIF',
  resolvedByEmployeeName: null,
  note: null,
  ...over,
});

describe('DepartmentAppealsComponent', () => {
  let http: HttpTestingController;
  const user = signal<AuthenticatedUser | null>(null);

  const flushInitial = (items: AppealListItem[] = [item()], forwardedCount = 0) => {
    http.expectOne(`${environment.apiUrl}/evaluations/periods`).flush(envelope([]));
    http.expectOne(`${environment.apiUrl}/employees/job-positions`).flush(envelope([]));
    const calls = http.match((r) => r.url === base);
    calls[0].flush(envelope({ items, totalCount: items.length, page: 1, pageSize: 20 }));
    calls[1].flush(envelope({ items: [], totalCount: items.length, page: 1, pageSize: 1 }));
    calls[2].flush(envelope({ items: [], totalCount: 0, page: 1, pageSize: 1 }));
    if (calls[3]) {
      calls[3].flush(envelope({ items: [], totalCount: forwardedCount, page: 1, pageSize: 1 }));
    }
  };

  beforeEach(async () => {
    user.set({
      id: 'bm1',
      email: 'bm@test.local',
      fullName: 'BM',
      roles: [],
      permissions: ['VERIFICATION_DECIDE', 'EVALUATION_FINALIZE'],
    });
    await TestBed.configureTestingModule({
      imports: [DepartmentAppealsComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser: user.asReadonly() } },
      ],
    })
      .overrideComponent(DepartmentAppealsComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  it('shows Submit to Head Office button for BM when forwarded work appeals exist and submits batch', () => {
    const fixture = TestBed.createComponent(DepartmentAppealsComponent);
    fixture.detectChanges();
    flushInitial([item()], 2);
    fixture.detectChanges();

    const hoBtn: HTMLButtonElement = fixture.nativeElement.querySelector('.ho-submit-btn');
    expect(hoBtn).toBeTruthy();
    expect(hoBtn.textContent).toContain('Gửi lên Hội sở (2)');

    hoBtn.click();
    fixture.detectChanges();
    const confirmBtn: HTMLButtonElement = fixture.nativeElement.querySelector(
      '.ho-confirm-modal .button-primary',
    );
    confirmBtn.click();

    const req = http.expectOne(`${base}/work/submit-to-head-office`);
    expect(req.request.method).toBe('POST');
    req.flush(
      envelope({
        processedCount: 2,
        updatedWorkCodes: ['WK-1018'],
        recalculatedEvaluationIds: ['ev1'],
        appeals: [],
      }),
    );

    // Reload after submit
    for (const c of http.match((r) => r.url === base)) {
      c.flush(envelope({ items: [], totalCount: 0, page: 1, pageSize: 20 }));
    }
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('2');
  });

  it('hides Submit to Head Office button for DM/QA without EVALUATION_FINALIZE and switches VI/EN', () => {
    user.set({
      id: 'qa1',
      email: 'qa@test.local',
      fullName: 'QA',
      roles: [],
      permissions: ['RISK_EVENT_REVERSE'],
    });
    const fixture = TestBed.createComponent(DepartmentAppealsComponent);
    fixture.detectChanges();
    flushInitial([item()]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.ho-submit-btn')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('Khiếu nại');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Appeals');
  });

  it('navigates to detail page on row click', () => {
    const router = TestBed.inject(Router);
    const nav = spyOn(router, 'navigate').and.returnValue(Promise.resolve(true));
    const fixture = TestBed.createComponent(DepartmentAppealsComponent);
    fixture.detectChanges();
    const row = item();
    flushInitial([row], 0);
    fixture.detectChanges();

    fixture.nativeElement.querySelector('tbody tr').click();
    expect(nav).toHaveBeenCalledWith(['/appeals/department/detail'], {
      state: { appealId: row.id },
    });
  });

  it('labels an appeal decided after the period locked', () => {
    const fixture = TestBed.createComponent(DepartmentAppealsComponent);
    fixture.detectChanges();
    flushInitial([item({ isPostLockException: true })], 0);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Ngoại lệ sau khóa kỳ');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Post-lock exception');
  });
});
