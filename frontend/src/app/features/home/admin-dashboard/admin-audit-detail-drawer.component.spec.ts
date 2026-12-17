import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../environments/environment';
import { AuditLogDetail } from '../../../core/audit-log.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AdminAuditDetailDrawerComponent } from './admin-audit-detail-drawer.component';

const SAMPLE_DETAIL: AuditLogDetail = {
  id: 'log-1',
  entityName: 'RolePermissions',
  entityId: 'role-1',
  action: 'Update',
  actorId: 'actor-1',
  actorName: 'Quản trị hệ thống',
  ipAddress: '127.0.0.1',
  userAgent: 'Chrome',
  httpMethod: 'PUT',
  requestPath: '/roles/role-1/permission-matrix',
  traceId: 'trace-1',
  occurredAt: '2026-12-17T09:15:00Z',
  changedColumns: ['Permissions'],
  oldValues: { Permissions: ['WORK_READ'] },
  newValues: { Permissions: ['WORK_READ', 'KPI_READ'] },
};

describe('AdminAuditDetailDrawerComponent', () => {
  let fixture: ComponentFixture<AdminAuditDetailDrawerComponent>;
  let http: HttpTestingController;
  let i18n: I18nService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [AdminAuditDetailDrawerComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    fixture = TestBed.createComponent(AdminAuditDetailDrawerComponent);
  });

  afterEach(() => {
    http.verify();
    i18n.setLanguage('vi');
  });

  function el(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  it('stays closed when logId is null', () => {
    fixture.detectChanges();
    expect(el().querySelector('.drawer')).toBeNull();
  });

  it('loads audit detail and renders general, request, and change rows', () => {
    fixture.componentRef.setInput('logId', 'log-1');
    fixture.detectChanges();

    const req = http.expectOne(`${environment.apiUrl}/audit-logs/log-1`);
    expect(req.request.method).toBe('GET');
    req.flush({ success: true, status: 200, data: SAMPLE_DETAIL });
    fixture.detectChanges();

    expect(el().querySelector('.drawer')).not.toBeNull();
    expect(el().textContent).toContain('RolePermissions');
    expect(el().textContent).toContain('/roles/role-1/permission-matrix');
    expect(el().querySelectorAll('.change-table tbody tr').length).toBe(1);
    expect(el().querySelector('.view-full-link')).not.toBeNull();
  });

  it('shows not-found error on 404 and load-failed error on 500', () => {
    fixture.componentRef.setInput('logId', 'missing');
    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/audit-logs/missing`)
      .flush({ success: false, status: 404 }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(el().querySelector('.state-error')?.textContent).toContain(
      i18n.localization.auditLog.detail.notFound,
    );

    fixture.componentRef.setInput('logId', 'broken');
    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/audit-logs/broken`)
      .flush({ success: false, status: 500 }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    expect(el().querySelector('.state-error')?.textContent).toContain(
      i18n.localization.auditLog.detail.loadFailed,
    );
  });

  it('emits closed on close button click, backdrop click, and Escape key', () => {
    let closes = 0;
    fixture.componentInstance.closed.subscribe(() => closes++);

    fixture.componentRef.setInput('logId', 'log-1');
    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/audit-logs/log-1`)
      .flush({ success: true, status: 200, data: SAMPLE_DETAIL });
    fixture.detectChanges();

    (el().querySelector('.icon-button') as HTMLButtonElement).click();
    (el().querySelector('.drawer-backdrop') as HTMLElement).click();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(closes).toBe(3);
  });
});
