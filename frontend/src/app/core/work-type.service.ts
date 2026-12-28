import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import { JobPositionDetail, JobPositionWorkType } from './job-position.models';
import { PagedResult } from './paged-result.model';
import {
  CreateWorkTypeRequest,
  KpiOption,
  MultiplierRequest,
  UpdateWorkTypeRequest,
  WorkTypeDetail,
  WorkTypeFilter,
  WorkTypeStatus,
  WorkTypeSummary,
} from './work-type.models';

@Injectable({ providedIn: 'root' })
export class WorkTypeService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/work-types`;
  private readonly jobPositionsUrl = `${environment.apiUrl}/job-positions`;

  list(filter: WorkTypeFilter = {}): Observable<PagedResult<WorkTypeDetail>> {
    return this.http
      .get<ApiResponse<PagedResult<WorkTypeDetail>>>(this.url, { params: this.params(filter) })
      .pipe(map((response) => this.unwrap(response)));
  }

  summary(status?: WorkTypeStatus | ''): Observable<WorkTypeSummary> {
    let params = new HttpParams();
    if (status) params = params.set('status', status);
    return this.http
      .get<ApiResponse<WorkTypeSummary>>(`${this.url}/summary`, { params })
      .pipe(map((response) => this.unwrap(response)));
  }

  kpis(): Observable<KpiOption[]> {
    return this.http
      .get<ApiResponse<KpiOption[]>>(`${this.url}/kpis`)
      .pipe(map((response) => this.unwrap(response)));
  }

  detail(id: string): Observable<WorkTypeDetail> {
    return this.http
      .get<ApiResponse<WorkTypeDetail>>(`${this.url}/${encodeURIComponent(id)}`)
      .pipe(map((response) => this.unwrap(response)));
  }

  changeStatus(id: string, status: WorkTypeStatus): Observable<void> {
    return this.http
      .patch<ApiResponse<unknown>>(`${this.url}/${encodeURIComponent(id)}/status`, { status })
      .pipe(
        map((response) => {
          if (!response.success) throw new Error('Invalid work type response');
        }),
      );
  }

  createWorkType(payload: CreateWorkTypeRequest): Observable<WorkTypeDetail> {
    return this.http
      .post<ApiResponse<WorkTypeDetail>>(this.url, payload)
      .pipe(map((response) => this.unwrap(response)));
  }

  updateWorkType(id: string, payload: UpdateWorkTypeRequest): Observable<WorkTypeDetail> {
    return this.http
      .put<ApiResponse<WorkTypeDetail>>(`${this.url}/${encodeURIComponent(id)}`, payload)
      .pipe(map((response) => this.unwrap(response)));
  }

  multiplierHistory(id: string): Observable<MultiplierRequest[]> {
    return this.http
      .get<ApiResponse<MultiplierRequest[]>>(
        `${this.url}/${encodeURIComponent(id)}/multiplier-requests`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  multiplierQueue(): Observable<MultiplierRequest[]> {
    return this.http
      .get<ApiResponse<MultiplierRequest[]>>(`${this.url}/multiplier-requests`, {
        params: { status: 'PENDING_APPROVAL' },
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  proposeMultiplier(
    id: string,
    kpiDefinitionId: string,
    effectiveFrom: string,
    proposedMultiplier: number,
  ): Observable<MultiplierRequest> {
    return this.http
      .post<ApiResponse<MultiplierRequest>>(
        `${this.url}/${encodeURIComponent(id)}/multiplier-requests`,
        { kpiDefinitionId, effectiveFrom, proposedMultiplier },
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  decideMultiplier(
    workTypeId: string,
    requestId: string,
    reason?: string,
  ): Observable<MultiplierRequest> {
    const action = reason === undefined ? 'approve' : 'reject';
    return this.http
      .post<ApiResponse<MultiplierRequest>>(
        `${this.url}/${encodeURIComponent(workTypeId)}/multiplier-requests/${encodeURIComponent(requestId)}/${action}`,
        reason === undefined ? null : { reason },
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  getPositionWorkTypes(positionId: string): Observable<JobPositionWorkType[]> {
    return this.http
      .get<ApiResponse<JobPositionWorkType[]>>(
        `${this.jobPositionsUrl}/${encodeURIComponent(positionId)}/work-types`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  assignPosition(positionId: string, workTypeId: string): Observable<JobPositionDetail> {
    return this.http
      .post<ApiResponse<JobPositionDetail>>(
        `${this.url}/${encodeURIComponent(workTypeId)}/positions/${encodeURIComponent(positionId)}`,
        null,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  unassignPosition(positionId: string, workTypeId: string): Observable<JobPositionDetail> {
    return this.http
      .delete<ApiResponse<JobPositionDetail>>(
        `${this.url}/${encodeURIComponent(workTypeId)}/positions/${encodeURIComponent(positionId)}`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  private params(filter: WorkTypeFilter): HttpParams {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value !== undefined && value !== null && value !== '')
        params = params.set(key, String(value));
    }
    return params;
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data == null) throw new Error('Invalid work type response');
    return response.data;
  }
}
