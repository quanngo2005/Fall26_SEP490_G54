import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter, RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { VerificationDossier } from '../../core/verification.models';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { ReviewVerifyComponent } from './review-verify.component';
import { FakeRouteState, provideRouteState } from '../../core/route-state.testing';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const id = 'f104d588-41e2-45e0-8fa8-617066e4a2d8';
const base = `${environment.apiUrl}/verifications/${id}`;
const dossier: VerificationDossier = {
  submissionId: id,
  submissionCode: '#SUB-WRK-1-V1',
  submissionNo: 1,
  workId: 'w1',
  workCode: 'WRK-1',
  workTitle: 'Mở thẻ tín dụng',
  submitter: {
    employeeId: 'e1',
    employeeCode: 'NV004',
    fullName: 'Lê Minh Châu',
    jobPosition: 'Chuyên viên',
    department: 'Nhóm KD 1',
  },
  submittedAt: '2026-10-05T16:30:15+00:00',
  kpiItem: {
    kpiDefinitionId: 'k1',
    kpiCode: 'HDV',
    kpiName: 'Huy động vốn',
    declaredValue: 15,
    unit: 'thẻ',
  },
  narrative: 'Đã hoàn tất.',
  evidenceFiles: [],
  controlStandards: [{ id: 'STD-01', name: 'Khớp đối soát', passed: true }],
  status: 'SUBMITTED',
};

type Internals = {
  selectDecision(decision: string): void;
  decision(): string | null;
  feedback: { (): string; set(value: string): void };
  deadline: { (): string; set(value: string): void };
  openConfirm(): void;
  confirm(): void;
  confirmOpen(): boolean;
};

describe('ReviewVerifyComponent', () => {
  let http: HttpTestingController;
  let routeState: FakeRouteState;

  const open = (withId = true) => {
    if (withId) routeState.set({ submissionId: id });
    const fixture = TestBed.createComponent(ReviewVerifyComponent);
    fixture.detectChanges();
    return fixture;
  };
  const load = (fixture: ReturnType<typeof open>, data: VerificationDossier = dossier) => {
    http.expectOne(`${base}/dossier`).flush({ success: true, status: 200, data });
    http.expectOne(`${base}/history`).flush({ success: true, status: 200, data: [] });
    fixture.detectChanges();
  };
  const internals = (fixture: ReturnType<typeof open>) =>
    fixture.componentInstance as unknown as Internals;

  beforeEach(async () => {
    const state = provideRouteState();
    routeState = state.fake;
    await TestBed.configureTestingModule({
      imports: [ReviewVerifyComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        ...state.providers,
      ],
    })
      .overrideComponent(ReviewVerifyComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).setLanguage('vi');
  });

  afterEach(() => http.verify());

  const queueUrl = (page: number) => `${environment.apiUrl}/verifications?page=${page}`;

  it('pages through the queue and links the selected submission to its dossier', () => {
    const fixture = open(false);
    const request = http.expectOne(queueUrl(1));
    expect(request.request.method).toBe('GET');
    const item = {
      submissionId: id,
      submissionCode: dossier.submissionCode,
      workTitle: dossier.workTitle,
      submitterName: dossier.submitter.fullName,
      submittedAt: dossier.submittedAt,
      status: dossier.status,
    };
    const data = { items: [item], page: 1, pageSize: 20, totalCount: 21 };
    request.flush({ success: true, data });
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Hồ sơ chờ thẩm định');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(root.textContent).toContain('Submissions awaiting verification');
    const next = root.querySelector<HTMLButtonElement>('.queue-pagination button:last-child');
    expect(next?.textContent).toContain('Next page');
    next?.click();
    http.expectOne(queueUrl(2)).flush({ success: true, data: { ...data, page: 2 } });
    fixture.detectChanges();

    const link = fixture.debugElement.query(By.directive(RouterLink));
    expect(link.nativeElement.textContent).toContain(dossier.workTitle);
    expect(link.injector.get(RouterLink).state).toEqual({ submissionId: id });
    routeState.set({ submissionId: id });
    load(fixture);
    expect(root.querySelector('h1')?.textContent).toContain(dossier.workTitle);
    expect(root.textContent).not.toContain('Submissions awaiting verification');
  });

  it('shows a queue error with retry and a real empty response', () => {
    const fixture = open(false);
    http.expectOne(queueUrl(1)).flush(null, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Không tải được danh sách');
    root.querySelector<HTMLButtonElement>('[role="alert"] button')?.click();
    http.expectOne(queueUrl(1)).flush({
      success: true,
      data: { items: [], page: 1, pageSize: 20, totalCount: 0 },
    });
    fixture.detectChanges();
    expect(root.textContent).toContain('Không có hồ sơ chờ thẩm định.');
  });

  it('loads the dossier and history from the real endpoints', () => {
    const fixture = open();
    load(fixture);
    const root: HTMLElement = fixture.nativeElement;
    expect(root.textContent).toContain('Mở thẻ tín dụng');
    expect(root.textContent).toContain('Lê Minh Châu');
    expect(root.textContent).not.toContain('Nguyễn Tiến Thành');
  });

  it('shows an error with retry instead of a fallback dossier', () => {
    const fixture = open();
    http.expectOne(`${base}/dossier`).flush(null, { status: 500, statusText: 'Server Error' });
    // forkJoin cancels the sibling history request when the dossier fails.
    expect(http.match(`${base}/history`).length).toBeLessThanOrEqual(1);
    fixture.detectChanges();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Không thể tải');
    expect(root.textContent).not.toContain('Mở thẻ tín dụng');
    root.querySelector<HTMLButtonElement>('[role="alert"] button')?.click();
    load(fixture);
    expect(root.textContent).toContain('Mở thẻ tín dụng');
  });

  it('shows a not-found state for 404', () => {
    const fixture = open();
    http
      .expectOne(`${base}/dossier`)
      .flush(
        { success: false, status: 404, errorCode: 'NOT_FOUND' },
        { status: 404, statusText: 'Not Found' },
      );
    http.match(`${base}/history`);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Không tìm thấy hồ sơ');
  });

  it('validates feedback and deadline before posting, then posts the documented payload', () => {
    const fixture = open();
    load(fixture);
    const cmp = internals(fixture);
    cmp.selectDecision('REVISION_REQUIRED');
    cmp.feedback.set('ngắn');
    cmp.openConfirm();
    expect(cmp.confirmOpen()).toBeFalse();
    cmp.feedback.set('Thiếu chữ ký trang 3 của hồ sơ.');
    cmp.deadline.set('2000-01-01T10:00');
    cmp.openConfirm();
    expect(cmp.confirmOpen()).toBeFalse();
    cmp.deadline.set('2999-01-01T10:00');
    cmp.openConfirm();
    expect(cmp.confirmOpen()).toBeTrue();

    cmp.confirm();
    const post = http.expectOne(`${base}/decision`);
    expect(post.request.method).toBe('POST');
    expect(post.request.body.decision).toBe('REVISION_REQUIRED');
    expect(post.request.body.feedback).toBe('Thiếu chữ ký trang 3 của hồ sơ.');
    expect(post.request.body.resubmitDeadline).toMatch(/^2999-01-01T.*Z$/);
    expect(post.request.body.checklistResults).toEqual([{ standardId: 'STD-01', isPassed: true }]);
    post.flush({
      success: true,
      status: 200,
      data: {
        verificationId: 'v1',
        decision: 'REVISION_REQUIRED',
        submissionStatus: 'UNDER_REVIEW',
        workStatus: 'IN_PROGRESS',
        verifiedAt: '2026-10-06T09:15:00+00:00',
        message: 'Đã ghi nhận.',
      },
    });
    load(fixture, { ...dossier, status: 'UNDER_REVIEW' });
    expect(fixture.nativeElement.querySelector('.notice')?.textContent).toContain('Đã ghi nhận.');
    expect(cmp.decision()).toBeNull();
    expect(cmp.feedback()).toBe('');
    expect(cmp.deadline()).toBe('');
  });

  it('maps the maker-checker error code to a localized message', () => {
    const fixture = open();
    load(fixture);
    const cmp = internals(fixture);
    cmp.selectDecision('APPROVED');
    cmp.openConfirm();
    cmp.confirm();
    http
      .expectOne(`${base}/decision`)
      .flush(
        { success: false, status: 422, errorCode: 'MAKER_CANNOT_BE_CHECKER', message: 'x' },
        { status: 422, statusText: 'Unprocessable' },
      );
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.notice.is-error')?.textContent).toContain(
      'tự thẩm duyệt',
    );
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.notice.is-error')?.textContent).toContain(
      'cannot verify their own',
    );
  });

  it('maps the missing-target error code to a localized message', () => {
    const fixture = open();
    load(fixture);
    const cmp = internals(fixture);
    cmp.selectDecision('APPROVED');
    cmp.openConfirm();
    cmp.confirm();
    http
      .expectOne(`${base}/decision`)
      .flush(
        { success: false, status: 409, errorCode: 'KPI_TARGET_NOT_ASSIGNED', message: 'x' },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.notice.is-error')?.textContent).toContain(
      'chưa có chỉ tiêu',
    );
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.notice.is-error')?.textContent).toContain(
      'has no active target',
    );
  });

  it('maps KPI_ALREADY_CONTRIBUTED and PERIOD_LOCKED to localized messages', () => {
    const fixture = open();
    load(fixture);
    const cmp = internals(fixture);
    cmp.selectDecision('APPROVED');
    cmp.openConfirm();
    cmp.confirm();
    http
      .expectOne(`${base}/decision`)
      .flush(
        { success: false, status: 409, errorCode: 'KPI_ALREADY_CONTRIBUTED', message: 'x' },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.notice.is-error')?.textContent).toContain(
      'đã được ghi nhận kết quả KPI',
    );

    cmp.openConfirm();
    cmp.confirm();
    http
      .expectOne(`${base}/decision`)
      .flush(
        { success: false, status: 409, errorCode: 'PERIOD_LOCKED', message: 'x' },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.notice.is-error')?.textContent).toContain(
      'đã bị khóa hoặc đóng',
    );
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.notice.is-error')?.textContent).toContain(
      'locked or closed',
    );
  });

  it('strips internal METRICS_JSON comments from narrative and allows approving works without a KPI', () => {
    const fixture = open();
    load(fixture, {
      ...dossier,
      kpiItem: null,
      narrative: 'Đã hoàn thành.\n\n<!-- METRICS_JSON: [{"KpiDefinitionId":"k1","Value":1}] -->',
    });
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('.narrative')?.textContent?.trim()).toBe('Đã hoàn thành.');
    expect(root.textContent).not.toContain('METRICS_JSON');

    const cmp = internals(fixture);
    cmp.selectDecision('APPROVED');
    cmp.openConfirm();
    expect(cmp.confirmOpen()).toBeTrue();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(cmp.confirmOpen()).toBeFalse();
  });

  it('applies semantic badge classes in history and previews attached evidence files', () => {
    const fixture = open();
    http.expectOne(`${base}/dossier`).flush({
      success: true,
      status: 200,
      data: {
        ...dossier,
        evidenceFiles: [
          {
            fileId: 'ev-1',
            fileName: 'hop-dong.pdf',
            fileSize: 1024,
            mimeType: 'application/pdf',
            previewUrl: '/evidence/ev-1/preview',
            downloadUrl: '/evidence/ev-1/download',
          },
        ],
      },
    });
    http.expectOne(`${base}/history`).flush({
      success: true,
      status: 200,
      data: [
        {
          verificationId: 'v-rev',
          resultSubmissionId: id,
          roundNo: 1,
          decision: 'REVISION_REQUIRED',
          comment: 'Bổ sung',
          verifierEmployeeId: 'e2',
          verifierFullName: 'QA',
          verifiedAt: '2026-10-06T09:15:00+00:00',
        },
        {
          verificationId: 'v-rej',
          resultSubmissionId: id,
          roundNo: 2,
          decision: 'REJECTED',
          comment: 'Sai số liệu',
          verifierEmployeeId: 'e2',
          verifierFullName: 'QA',
          verifiedAt: '2026-10-07T09:15:00+00:00',
        },
      ],
    });
    fixture.detectChanges();

    const root: HTMLElement = fixture.nativeElement;
    const badges = Array.from(
      root.querySelectorAll('.verify-grid table:last-of-type .status-badge'),
    );
    expect(badges[0].classList.contains('is-warning')).toBeTrue();
    expect(badges[1].classList.contains('is-danger')).toBeTrue();

    const previewBtn = root.querySelector<HTMLButtonElement>('.file-preview-btn');
    expect(previewBtn).not.toBeNull();
    previewBtn?.click();
    http
      .expectOne(`${environment.apiUrl}/evidence/ev-1/preview`)
      .flush(null, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(root.querySelector('.field-error')?.textContent).toContain(
      'Không thể mở tệp minh chứng',
    );
  });

  it('hides the decision form for a submission that can no longer be decided', () => {
    const fixture = open();
    load(fixture, { ...dossier, status: 'APPROVED' });
    expect(fixture.nativeElement.querySelector('form.decision-form')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('không ở trạng thái chờ thẩm định');
  });
});
