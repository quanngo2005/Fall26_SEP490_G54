import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import {
  KPI_ID,
  MONTH_ID,
  salesDashboard,
  salesKpiDetail,
} from '../features/home/sales-dashboard/sales-dashboard-fixtures.spec';
import { SalesDashboardService } from './sales-dashboard.service';

describe('SalesDashboardService', () => {
  const url = `${environment.apiUrl}/my-dashboard/sales`;
  let service: SalesDashboardService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(SalesDashboardService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reads the dashboard from the root resource and preserves empty arrays and null fields', () => {
    const data = { ...salesDashboard, trend: [], dataDate: null };
    const next = jasmine.createSpy('next');
    service.get().subscribe(next);
    const request = http.expectOne(url);
    expect(request.request.method).toBe('GET');
    expect(request.request.body).toBeNull();
    request.flush({ success: true, status: 200, data });
    expect(next).toHaveBeenCalledOnceWith(data);
  });

  it('reads a single KPI and sends the selected period on both endpoints', () => {
    const next = jasmine.createSpy('next');
    service.get(MONTH_ID).subscribe();
    http
      .expectOne(`${url}?periodId=${MONTH_ID}`)
      .flush({ success: true, status: 200, data: salesDashboard });
    service.getKpi(KPI_ID, MONTH_ID).subscribe(next);
    const request = http.expectOne(`${url}/kpis/${KPI_ID}?periodId=${MONTH_ID}`);
    expect(request.request.method).toBe('GET');
    expect(request.request.body).toBeNull();
    request.flush({ success: true, status: 200, data: salesKpiDetail });
    expect(next).toHaveBeenCalledOnceWith(salesKpiDetail);
  });

  it('downloads the export as a blob for the selected period', () => {
    const next = jasmine.createSpy('next');
    service.export(MONTH_ID).subscribe(next);
    const request = http.expectOne(`${url}/export?periodId=${MONTH_ID}`);
    expect(request.request.method).toBe('GET');
    expect(request.request.responseType).toBe('blob');
    const blob = new Blob(['xlsx']);
    request.flush(blob);
    expect(next).toHaveBeenCalledOnceWith(blob);
  });

  it('preserves the HTTP status and trace on failure', () => {
    const next = jasmine.createSpy('next');
    const error = jasmine.createSpy('error');
    service.getKpi(KPI_ID).subscribe({ next, error });
    http
      .expectOne(`${url}/kpis/${KPI_ID}`)
      .flush({ traceId: 'sales-403' }, { status: 403, statusText: 'Forbidden' });
    expect(next).not.toHaveBeenCalled();
    expect(error).toHaveBeenCalledWith(
      jasmine.objectContaining({ status: 403, error: { traceId: 'sales-403' } }),
    );
  });

  it('surfaces an invalid successful envelope as an error', () => {
    const error = jasmine.createSpy<(failure: HttpErrorResponse) => void>('error');
    service.get().subscribe({ error });
    http.expectOne(url).flush({ success: true, status: 200, data: null, traceId: 'empty' });
    expect(error).toHaveBeenCalledWith(
      jasmine.objectContaining({
        status: 200,
        error: jasmine.objectContaining({ traceId: 'empty' }),
      }),
    );
  });
});
