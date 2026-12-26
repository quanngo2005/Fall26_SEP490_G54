import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { SaveTargetChanges } from './target-change.models';
import { TargetChangeService } from './target-change.service';

describe('TargetChangeService', () => {
  const own = `${environment.apiUrl}/target-assignments/employee-plan`;
  const branch = `${environment.apiUrl}/target-assignments/change-requests`;
  let service: TargetChangeService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(TargetChangeService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const ok = <T>(data: T) => ({ success: true, status: 200, data });

  it('reads what a change starts from and saves it', () => {
    let codes: string[] = [];
    service.adjustment('d1', 2026).subscribe((a) => (codes = a.kpis.map((k) => k.code)));
    const get = http.expectOne((r) => r.url === `${own}/adjustment`);
    expect(get.request.params.toString()).toBe('departmentId=d1&year=2026');
    get.flush(ok({ kpis: [{ code: 'KPI_A' }] }));
    expect(codes).toEqual(['KPI_A']);

    const changes: SaveTargetChanges = {
      departmentId: 'd1',
      year: 2026,
      kind: 'MONTH',
      period: 'M11',
      reasonType: 'REASSIGN',
      reason: 'Thu hồi hồ sơ',
      cells: [{ kpiId: 'k', employeeId: 'a', from: 8, to: 6 }],
    };
    let sent: readonly string[] = [];
    service.save(changes).subscribe((r) => (sent = r.requested));
    const post = http.expectOne({ method: 'POST', url: `${own}/changes` });
    expect(post.request.body).toEqual(changes);
    post.flush(ok({ applied: [], requested: ['KPI_A'] }));
    expect(sent).toEqual(['KPI_A']);
  });

  it('lists the requests of a department and takes one back', () => {
    let n = 0;
    service.sent('d1').subscribe((list) => (n = list.length));
    http
      .expectOne((r) => r.url === `${own}/requests` && r.params.get('departmentId') === 'd1')
      .flush(ok([{ id: 'r1' }]));
    expect(n).toBe(1);

    let done = false;
    service.withdraw('r1').subscribe(() => (done = true));
    http.expectOne({ method: 'DELETE', url: `${own}/requests/r1` }).flush(null);
    expect(done).toBeTrue();
  });

  it('lists, opens and answers the requests of a branch', () => {
    service.received('b1').subscribe();
    http
      .expectOne((r) => r.url === branch && r.params.get('branchId') === 'b1')
      .flush(ok([{ id: 'r1' }]));
    service.detail('r1').subscribe();
    http.expectOne(`${branch}/r1`).flush(ok({ request: { id: 'r1' } }));

    let status = '';
    service.decide('r1', 'reject', 'Chưa rõ').subscribe((r) => (status = r.status));
    const post = http.expectOne({ method: 'POST', url: `${branch}/r1/reject` });
    expect(post.request.body).toEqual({ note: 'Chưa rõ' });
    post.flush(ok({ status: 'REJECTED' }));
    expect(status).toBe('REJECTED');
  });

  it('fails on an empty envelope instead of inventing data', () => {
    let error: unknown = null;
    service.sent('d1').subscribe({ error: (e: unknown) => (error = e) });
    http
      .expectOne((r) => r.url === `${own}/requests`)
      .flush({ success: true, status: 200, data: null, message: 'Trống' });
    expect(error).toEqual(jasmine.any(Error));
  });
});
