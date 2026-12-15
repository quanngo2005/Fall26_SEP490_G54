import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { AppealService } from './appeal.service';

describe('AppealService', () => {
  let service: AppealService;
  let http: HttpTestingController;
  const base = `${environment.apiUrl}/appeals`;
  const envelope = <T>(data: T) => ({ success: true, status: 200, data });

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(AppealService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('lists appeals with every filter as a query parameter and joins the statuses', () => {
    service
      .list({
        status: ['OPEN', 'FORWARDED_TO_BM'],
        appealType: 'WORK',
        scope: 'TEAM',
        periodId: 'p1',
        jobPositionId: 'j1',
        page: 2,
        pageSize: 5,
      })
      .subscribe((page) => expect(page.totalCount).toBe(7));
    const request = http.expectOne((r) => r.url === base);
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('status')).toBe('OPEN,FORWARDED_TO_BM');
    expect(request.request.params.get('appealType')).toBe('WORK');
    expect(request.request.params.get('scope')).toBe('TEAM');
    expect(request.request.params.get('periodId')).toBe('p1');
    expect(request.request.params.get('jobPositionId')).toBe('j1');
    expect(request.request.params.get('page')).toBe('2');
    expect(request.request.params.get('pageSize')).toBe('5');
    request.flush(envelope({ items: [], totalCount: 7, page: 2, pageSize: 5 }));
  });

  it('sends no query parameter for an empty filter, an empty status list or a blank value', () => {
    service.list({ status: [], periodId: '' }).subscribe();
    const request = http.expectOne((r) => r.url === base);
    expect(request.request.params.keys()).toEqual([]);
    request.flush(envelope({ items: [], totalCount: 0, page: 1, pageSize: 20 }));
  });

  it('loads the detail of an encoded appeal id', () => {
    service.detail('a 1').subscribe((detail) => expect(detail.reason).toBe('r'));
    const request = http.expectOne(`${base}/a%201`);
    expect(request.request.method).toBe('GET');
    request.flush(envelope({ id: 'a 1', reason: 'r', evidences: [] }));
  });

  it('loads eligible works with optional search query', () => {
    service.getEligibleWorks('ev1', ' W-01 ').subscribe((works) => expect(works.length).toBe(1));
    const request = http.expectOne(
      (r) => r.url === `${environment.apiUrl}/evaluations/ev1/appeals/eligible-works`,
    );
    expect(request.request.method).toBe('GET');
    expect(request.request.params.get('search')).toBe('W-01');
    request.flush(envelope([{ workId: 'w1' }]));
  });

  it('loads eligible risk events for an evaluation', () => {
    service.getEligibleRiskEvents('ev1').subscribe((events) => expect(events.length).toBe(1));
    const request = http.expectOne(
      `${environment.apiUrl}/evaluations/ev1/appeals/eligible-risk-events`,
    );
    expect(request.request.method).toBe('GET');
    request.flush(envelope([{ riskEventId: 'r1' }]));
  });

  it('files an evaluation appeal as multipart', () => {
    const form = new FormData();
    form.append('appealType', 'WORK');
    form.append('workId', 'w1');
    form.append('reason', 'Mismatch in Core Banking');
    service.createForEvaluation('ev1', form).subscribe((detail) => expect(detail.id).toBe('a1'));
    const request = http.expectOne(`${environment.apiUrl}/evaluations/ev1/appeals`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toBe(form);
    request.flush(envelope({ id: 'a1' }));
  });

  it('withdraws an appeal', () => {
    service.withdraw('a1').subscribe((detail) => expect(detail.status).toBe('WITHDRAWN'));
    const request = http.expectOne(`${base}/a1/withdraw`);
    expect(request.request.method).toBe('POST');
    request.flush(envelope({ id: 'a1', status: 'WITHDRAWN' }));
  });

  it('posts DM review action', () => {
    service
      .dmReview('a1', { action: 'FORWARD', note: 'Verified' })
      .subscribe((detail) => expect(detail.status).toBe('FORWARDED_TO_BM'));
    const request = http.expectOne(`${base}/a1/dm-review`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ action: 'FORWARD', note: 'Verified' });
    request.flush(envelope({ id: 'a1', status: 'FORWARDED_TO_BM' }));
  });

  it('posts QA decision as multipart', () => {
    const form = new FormData();
    form.append('decision', 'ACCEPT');
    service.qaDecide('a1', form).subscribe((detail) => expect(detail.status).toBe('ACCEPTED'));
    const request = http.expectOne(`${base}/a1/qa-decision`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toBe(form);
    request.flush(envelope({ id: 'a1', status: 'ACCEPTED' }));
  });

  it('posts BM reject as multipart', () => {
    const form = new FormData();
    form.append('note', 'Evidence does not match');
    service.bmReject('a1', form).subscribe((detail) => expect(detail.status).toBe('REJECTED'));
    const request = http.expectOne(`${base}/a1/bm-reject`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toBe(form);
    request.flush(envelope({ id: 'a1', status: 'REJECTED' }));
  });

  it('submits forwarded work appeals to head office', () => {
    service
      .submitWorkAppealsToHeadOffice({ periodId: 'p1', note: 'Batch sync' })
      .subscribe((result) => expect(result.processedCount).toBe(2));
    const request = http.expectOne(`${base}/work/submit-to-head-office`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ periodId: 'p1', note: 'Batch sync' });
    request.flush(
      envelope({
        processedCount: 2,
        updatedWorkCodes: ['W-01', 'W-02'],
        recalculatedEvaluationIds: ['ev1'],
        appeals: [],
      }),
    );
  });

  it('fetches evidence as a blob from the API origin so the bearer token is attached', () => {
    service.evidence('/evidence/e1/preview').subscribe((blob) => expect(blob.size).toBe(3));
    const request = http.expectOne(`${environment.apiUrl}/evidence/e1/preview`);
    expect(request.request.responseType).toBe('blob');
    request.flush(new Blob(['abc']));
  });

  it('throws when the envelope reports a failure', () => {
    let failure: unknown;
    service.detail('a1').subscribe({ error: (error: unknown) => (failure = error) });
    http.expectOne(`${base}/a1`).flush({ success: false, status: 200, data: null });
    expect(failure).toBeInstanceOf(Error);
  });
});
