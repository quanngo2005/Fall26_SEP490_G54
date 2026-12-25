import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { UnitDashboardService } from './unit-dashboard.service';

describe('UnitDashboardService', () => {
  const url = `${environment.apiUrl}/unit-dashboards`;
  let service: UnitDashboardService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(UnitDashboardService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reads the own unit without a period and another unit with one', () => {
    let name = '';
    service.get(null, null).subscribe((data) => (name = data.unit.name));
    http
      .expectOne(`${url}/me`)
      .flush({ success: true, status: 200, data: { unit: { name: 'PGD Cổ Linh' } } });
    expect(name).toBe('PGD Cổ Linh');

    service.get('unit-1', '2027-Q1').subscribe();
    http.expectOne(`${url}/unit-1?period=2027-Q1`).flush({ success: true, status: 200, data: {} });
  });

  it('reads the trend, the file and the ledger of a person', () => {
    service.trend('unit-1', '2027-01').subscribe();
    http
      .expectOne(`${url}/unit-1/trend?period=2027-01`)
      .flush({ success: true, status: 200, data: {} });

    let size = 0;
    service.export('unit-1', '2027-01').subscribe((blob) => (size = blob.size));
    http.expectOne(`${url}/unit-1/export?period=2027-01`).flush(new Blob(['abc']));
    expect(size).toBe(3);

    service.ledger('person-1', 'period-1', 'kpi-1', 20).subscribe();
    http
      .expectOne(
        `${environment.apiUrl}/performance-dashboard/employees/person-1/ledger?periodId=period-1&kpiId=kpi-1&pageSize=20`,
      )
      .flush({ success: true, status: 200, data: {} });
  });

  it('reports an envelope without data as an error', () => {
    let failed = false;
    service.get(null, null).subscribe({ error: () => (failed = true) });
    http.expectOne(`${url}/me`).flush({ success: true, status: 200, data: null });
    expect(failed).toBeTrue();
  });
});
