import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { TargetAssignmentService } from './target-assignment.service';

describe('TargetAssignmentService', () => {
  let service: TargetAssignmentService;
  let http: HttpTestingController;
  const url = `${environment.apiUrl}/target-assignments`;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(TargetAssignmentService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists assignments sending only the filters that are set', () => {
    let result: unknown;
    service
      .list({ evaluationPeriodId: 'p1', status: 'ACTIVE' })
      .subscribe((rows) => (result = rows));

    const request = http.expectOne((r) => r.url === url);
    expect(request.request.params.get('evaluationPeriodId')).toBe('p1');
    expect(request.request.params.get('status')).toBe('ACTIVE');
    expect(request.request.params.has('departmentId')).toBeFalse();
    request.flush({ success: true, status: 200, data: [{ id: 'a1' }] });

    expect(result).toEqual([{ id: 'a1' }] as never);
  });

  it('rejects an unsuccessful envelope', () => {
    let failed = false;
    service.list().subscribe({ error: () => (failed = true) });

    http.expectOne(url).flush({ success: false, status: 200, data: null });

    expect(failed).toBeTrue();
  });

  it('uploads the file to the preview endpoint with branchId and year', () => {
    const file = new File(['x'], 'kpi.xlsx');
    let result: unknown;
    service.importPreview('b1', 2026, file).subscribe((preview) => (result = preview));

    const request = http.expectOne((r) => r.url === `${url}/import/preview` && r.method === 'POST');
    expect(request.request.params.get('branchId')).toBe('b1');
    expect(request.request.params.get('year')).toBe('2026');
    expect(request.request.body instanceof FormData).toBeTrue();
    request.flush({ success: true, status: 200, data: { fileName: 'kpi.xlsx' } });

    expect(result).toEqual({ fileName: 'kpi.xlsx' } as never);
  });

  it('re-uploads the file to the commit endpoint with branchId and year', () => {
    const file = new File(['x'], 'kpi.xlsx');
    let result: unknown;
    service.importCommit('b1', 2026, file).subscribe((commitResult) => (result = commitResult));

    const request = http.expectOne((r) => r.url === `${url}/import/commit` && r.method === 'POST');
    expect(request.request.params.get('branchId')).toBe('b1');
    expect(request.request.params.get('year')).toBe('2026');
    const body = request.request.body as FormData;
    expect((body.get('file') as File).name).toBe('kpi.xlsx');
    expect(body.get('removeKpisNotInFile')).toBe('false');
    request.flush({ success: true, status: 201, data: { committed: 5, skipped: 1 } });

    expect(result).toEqual({ committed: 5, skipped: 1 } as never);
  });

  it('asks the commit to take the KPIs that are not in the file out of the plan', () => {
    service.importCommit('b1', 2026, new File(['x'], 'kpi.xlsx'), true).subscribe();

    const request = http.expectOne((r) => r.url === `${url}/import/commit`);
    expect((request.request.body as FormData).get('removeKpisNotInFile')).toBe('true');
    request.flush({ success: true, status: 201, data: { committed: 1, skipped: 0 } });
  });

  it('reads the import setup state for a branch and year', () => {
    let result: unknown;
    service.getSetup('b1', 2026).subscribe((setup) => (result = setup));

    const request = http.expectOne((r) => r.url === `${url}/setup`);
    expect(request.request.params.get('branchId')).toBe('b1');
    expect(request.request.params.get('year')).toBe('2026');
    request.flush({ success: true, status: 200, data: { hasBranchYear: false, step: 'IMPORT' } });

    expect(result).toEqual({ hasBranchYear: false, step: 'IMPORT' } as never);
  });

  it('publishes a branch year without a body', () => {
    let result: unknown;
    service.publish('by1').subscribe((published) => (result = published));

    const request = http.expectOne((r) => r.url === `${url}/by1/publish` && r.method === 'POST');
    expect(request.request.body).toBeNull();
    request.flush({ success: true, status: 200, data: { branchYearCount: 1 } });

    expect(result).toEqual({ branchYearCount: 1 } as never);
  });
});
