import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import {
  BusinessObjective,
  BusinessObjectiveDetail,
  BusinessObjectiveSaveRequest,
  KpiOption,
  ObjectiveKpi,
} from './business-objective.models';
import { BusinessObjectiveService } from './business-objective.service';

describe('BusinessObjectiveService', () => {
  let service: BusinessObjectiveService;
  let http: HttpTestingController;
  const url = `${environment.apiUrl}/business-objectives`;

  const objective: BusinessObjective = {
    id: 'obj-1',
    parentObjectiveId: null,
    code: 'OBJ_01',
    name: 'Tăng trưởng huy động',
    description: null,
    startDate: '2026-01-01',
    endDate: '2026-12-31',
    status: 'ACTIVE',
    updatedAt: '2026-10-01T00:00:00+07:00',
  };

  const detail: BusinessObjectiveDetail = {
    objective,
    usage: { kpiCount: 1, targetCount: 2, campaignCount: 0, childObjectiveCount: 0 },
    kpis: [{ kpiDefinitionId: 'k1', kpiCode: 'HDV', kpiName: 'Huy động vốn', unit: 'tỷ VND' }],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(BusinessObjectiveService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists objectives with optional keyword and status filters', () => {
    service.list({ keyword: 'huy', status: 'ACTIVE' }).subscribe((items) => {
      expect(items).toEqual([objective]);
    });
    const req = http.expectOne((r) => r.url === url);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('keyword')).toBe('huy');
    expect(req.request.params.get('status')).toBe('ACTIVE');
    req.flush({ success: true, status: 200, data: [objective] });
  });

  it('loads detail, creates, updates, and deletes an objective', () => {
    service.detail('obj 1').subscribe((res) => expect(res).toEqual(detail));
    const detailReq = http.expectOne(`${url}/obj%201`);
    expect(detailReq.request.method).toBe('GET');
    detailReq.flush({ success: true, status: 200, data: detail });

    const payload: BusinessObjectiveSaveRequest = {
      code: 'OBJ_01',
      name: 'Tăng trưởng huy động',
      description: 'Mô tả',
      startDate: '2026-01-01',
      endDate: '2026-12-31',
      parentObjectiveId: null,
    };

    service.create(payload).subscribe((res) => expect(res).toEqual(objective));
    const createReq = http.expectOne(url);
    expect(createReq.request.method).toBe('POST');
    expect(createReq.request.body).toEqual(payload);
    createReq.flush({ success: true, status: 201, data: objective });

    service.update('obj-1', payload).subscribe((res) => expect(res).toEqual(objective));
    const updateReq = http.expectOne(`${url}/obj-1`);
    expect(updateReq.request.method).toBe('PUT');
    expect(updateReq.request.body).toEqual(payload);
    updateReq.flush({ success: true, status: 200, data: objective });

    let deleted = false;
    service.remove('obj-1').subscribe(() => (deleted = true));
    const delReq = http.expectOne(`${url}/obj-1`);
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush({ success: true, status: 200, data: null });
    expect(deleted).toBeTrue();
  });

  it('manages objective KPI mappings (list, available, add, remove)', () => {
    const mapped: ObjectiveKpi = {
      id: 'm1',
      businessObjectiveId: 'obj-1',
      kpiDefinitionId: 'k1',
      kpiCode: 'HDV',
      kpiName: 'Huy động vốn',
      unit: 'tỷ VND',
    };
    const options: KpiOption[] = [{ id: 'k1', code: 'HDV', name: 'Huy động vốn', unit: 'tỷ VND' }];

    service.kpis('obj-1').subscribe((res) => expect(res).toEqual([mapped]));
    const listReq = http.expectOne(`${url}/obj-1/kpis`);
    expect(listReq.request.method).toBe('GET');
    listReq.flush({ success: true, status: 200, data: [mapped] });

    service.availableKpis('obj-1').subscribe((res) => expect(res).toEqual(options));
    const availReq = http.expectOne(`${url}/obj-1/kpis/available`);
    expect(availReq.request.method).toBe('GET');
    availReq.flush({ success: true, status: 200, data: options });

    service.addKpi('obj-1', 'k1').subscribe((res) => expect(res).toEqual(mapped));
    const addReq = http.expectOne(`${url}/obj-1/kpis`);
    expect(addReq.request.method).toBe('POST');
    expect(addReq.request.body).toEqual({ kpiDefinitionId: 'k1' });
    addReq.flush({ success: true, status: 201, data: mapped });

    let removed = false;
    service.removeKpi('obj-1', 'k1').subscribe(() => (removed = true));
    const delReq = http.expectOne(`${url}/obj-1/kpis/k1`);
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush({ success: true, status: 200, data: null });
    expect(removed).toBeTrue();
  });

  it('propagates 409 BUSINESS_OBJECTIVE_IN_USE and rejects failed envelopes', () => {
    let errStatus = 0;
    service.remove('obj-1').subscribe({
      error: (err: HttpErrorResponse) => {
        errStatus = err.status;
      },
    });
    http
      .expectOne(`${url}/obj-1`)
      .flush(
        { success: false, status: 409, errorCode: 'BUSINESS_OBJECTIVE_IN_USE' },
        { status: 409, statusText: 'Conflict' },
      );
    expect(errStatus).toBe(409);

    let invalidCalls = 0;
    service.list().subscribe({ error: () => invalidCalls++ });
    http.expectOne(url).flush({ success: true, status: 200, data: null });
    expect(invalidCalls).toBe(1);
  });
});
