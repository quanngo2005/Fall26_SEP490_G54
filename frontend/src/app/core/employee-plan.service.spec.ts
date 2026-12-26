import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { EmployeePlanService } from './employee-plan.service';

describe('EmployeePlanService', () => {
  const base = `${environment.apiUrl}/target-assignments`;
  let service: EmployeePlanService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(EmployeePlanService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const ok = <T>(data: T) => ({ success: true, status: 200, data });

  it('lists the years of a department', () => {
    let years = 0;
    service.list('d1').subscribe((rows) => (years = rows.length));
    const req = http.expectOne((r) => r.url === `${base}/employee-plans`);
    expect(req.request.params.get('departmentId')).toBe('d1');
    req.flush(ok([{ year: 2027 }, { year: 2026 }]));
    expect(years).toBe(2);
  });

  it('reads one year and fails on an empty envelope instead of inventing data', () => {
    let error: unknown = null;
    service.get('d1', 2027).subscribe({ error: (e: unknown) => (error = e) });
    const req = http.expectOne((r) => r.url === `${base}/employee-plan`);
    expect(req.request.params.get('year')).toBe('2027');
    req.flush({ success: false, status: 200, data: null, message: 'Empty' });
    expect(error).toEqual(jasmine.any(Error));
  });

  it('saves cells and quarters with the department and year in the body', () => {
    service
      .saveCells('d1', 2027, [{ kpiId: 'k1', employeeId: 'e1', value: 5, source: 'USER' }])
      .subscribe();
    const cells = http.expectOne(`${base}/employee-plan/cells`);
    expect(cells.request.method).toBe('PUT');
    expect(cells.request.body).toEqual({
      departmentId: 'd1',
      year: 2027,
      cells: [{ kpiId: 'k1', employeeId: 'e1', value: 5, source: 'USER' }],
    });
    cells.flush(ok({}));

    service
      .saveQuarters('d1', 2027, [
        { kpiId: 'k1', employeeId: 'e1', quarters: [1, 2, null, null], sources: null },
      ])
      .subscribe();
    const quarters = http.expectOne(`${base}/employee-plan/quarters`);
    expect(quarters.request.method).toBe('PUT');
    expect(quarters.request.body.rows[0].quarters).toEqual([1, 2, null, null]);
    quarters.flush(ok({}));
  });

  it('saves secondary targets', () => {
    service
      .saveSecondary('d1', 2027, [{ kpiId: 'k1', employeeId: 'e1', year: 40, quarters: null }])
      .subscribe();
    const request = http.expectOne(`${base}/employee-plan/secondary`);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      departmentId: 'd1',
      year: 2027,
      rows: [{ kpiId: 'k1', employeeId: 'e1', year: 40, quarters: null }],
    });
    request.flush(ok({}));
  });

  it('reads and confirms the re-split of a BM version', () => {
    let revision: unknown = 'unset';
    service.getRevision('d1', 2026).subscribe((r) => (revision = r));
    const get = http.expectOne((r) => r.url === `${base}/employee-plan/revision`);
    expect(get.request.params.get('departmentId')).toBe('d1');
    expect(get.request.params.get('year')).toBe('2026');
    get.flush(ok(null));
    expect(revision).toBeNull();

    service
      .confirmRevision('d1', 'v3', [{ kpiId: 'k1', employeeId: 'e1', values: [180] }])
      .subscribe();
    const put = http.expectOne(`${base}/employee-plan/revision`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({
      departmentId: 'd1',
      versionId: 'v3',
      rows: [{ kpiId: 'k1', employeeId: 'e1', values: [180] }],
    });
    put.flush(ok({ status: 'CONFIRMED' }));

    let failed = false;
    service.getRevision('d1', 2026).subscribe({ error: () => (failed = true) });
    http
      .expectOne((r) => r.url === `${base}/employee-plan/revision`)
      .flush({ success: false, message: 'x' });
    expect(failed).toBeTrue();
  });

  it('reads and saves a transfer of targets', () => {
    service.getTransfer('d1', 2026, null, null).subscribe();
    const pickers = http.expectOne((r) => r.url === `${base}/employee-plan/transfer`);
    expect(pickers.request.params.has('fromEmployeeId')).toBeFalse();
    expect(pickers.request.params.has('fromMonth')).toBeFalse();
    expect(pickers.request.params.has('reasonType')).toBeFalse();
    pickers.flush(ok({ kpis: [] }));

    service.getTransfer('d1', 2026, 'e1', 12, 'LEAVING').subscribe();
    const get = http.expectOne((r) => r.url === `${base}/employee-plan/transfer`);
    expect(get.request.params.get('fromEmployeeId')).toBe('e1');
    expect(get.request.params.get('fromMonth')).toBe('12');
    expect(get.request.params.get('reasonType')).toBe('LEAVING');
    get.flush(ok({ kpis: [] }));

    const request = {
      departmentId: 'd1',
      year: 2026,
      fromEmployeeId: 'e1',
      fromMonth: 12,
      reasonType: 'LEAVING' as const,
      reason: 'Nghỉ việc',
      secondaryMode: null,
      kpis: [
        {
          kpiId: 'k1',
          moves: [13],
          receivers: [{ employeeId: 'e2', values: [13] }],
          secondary: null,
        },
      ],
    };
    service.saveTransfer(request).subscribe();
    const put = http.expectOne({ method: 'PUT', url: `${base}/employee-plan/transfer` });
    expect(put.request.body).toEqual(request);
    put.flush(ok({ kpis: [] }));

    let count = -1;
    service.transfers('d1', 2026).subscribe((list) => (count = list.length));
    const history = http.expectOne((r) => r.url === `${base}/employee-plan/transfers`);
    expect(history.request.params.get('departmentId')).toBe('d1');
    expect(history.request.params.get('year')).toBe('2026');
    history.flush(ok([]));
    expect(count).toBe(0);
  });

  it('deletes the year draft, publishes and adjusts with a reason', () => {
    service.deleteYear('d1', 2027).subscribe();
    const del = http.expectOne((r) => r.url === `${base}/employee-plan` && r.method === 'DELETE');
    expect(del.request.params.get('departmentId')).toBe('d1');
    del.flush(null, { status: 204, statusText: 'No Content' });

    service.publish('dy1').subscribe();
    http.expectOne({ method: 'POST', url: `${base}/dy1/publish-employees` }).flush(ok({}));

    service
      .adjust('dy1', [{ employeeId: 'e1', year: 4, q1: 1, q2: 1, q3: 1, q4: 1 }], 'BM đổi số')
      .subscribe();
    const adjust = http.expectOne({ method: 'PUT', url: `${base}/dy1/employee-allocation/adjust` });
    expect(adjust.request.body.changeReason).toBe('BM đổi số');
    adjust.flush(ok({}));
  });

  it('manages saved versions', () => {
    service.listDrafts('d1', 2027).subscribe();
    http
      .expectOne((r) => r.url === `${base}/employee-plan/drafts` && r.method === 'GET')
      .flush(ok([]));

    service.getDraft('v1').subscribe();
    http.expectOne(`${base}/employee-plan/drafts/v1`).flush(ok({ id: 'v1' }));

    service.createDraft('d1', 2027, null, '{}').subscribe();
    const create = http.expectOne({ method: 'POST', url: `${base}/employee-plan/drafts` });
    expect(create.request.body).toEqual({
      departmentId: 'd1',
      year: 2027,
      name: null,
      payload: '{}',
    });
    create.flush({ success: true, status: 201, data: { id: 'v2' } });

    service.updateDraft('v1', { name: 'Bản A' }).subscribe();
    http
      .expectOne({ method: 'PUT', url: `${base}/employee-plan/drafts/v1` })
      .flush(ok({ id: 'v1' }));

    service.deleteDraft('v1').subscribe();
    http
      .expectOne({ method: 'DELETE', url: `${base}/employee-plan/drafts/v1` })
      .flush(null, { status: 204, statusText: 'No Content' });
  });
  it('reads and saves a period of a sent year', () => {
    service.getPeriod('d1', 2026, 'M12').subscribe();
    const get = http.expectOne((r) => r.url === `${base}/employee-plan/period`);
    expect(get.request.params.get('period')).toBe('M12');
    expect(get.request.params.get('year')).toBe('2026');
    get.flush(ok({ period: { code: 'M12' } }));
  });
});
