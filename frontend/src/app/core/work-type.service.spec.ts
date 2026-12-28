import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { JobPositionDetail, JobPositionWorkType } from './job-position.models';
import { CreateWorkTypeRequest, UpdateWorkTypeRequest, WorkTypeDetail } from './work-type.models';
import { WorkTypeService } from './work-type.service';

describe('WorkTypeService', () => {
  let service: WorkTypeService;
  let http: HttpTestingController;
  const url = `${environment.apiUrl}/work-types`;
  const jobPositionsUrl = `${environment.apiUrl}/job-positions`;
  const workType: WorkTypeDetail = {
    id: 'w1',
    code: 'HUY_DONG',
    name: 'Huy động tiền gửi',
    description: null,
    productCode: null,
    status: 'ARCHIVED',
    createdAt: '2026-10-01T00:00:00+00:00',
    kpis: [],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(WorkTypeService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends filters as query parameters and reads the status as-is', () => {
    service.list({ keyword: 'huy', page: 1, pageSize: 50 }).subscribe((page) => {
      expect(page.items[0].status).toBe('ARCHIVED');
    });
    const request = http.expectOne((r) => r.url === url);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('keyword')).toBe('huy');
    expect(request.request.params.get('pageSize')).toBe('50');
    request.flush({
      success: true,
      status: 200,
      data: { items: [workType], totalCount: 1, page: 1, pageSize: 50 },
    });
  });

  it('loads one work type by an encoded id', () => {
    service.detail('a b').subscribe((item) => expect(item.code).toBe('HUY_DONG'));
    const request = http.expectOne(`${url}/a%20b`);
    expect(request.request.method).toBe('GET');
    request.flush({ success: true, status: 200, data: workType });
  });

  it('treats a failed or empty envelope as an error instead of sample data', () => {
    let failures = 0;
    service.detail('x').subscribe({ error: () => failures++ });
    http.expectOne(`${url}/x`).flush({ success: false, status: 404, errorCode: 'NOT_FOUND' });
    service.list().subscribe({ error: () => failures++ });
    http.expectOne(url).flush({ success: true, status: 200, data: null });
    expect(failures).toBe(2);
  });

  it('creates a work type with POST and returns the created detail', () => {
    const payload: CreateWorkTypeRequest = {
      code: 'HUY_DONG',
      name: 'Huy động tiền gửi',
      description: 'Mô tả',
      productCode: 'HD-01',
      kpis: [
        {
          kpiDefinitionId: 'k1',
          isRequired: true,
          multiplier: 1.5,
          effectiveFrom: '2026-01-01',
          effectiveTo: null,
        },
      ],
    };

    service.createWorkType(payload).subscribe((created) => {
      expect(created).toEqual(workType);
    });

    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual(payload);
    request.flush({ success: true, status: 201, data: workType });
  });

  it('updates a work type with PUT and returns the updated detail', () => {
    const payload: UpdateWorkTypeRequest = {
      code: 'HUY_DONG',
      name: 'Huy động tiền gửi mới',
      description: null,
      productCode: null,
      kpis: [],
    };

    service.updateWorkType('w1', payload).subscribe((updated) => {
      expect(updated).toEqual(workType);
    });

    const request = http.expectOne(`${url}/w1`);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual(payload);
    request.flush({ success: true, status: 200, data: workType });
  });

  it('loads, assigns, and unassigns position work types', () => {
    const positionWorkTypes: JobPositionWorkType[] = [
      {
        id: 'w1',
        code: 'HUY_DONG',
        name: 'Huy động tiền gửi',
        description: null,
        kpiCount: 0,
        kpis: [],
      },
    ];
    const positionDetail: JobPositionDetail = {
      id: 'p1',
      code: 'SALES',
      title: 'Sales',
      description: null,
      employeeCount: 2,
      lastSyncAt: '2026-10-01T00:00:00+00:00',
      status: 'ACTIVE',
      evaluationProfile: null,
      workTypes: positionWorkTypes,
    };

    service.getPositionWorkTypes('p 1').subscribe((items) => {
      expect(items).toEqual(positionWorkTypes);
    });
    const getReq = http.expectOne(`${jobPositionsUrl}/p%201/work-types`);
    expect(getReq.request.method).toBe('GET');
    getReq.flush({ success: true, status: 200, data: positionWorkTypes });

    service.assignPosition('p1', 'w1').subscribe((detail) => {
      expect(detail).toEqual(positionDetail);
    });
    const postReq = http.expectOne(`${url}/w1/positions/p1`);
    expect(postReq.request.method).toBe('POST');
    expect(postReq.request.body).toBeNull();
    postReq.flush({ success: true, status: 201, data: positionDetail });

    service.unassignPosition('p1', 'w 1').subscribe((detail) => {
      expect(detail).toEqual(positionDetail);
    });
    const deleteReq = http.expectOne(`${url}/w%201/positions/p1`);
    expect(deleteReq.request.method).toBe('DELETE');
    deleteReq.flush({ success: true, status: 200, data: positionDetail });
  });

  it('propagates HTTP 409 conflict errors to the caller', () => {
    let receivedError: HttpErrorResponse | undefined;
    const payload: CreateWorkTypeRequest = {
      code: 'DUP',
      name: 'Duplicate',
      description: null,
      productCode: null,
      kpis: [],
    };

    service.createWorkType(payload).subscribe({
      error: (err: HttpErrorResponse) => {
        receivedError = err;
      },
    });

    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    request.flush(
      { success: false, status: 409, errorCode: 'CONFLICT', message: 'Duplicate code' },
      { status: 409, statusText: 'Conflict' },
    );

    expect(receivedError?.status).toBe(409);
    expect(receivedError?.error?.errorCode).toBe('CONFLICT');
  });

  it('sends server-side filter, sort, and unassigned query params on list()', () => {
    service
      .list({
        keyword: 'TD',
        status: 'ACTIVE',
        kpiDefinitionId: 'k1',
        unassignedOnly: true,
        sortBy: 'openWorksCount',
        sortDir: 'desc',
        page: 2,
        pageSize: 20,
      })
      .subscribe((page) => {
        expect(page.totalCount).toBe(0);
      });

    const request = http.expectOne((r) => r.url === url);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('keyword')).toBe('TD');
    expect(request.request.params.get('status')).toBe('ACTIVE');
    expect(request.request.params.get('kpiDefinitionId')).toBe('k1');
    expect(request.request.params.get('unassignedOnly')).toBe('true');
    expect(request.request.params.get('sortBy')).toBe('openWorksCount');
    expect(request.request.params.get('sortDir')).toBe('desc');
    expect(request.request.params.get('page')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('20');
    request.flush({
      success: true,
      status: 200,
      data: { items: [], totalCount: 0, page: 2, pageSize: 20 },
    });
  });

  it('loads work type summary with optional status parameter', () => {
    service.summary('ACTIVE').subscribe((summary) => {
      expect(summary.totalCount).toBe(21);
      expect(summary.filteredUnassignedCount).toBe(4);
    });
    const withStatus = http.expectOne((r) => r.url === `${url}/summary`);
    expect(withStatus.request.params.get('status')).toBe('ACTIVE');
    withStatus.flush({
      success: true,
      status: 200,
      data: {
        totalCount: 21,
        activeCount: 21,
        unassignedCount: 4,
        filteredTotalCount: 21,
        filteredUnassignedCount: 4,
      },
    });

    service.summary('').subscribe((summary) => {
      expect(summary.activeCount).toBe(21);
    });
    const noStatus = http.expectOne((r) => r.url === `${url}/summary`);
    expect(noStatus.request.params.has('status')).toBeFalse();
    noStatus.flush({
      success: true,
      status: 200,
      data: {
        totalCount: 21,
        activeCount: 21,
        unassignedCount: 4,
        filteredTotalCount: 21,
        filteredUnassignedCount: 4,
      },
    });
  });
});
