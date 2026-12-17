import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { AdminDashboard } from './admin-dashboard.models';
import { AdminDashboardService } from './admin-dashboard.service';

describe('AdminDashboardService', () => {
  let service: AdminDashboardService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AdminDashboardService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('fetches GET /admin-dashboard and unwraps ApiResponse.data', () => {
    const payload: AdminDashboard = {
      asOf: '2026-12-17T13:00:00Z',
      accounts: {
        totalCount: 45,
        activeCount: 44,
        lockedCount: 1,
        terminatedCount: 0,
        employeesWithoutAccountCount: 2,
        byBranch: [],
        byRole: [],
      },
      catalog: {
        kpis: {
          totalCount: 26,
          activeCount: 25,
          draftCount: 1,
          pendingApprovalCount: 0,
          rejectedCount: 0,
        },
        evaluationProfiles: {
          totalCount: 4,
          activeCount: 4,
          draftCount: 0,
          pendingApprovalCount: 0,
          rejectedCount: 0,
        },
        workTypes: { totalCount: 18, activeCount: 18, unassignedPositionCount: 0 },
      },
      imports: { totalBatches: 1, batchesWithErrors: 0, totalErrorRows: 0, latestBatch: null },
      recentAuditLogs: [],
    };

    let received: AdminDashboard | undefined;
    service.get().subscribe((data) => (received = data));

    const req = http.expectOne(`${environment.apiUrl}/admin-dashboard`);
    expect(req.request.method).toBe('GET');
    req.flush({ success: true, status: 200, data: payload });

    expect(received).toEqual(payload);
  });

  it('propagates HTTP errors without returning mock data', () => {
    let status = 0;
    service.get().subscribe({
      next: () => fail('expected error'),
      error: (err: { status: number }) => (status = err.status),
    });

    const req = http.expectOne(`${environment.apiUrl}/admin-dashboard`);
    req.flush({ success: false, status: 403 }, { status: 403, statusText: 'Forbidden' });

    expect(status).toBe(403);
  });
});
