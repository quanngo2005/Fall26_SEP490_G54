import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import {
  AppealDetail,
  AppealFilter,
  AppealListItem,
  AppealRiskEvent,
  DmReviewAppealRequest,
  EligibleAppealWork,
  HeadOfficeSyncResult,
  SubmitWorkAppealsToHeadOfficeRequest,
} from './appeal.models';
import { ApiResponse } from './api-response.model';
import { PagedResult } from './paged-result.model';

@Injectable({ providedIn: 'root' })
export class AppealService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/appeals`;

  list(filter: AppealFilter = {}): Observable<PagedResult<AppealListItem>> {
    return this.http
      .get<ApiResponse<PagedResult<AppealListItem>>>(this.url, { params: this.params(filter) })
      .pipe(map((response) => this.unwrap(response)));
  }

  detail(id: string): Observable<AppealDetail> {
    return this.http
      .get<ApiResponse<AppealDetail>>(`${this.url}/${encodeURIComponent(id)}`)
      .pipe(map((response) => this.unwrap(response)));
  }

  getEligibleWorks(evaluationId: string, search?: string): Observable<EligibleAppealWork[]> {
    let params = new HttpParams();
    if (search && search.trim().length > 0) {
      params = params.set('search', search.trim());
    }
    return this.http
      .get<ApiResponse<EligibleAppealWork[]>>(
        `${environment.apiUrl}/evaluations/${encodeURIComponent(evaluationId)}/appeals/eligible-works`,
        { params },
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  getEligibleRiskEvents(evaluationId: string): Observable<AppealRiskEvent[]> {
    return this.http
      .get<ApiResponse<AppealRiskEvent[]>>(
        `${environment.apiUrl}/evaluations/${encodeURIComponent(evaluationId)}/appeals/eligible-risk-events`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Files a WORK or RISK_EVENT appeal against a period evaluation (multipart). */
  createForEvaluation(evaluationId: string, form: FormData): Observable<AppealDetail> {
    return this.http
      .post<ApiResponse<AppealDetail>>(
        `${environment.apiUrl}/evaluations/${encodeURIComponent(evaluationId)}/appeals`,
        form,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  withdraw(id: string): Observable<AppealDetail> {
    return this.http
      .post<ApiResponse<AppealDetail>>(`${this.url}/${encodeURIComponent(id)}/withdraw`, {})
      .pipe(map((response) => this.unwrap(response)));
  }

  dmReview(id: string, request: DmReviewAppealRequest): Observable<AppealDetail> {
    return this.http
      .post<ApiResponse<AppealDetail>>(`${this.url}/${encodeURIComponent(id)}/dm-review`, request)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Multipart form: `decision` ('ACCEPT' | 'REJECT'), `note`, optional `files[]`. */
  qaDecide(id: string, form: FormData): Observable<AppealDetail> {
    return this.http
      .post<ApiResponse<AppealDetail>>(`${this.url}/${encodeURIComponent(id)}/qa-decision`, form)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Multipart form: `note`, optional `files[]`. */
  bmReject(id: string, form: FormData): Observable<AppealDetail> {
    return this.http
      .post<ApiResponse<AppealDetail>>(`${this.url}/${encodeURIComponent(id)}/bm-reject`, form)
      .pipe(map((response) => this.unwrap(response)));
  }

  submitWorkAppealsToHeadOffice(
    request: SubmitWorkAppealsToHeadOfficeRequest = {},
  ): Observable<HeadOfficeSyncResult> {
    return this.http
      .post<ApiResponse<HeadOfficeSyncResult>>(`${this.url}/work/submit-to-head-office`, request)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Evidence files need the bearer token, so they are fetched as a blob instead of linked directly. */
  evidence(path: string): Observable<Blob> {
    return this.http.get(`${environment.apiUrl}${path}`, { responseType: 'blob' });
  }

  private params(filter: AppealFilter): HttpParams {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value === undefined || value === null || value === '') continue;
      if (Array.isArray(value)) {
        if (value.length > 0) params = params.set(key, value.join(','));
        continue;
      }
      params = params.set(key, String(value));
    }
    return params;
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data == null) throw new Error('Invalid appeal response');
    return response.data;
  }
}
