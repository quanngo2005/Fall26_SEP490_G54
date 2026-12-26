import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { KpiDefinitionSavePayload } from './kpi-definition.models';
import { KpiDefinitionService } from './kpi-definition.service';

describe('KpiDefinitionService real API behavior', () => {
  let service: KpiDefinitionService;
  let http: HttpTestingController;
  const url = `${environment.apiUrl}/kpi-definitions`;
  const raw = {
    id: 'k1',
    kpiGroupId: 'g1',
    kpiGroupName: 'Kinh doanh',
    code: 'HDV',
    name: 'Huy động vốn',
    description: null,
    formula: null,
    unit: 'VND',
    aggregationType: 'NO_AGGREGATION',
    direction: 'LOWER_BETTER',
    status: 'ACTIVE',
    maxAchievementPercent: null,
    updatedAt: '2026-10-14T08:30:00+00:00',
  };
  const payload: KpiDefinitionSavePayload = {
    kpiGroupId: 'g1',
    code: 'HDV',
    name: 'Huy động vốn',
    description: null,
    formula: null,
    unit: 'VND',
    aggregationType: 'RATIO',
    direction: 'LOWER_BETTER',
    maxAchievementPercent: null,
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(KpiDefinitionService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends filters as query parameters and reads UPPER_SNAKE enums as-is', () => {
    service.list({ keyword: 'hdv', kpiGroupId: 'g1', page: 2, pageSize: 20 }).subscribe((page) => {
      expect(page.items[0].direction).toBe('LOWER_BETTER');
      expect(page.items[0].aggregationType).toBe('NO_AGGREGATION');
      expect(page.items[0].status).toBe('ACTIVE');
    });
    const request = http.expectOne((r) => r.url === url);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('keyword')).toBe('hdv');
    expect(request.request.params.get('kpiGroupId')).toBe('g1');
    expect(request.request.params.get('page')).toBe('2');
    request.flush({
      success: true,
      status: 200,
      data: { items: [raw], totalCount: 1, page: 2, pageSize: 20 },
    });
  });

  it('preserves a genuine empty result', () => {
    service.list().subscribe((page) => expect(page.items).toEqual([]));
    http
      .expectOne(url)
      .flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 20 } });
  });

  it('propagates unauthorized reads rather than showing mock KPI records', () => {
    let status: number | undefined;
    service.list().subscribe({
      next: () => fail('Unauthorized reads must not succeed'),
      error: (error: HttpErrorResponse) => (status = error.status),
    });
    http.expectOne(url).flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(status).toBe(401);
  });

  it('treats a failed envelope as an error instead of returning its data', () => {
    let failed = false;
    service.list().subscribe({ error: () => (failed = true) });
    http.expectOne(url).flush({ success: false, status: 400, errorCode: 'VALIDATION_ERROR' });
    expect(failed).toBeTrue();
  });

  it('writes UPPER_SNAKE enum strings on create and update, never ordinals', () => {
    service.create(payload).subscribe((created) => expect(created.direction).toBe('LOWER_BETTER'));
    const create = http.expectOne(url);
    expect(create.request.method).toBe('POST');
    expect(create.request.body.direction).toBe('LOWER_BETTER');
    expect(create.request.body.aggregationType).toBe('RATIO');
    create.flush({ success: true, data: raw });

    service.update('k1', payload).subscribe();
    const update = http.expectOne(`${url}/k1`);
    expect(update.request.method).toBe('PUT');
    expect(update.request.body.direction).toBe('LOWER_BETTER');
    expect(update.request.body.aggregationType).toBe('RATIO');
    update.flush({ success: true, data: raw });
  });

  it('does not turn failed writes into mock success', () => {
    let status: number | undefined;
    service.create(payload).subscribe({
      next: () => fail('Failed writes must not succeed'),
      error: (error: HttpErrorResponse) => (status = error.status),
    });
    http.expectOne(url).flush(null, { status: 500, statusText: 'Server Error' });
    expect(status).toBe(500);
  });

  it('reads the group lookup', () => {
    service.groups().subscribe((groups) => expect(groups.length).toBe(1));
    http
      .expectOne(`${url}/groups`)
      .flush({ success: true, data: [{ id: 'g1', code: 'BUS', name: 'Kinh doanh' }] });
  });

  it('submits a batch of KPI ids and unwraps partial-failure details', () => {
    const response = {
      succeededCount: 1,
      failedCount: 1,
      succeededIds: ['k1'],
      failed: [{ id: 'k2', code: 'COST', message: 'Status conflict' }],
    };
    service.submitBatch(['k1', 'k2']).subscribe((res) => expect(res).toEqual(response));

    const req = http.expectOne(`${url}/submit-batch`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ ids: ['k1', 'k2'] });
    req.flush({ success: true, data: response });
  });

  it('deactivates a batch of KPI ids with a required reason', () => {
    const response = {
      succeededCount: 1,
      failedCount: 1,
      succeededIds: ['k1'],
      failed: [{ id: 'k2', code: 'COST', message: 'Has active targets in 2027-Q2' }],
    };
    service
      .deactivateBatch(['k1', 'k2'], 'Stop next quarter')
      .subscribe((res) => expect(res).toEqual(response));

    const req = http.expectOne(`${url}/deactivate-batch`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ ids: ['k1', 'k2'], reason: 'Stop next quarter' });
    req.flush({ success: true, data: response });
  });

  it('calls the Branch Manager direct and bulk-approve endpoints', () => {
    const batch = { succeededCount: 1, failedCount: 0, succeededIds: ['k1'], failed: [] };

    service.approveBatch(['k1']).subscribe((res) => expect(res).toEqual(batch));
    const approveReq = http.expectOne(`${url}/approve-batch`);
    expect(approveReq.request.method).toBe('POST');
    expect(approveReq.request.body).toEqual({ ids: ['k1'] });
    approveReq.flush({ success: true, data: batch });

    service.deactivateBatchDirect(['k1'], 'Stop').subscribe((res) => expect(res).toEqual(batch));
    const deactivateReq = http.expectOne(`${url}/direct/deactivate-batch`);
    expect(deactivateReq.request.method).toBe('POST');
    expect(deactivateReq.request.body).toEqual({ ids: ['k1'], reason: 'Stop' });
    deactivateReq.flush({ success: true, data: batch });

    service.createDirect(payload).subscribe((created) => expect(created.id).toBe('k1'));
    const createReq = http.expectOne(`${url}/direct`);
    expect(createReq.request.method).toBe('POST');
    createReq.flush({ success: true, data: raw });

    service.updateDirect('k1', payload).subscribe((updated) => expect(updated.id).toBe('k1'));
    const updateReq = http.expectOne(`${url}/k1/direct`);
    expect(updateReq.request.method).toBe('PUT');
    updateReq.flush({ success: true, data: raw });

    service.changeStatusDirect('k1', 'INACTIVE').subscribe();
    const statusReq = http.expectOne(`${url}/k1/direct-status`);
    expect(statusReq.request.method).toBe('PATCH');
    expect(statusReq.request.body).toEqual({ status: 'INACTIVE' });
    statusReq.flush({ success: true, data: null });

    service.rejectBatch(['k1'], 'Missing formula').subscribe((res) => expect(res).toEqual(batch));
    const rejectReq = http.expectOne(`${url}/reject-batch`);
    expect(rejectReq.request.method).toBe('POST');
    expect(rejectReq.request.body).toEqual({ ids: ['k1'], reason: 'Missing formula' });
    rejectReq.flush({ success: true, data: batch });

    service.reactivateBatch(['k1'], 'q1').subscribe((res) => expect(res).toEqual(batch));
    const reactivateReq = http.expectOne(`${url}/reactivate-batch`);
    expect(reactivateReq.request.method).toBe('POST');
    expect(reactivateReq.request.body).toEqual({ ids: ['k1'], effectiveToPeriodId: 'q1' });
    reactivateReq.flush({ success: true, data: batch });

    service.reactivateBatchDirect(['k1'], null).subscribe((res) => expect(res).toEqual(batch));
    const reactivateDirectReq = http.expectOne(`${url}/direct/reactivate-batch`);
    expect(reactivateDirectReq.request.method).toBe('POST');
    expect(reactivateDirectReq.request.body).toEqual({ ids: ['k1'], effectiveToPeriodId: null });
    reactivateDirectReq.flush({ success: true, data: batch });
  });
});
