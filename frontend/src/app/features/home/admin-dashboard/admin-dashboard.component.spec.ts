import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../../environments/environment';
import { AdminDashboard } from '../../../core/admin-dashboard.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AdminDashboardComponent } from './admin-dashboard.component';

const SAMPLE_DASHBOARD: AdminDashboard = {
  asOf: '2026-12-17T13:05:00Z',
  accounts: {
    totalCount: 45,
    activeCount: 44,
    lockedCount: 1,
    terminatedCount: 0,
    employeesWithoutAccountCount: 2,
    byBranch: [
      {
        branchId: 'b2',
        branchCode: 'CN-HL',
        branchName: 'Chi nhánh Hoà Lạc',
        activeCount: 10,
        lockedCount: 0,
      },
      {
        branchId: 'b1',
        branchCode: 'CN-HN',
        branchName: 'Chi nhánh Phố Cổ',
        activeCount: 34,
        lockedCount: 1,
      },
      {
        branchId: null,
        branchCode: null,
        branchName: null,
        activeCount: 1,
        lockedCount: 0,
      },
    ],
    byRole: [
      {
        roleId: 'r1',
        roleCode: 'EMPLOYEE',
        roleName: 'Nhân viên',
        accountCount: 32,
        byBranch: [
          { branchId: 'b2', accountCount: 8 },
          { branchId: 'b1', accountCount: 24 },
        ],
      },
      {
        roleId: 'r2',
        roleCode: 'SYSTEM_ADMIN',
        roleName: 'Quản trị hệ thống',
        accountCount: 1,
        byBranch: [
          { branchId: 'b2', accountCount: 0 },
          { branchId: 'b1', accountCount: 1 },
        ],
      },
    ],
  },
  catalog: {
    kpis: {
      totalCount: 26,
      activeCount: 24,
      draftCount: 1,
      pendingApprovalCount: 0,
      rejectedCount: 1,
    },
    evaluationProfiles: {
      totalCount: 4,
      activeCount: 3,
      draftCount: 1,
      pendingApprovalCount: 0,
      rejectedCount: 0,
    },
    workTypes: { totalCount: 18, activeCount: 17, unassignedPositionCount: 2 },
  },
  imports: {
    totalBatches: 3,
    batchesWithErrors: 1,
    totalErrorRows: 5,
    latestBatch: {
      id: 'imp-1',
      fileType: 'TRANSACTION',
      fileName: '06_Giao_dich.xlsx',
      totalRows: 23,
      importedRows: 18,
      errorRows: 5,
      importedAt: '2026-12-16T08:00:00Z',
    },
  },
  recentAuditLogs: [
    {
      id: 'log-1',
      entityName: 'RolePermissions',
      entityId: 'role-1',
      action: 'Update',
      actorName: 'Quản trị hệ thống',
      occurredAt: '2026-12-17T09:15:00Z',
      changedColumns: ['Permissions'],
    },
    {
      id: 'log-2',
      entityName: 'Account',
      entityId: 'acc-1',
      action: 'Create',
      actorName: null,
      occurredAt: '2026-12-17T08:00:00Z',
      changedColumns: null,
    },
    {
      id: 'log-3',
      entityName: 'WorkType',
      entityId: 'wt-1',
      action: 'SoftDelete',
      actorName: 'Admin',
      occurredAt: '2026-12-17T07:00:00Z',
      changedColumns: null,
    },
  ],
};

describe('AdminDashboardComponent', () => {
  let fixture: ComponentFixture<AdminDashboardComponent>;
  let http: HttpTestingController;
  let i18n: I18nService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [AdminDashboardComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
    i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    fixture = TestBed.createComponent(AdminDashboardComponent);
  });

  afterEach(() => {
    http.verify();
    i18n.setLanguage('vi');
  });

  function el(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  it('shows loading state then renders cards, attention banner, audit logs, distribution and shortcuts', () => {
    fixture.detectChanges();
    expect(el().textContent).toContain(i18n.localization.adminDashboard.loading);

    const req = http.expectOne(`${environment.apiUrl}/admin-dashboard`);
    req.flush({ success: true, status: 200, data: SAMPLE_DASHBOARD });
    fixture.detectChanges();

    expect(el().querySelectorAll('.card').length).toBe(4);
    expect(el().querySelector('.attention-banner')?.textContent).toContain(
      '2 nhân sự chưa cấp tài khoản',
    );
    expect(el().querySelector('.attention-banner')?.textContent).toContain(
      '1 tài khoản đang bị khóa',
    );
    expect(el().querySelectorAll('.audit-table tbody tr').length).toBe(3);
    expect(el().querySelector('.role-matrix')?.textContent).toContain('Hoà Lạc');
    expect(el().querySelector('.role-matrix')?.textContent).toContain('Phố Cổ');
    expect(el().querySelector('.role-matrix')?.textContent).toContain('Nhân viên');
    const roleLink = el().querySelector('.role-matrix .role-link') as HTMLAnchorElement;
    expect(roleLink.getAttribute('href')).toContain('roleId=r1');
    expect(roleLink.getAttribute('href')).not.toContain('branchId=');
    const cellLinks = [...el().querySelectorAll('.role-matrix .count-link')] as HTMLAnchorElement[];
    expect(cellLinks[0].textContent?.trim()).toBe('8');
    expect(cellLinks[0].getAttribute('href')).toContain('roleId=r1');
    expect(cellLinks[0].getAttribute('href')).toContain('branchId=b2');
    expect(cellLinks[1].textContent?.trim()).toBe('24');
    expect(cellLinks[1].getAttribute('href')).toContain('branchId=b1');
    expect(el().textContent).toContain('06_Giao_dich.xlsx');
    expect(el().querySelector('.shortcut-chip')).toBeNull();
  });

  it('opens and closes the audit detail side drawer when clicking an audit row', () => {
    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/admin-dashboard`)
      .flush({ success: true, status: 200, data: SAMPLE_DASHBOARD });
    fixture.detectChanges();

    const firstRow = el().querySelector('.audit-table tbody tr') as HTMLTableRowElement;
    firstRow.click();
    fixture.detectChanges();

    const detailReq = http.expectOne(`${environment.apiUrl}/audit-logs/log-1`);
    detailReq.flush({
      success: true,
      status: 200,
      data: {
        id: 'log-1',
        entityName: 'RolePermissions',
        entityId: 'role-1',
        action: 'Update',
        actorId: 'a1',
        actorName: 'Quản trị hệ thống',
        ipAddress: '127.0.0.1',
        userAgent: 'Chrome',
        httpMethod: 'PUT',
        requestPath: '/roles/role-1/permission-matrix',
        traceId: 'trace-1',
        occurredAt: '2026-12-17T09:15:00Z',
        changedColumns: ['Permissions'],
        oldValues: { Permissions: [] },
        newValues: { Permissions: ['WORK_READ'] },
      },
    });
    fixture.detectChanges();

    expect(el().querySelector('app-admin-audit-detail-drawer .drawer')).not.toBeNull();
    expect(firstRow.classList.contains('is-selected')).toBeTrue();

    // Clicking the same row again closes the drawer
    firstRow.click();
    fixture.detectChanges();
    expect(el().querySelector('app-admin-audit-detail-drawer .drawer')).toBeNull();
  });

  it('hides attention banner and renders empty states when there are no issues or logs', () => {
    const clean: AdminDashboard = {
      asOf: '2026-12-17T13:05:00Z',
      accounts: {
        totalCount: 5,
        activeCount: 5,
        lockedCount: 0,
        terminatedCount: 0,
        employeesWithoutAccountCount: 0,
        byBranch: [],
        byRole: [],
      },
      catalog: {
        kpis: {
          totalCount: 5,
          activeCount: 5,
          draftCount: 0,
          pendingApprovalCount: 0,
          rejectedCount: 0,
        },
        evaluationProfiles: {
          totalCount: 2,
          activeCount: 2,
          draftCount: 0,
          pendingApprovalCount: 0,
          rejectedCount: 0,
        },
        workTypes: { totalCount: 4, activeCount: 4, unassignedPositionCount: 0 },
      },
      imports: { totalBatches: 0, batchesWithErrors: 0, totalErrorRows: 0, latestBatch: null },
      recentAuditLogs: [],
    };

    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/admin-dashboard`)
      .flush({ success: true, status: 200, data: clean });
    fixture.detectChanges();

    expect(el().querySelector('.attention-banner')).toBeNull();
    expect(el().querySelectorAll('.card-pill').length).toBe(0);
    expect(el().textContent).toContain(i18n.localization.adminDashboard.audit.empty);
    expect(el().textContent).toContain(i18n.localization.adminDashboard.catalog.noImport);
  });

  it('renders error state and retries when clicking retry button', () => {
    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/admin-dashboard`)
      .flush({ success: false, status: 500 }, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();

    expect(el().querySelector('.state-box.error')?.textContent).toContain(
      i18n.localization.adminDashboard.loadError,
    );

    (el().querySelector('.retry-btn') as HTMLButtonElement).click();
    fixture.detectChanges();

    http
      .expectOne(`${environment.apiUrl}/admin-dashboard`)
      .flush({ success: true, status: 200, data: SAMPLE_DASHBOARD });
    fixture.detectChanges();

    expect(el().querySelector('.state-box.error')).toBeNull();
    expect(el().querySelectorAll('.card').length).toBe(4);
  });

  it('switches labels live between Vietnamese and English and reloads on refresh', () => {
    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/admin-dashboard`)
      .flush({ success: true, status: 200, data: SAMPLE_DASHBOARD });
    fixture.detectChanges();

    expect(el().querySelector('h1')?.textContent).toContain('Tổng quan quản trị hệ thống');

    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(el().querySelector('h1')?.textContent).toContain('System Administration Overview');
    expect(el().textContent).toContain('Account distribution');

    (el().querySelector('.refresh-btn') as HTMLButtonElement).click();
    fixture.detectChanges();
    http
      .expectOne(`${environment.apiUrl}/admin-dashboard`)
      .flush({ success: true, status: 200, data: SAMPLE_DASHBOARD });
    fixture.detectChanges();
  });
});
