import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { YearPlan } from './target-plan.models';
import { TargetPlanService } from './target-plan.service';

describe('TargetPlanService', () => {
  let service: TargetPlanService;
  let http: HttpTestingController;
  const base = `${environment.apiUrl}/target-assignments`;
  const plan: YearPlan = {
    branchId: 'b',
    branchCode: 'CN-HN',
    year: 2027,
    hasYearPeriod: true,
    status: 'DRAFT',
    historyYears: [2025, 2026],
    departments: [],
    kpis: [],
    catalog: [],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(TargetPlanService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('reads the plan of a branch and year', () => {
    let result: YearPlan | undefined;
    service.get('b', 2027).subscribe((value) => (result = value));
    const request = http.expectOne(`${base}/year-plan?branchId=b&year=2027`);
    expect(request.request.method).toBe('GET');
    request.flush({ success: true, data: plan });
    expect(result).toEqual(plan);
  });

  it('reads the employees behind a published year', () => {
    let names: string[] = [];
    service.employees('b', 2026).subscribe((rows) => (names = rows.map((r) => r.employeeName)));
    const request = http.expectOne(`${base}/year-plan/employees?branchId=b&year=2026`);
    expect(request.request.method).toBe('GET');
    request.flush({ success: true, data: { year: 2026, rows: [{ employeeName: 'An' }] } });
    expect(names).toEqual(['An']);
  });

  it('reads how far a unit has met a year', () => {
    let met: number | undefined;
    service.completion('d', 2026).subscribe((value) => (met = value.met));
    const request = http.expectOne(`${base}/plan-completion?departmentId=d&year=2026`);
    expect(request.request.method).toBe('GET');
    request.flush({ success: true, data: { met: 14 } });
    expect(met).toBe(14);

    service.completion('d', 2026, 3).subscribe();
    http.expectOne(`${base}/plan-completion?departmentId=d&year=2026&quarter=3`).flush({
      success: true,
      data: { met: 13 },
    });
  });

  it('lists the plans of a branch and deletes a draft year', () => {
    let years: number[] = [];
    service.list('b').subscribe((value) => (years = value.map((p) => p.year)));
    const list = http.expectOne(`${base}/year-plans?branchId=b`);
    expect(list.request.method).toBe('GET');
    list.flush({
      success: true,
      data: [
        {
          year: 2027,
          status: 'DRAFT',
          kpiCount: 2,
          yearDone: 1,
          quarterDone: 0,
          versionCount: 1,
          updatedAt: null,
        },
      ],
    });
    expect(years).toEqual([2027]);

    service.deleteYear('b', 2027).subscribe();
    const remove = http.expectOne(`${base}/year-plan?branchId=b&year=2027`);
    expect(remove.request.method).toBe('DELETE');
    remove.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('creates the plan with the picked KPIs', () => {
    service.create('b', 2027, ['k1']).subscribe();
    const request = http.expectOne(`${base}/year-plan`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ branchId: 'b', year: 2027, kpiIds: ['k1'] });
    request.flush({ success: true, status: 201, data: plan });
  });

  it('saves year cells and quarters with PUT', () => {
    service
      .saveCells('b', 2027, [{ kpiId: 'k', departmentId: null, value: 10, source: 'USER' }])
      .subscribe();
    const cells = http.expectOne(`${base}/year-plan/cells`);
    expect(cells.request.method).toBe('PUT');
    expect(cells.request.body.cells.length).toBe(1);
    cells.flush({ success: true, data: plan });

    service
      .saveQuarters('b', 2027, [
        { kpiId: 'k', departmentId: 'd', quarters: [1, 2, 3, 4], sources: null },
      ])
      .subscribe();
    const quarters = http.expectOne(`${base}/year-plan/quarters`);
    expect(quarters.request.method).toBe('PUT');
    quarters.flush({ success: true, data: plan });
  });

  it('saves the months of a quarter', () => {
    service
      .saveMonths('b', 2027, [{ kpiId: 'k', departmentId: 'd', quarter: 4, months: [1, 2, 3] }])
      .subscribe();
    const request = http.expectOne(`${base}/year-plan/months`);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      branchId: 'b',
      year: 2027,
      rows: [{ kpiId: 'k', departmentId: 'd', quarter: 4, months: [1, 2, 3] }],
    });
    request.flush({ success: true, data: plan });
  });

  it('creates, reads, edits, previews, applies and deletes a version', () => {
    service.createVersion('b', 2026, 'V2').subscribe();
    const create = http.expectOne(`${base}/year-plan/versions`);
    expect(create.request.method).toBe('POST');
    expect(create.request.body).toEqual({ branchId: 'b', year: 2026, name: 'V2' });
    create.flush({ success: true, data: { id: 'v' } });

    service.getVersion('v').subscribe();
    http.expectOne(`${base}/year-plan/versions/v`).flush({ success: true, data: { id: 'v' } });

    service
      .saveVersionCells('v', [
        { kpiId: 'k', departmentId: 'd', periodType: 'MONTH', index: 12, value: 30 },
      ])
      .subscribe();
    const cells = http.expectOne(`${base}/year-plan/versions/v/cells`);
    expect(cells.request.method).toBe('PUT');
    cells.flush({ success: true, data: { id: 'v' } });

    service.versionImpact('v').subscribe();
    http
      .expectOne(`${base}/year-plan/versions/v/impact`)
      .flush({ success: true, data: { departments: [], employees: [] } });

    const input = {
      reasonType: 'DOCUMENT' as const,
      reason: 'Lý do',
      documentNumber: '1287/QĐ',
      documentDate: '2026-11-18',
    };
    service.applyVersion('v', input).subscribe();
    const apply = http.expectOne(`${base}/year-plan/versions/v/apply`);
    expect(apply.request.body).toEqual(input);
    apply.flush({ success: true, data: { id: 'v' } });

    service.deleteVersion('v').subscribe();
    const remove = http.expectOne(`${base}/year-plan/versions/v`);
    expect(remove.request.method).toBe('DELETE');
    remove.flush(null);
  });

  it('puts, reads and takes back the document of a version', () => {
    const url = `${base}/year-plan/versions/v/document`;
    const file = new File(['x'], 'QD.pdf', { type: 'application/pdf' });
    service.saveVersionDocument('v', file).subscribe();
    const put = http.expectOne(url);
    expect(put.request.method).toBe('PUT');
    expect(((put.request.body as FormData).get('file') as File).name).toBe('QD.pdf');
    put.flush({ success: true, data: { id: 'v' } });

    let read: Blob | undefined;
    service.versionDocument('v').subscribe((blob) => (read = blob));
    const get = http.expectOne(url);
    expect(get.request.responseType).toBe('blob');
    get.flush(new Blob(['x']));
    expect(read?.size).toBe(1);

    service.deleteVersionDocument('v').subscribe();
    const remove = http.expectOne(url);
    expect(remove.request.method).toBe('DELETE');
    remove.flush({ success: true, data: { id: 'v' } });
  });

  it('adds and removes KPIs', () => {
    service.updateKpis('b', 2027, ['a'], ['r']).subscribe();
    const request = http.expectOne(`${base}/year-plan/kpis`);
    expect(request.request.body).toEqual({ branchId: 'b', year: 2027, add: ['a'], remove: ['r'] });
    request.flush({ success: true, data: plan });
  });

  it('gives KPIs to departments and takes them back', () => {
    const add = [{ kpiId: 'k', departmentId: 'd' }];
    service.updateDepartments('b', 2027, add, []).subscribe();
    const request = http.expectOne(`${base}/year-plan/departments`);
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ branchId: 'b', year: 2027, add, remove: [] });
    request.flush({ success: true, data: plan });
  });

  it('downloads the template to fill in', () => {
    service.downloadTemplate('b', 2027).subscribe();
    const request = http.expectOne(`${base}/import/template?year=2027&branchId=b`);
    expect(request.request.responseType).toBe('blob');
    request.flush(new Blob());
  });

  it('fails on an unsuccessful envelope', () => {
    let failed = false;
    service.get('b', 2027).subscribe({ error: () => (failed = true) });
    http.expectOne(`${base}/year-plan?branchId=b&year=2027`).flush({ success: false, data: null });
    expect(failed).toBeTrue();
  });
});
