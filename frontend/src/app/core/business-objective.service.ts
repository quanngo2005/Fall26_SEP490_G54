import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import {
  BusinessObjective,
  BusinessObjectiveDetail,
  BusinessObjectiveFilter,
  BusinessObjectiveSaveRequest,
  KpiOption,
  ObjectiveKpi,
} from './business-objective.models';

@Injectable({ providedIn: 'root' })
export class BusinessObjectiveService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/business-objectives`;

  list(filter: BusinessObjectiveFilter = {}): Observable<BusinessObjective[]> {
    return this.http
      .get<ApiResponse<BusinessObjective[]>>(this.url, { params: this.params(filter) })
      .pipe(map((response) => this.unwrap(response)));
  }

  detail(id: string): Observable<BusinessObjectiveDetail> {
    return this.http
      .get<ApiResponse<BusinessObjectiveDetail>>(`${this.url}/${encodeURIComponent(id)}`)
      .pipe(map((response) => this.unwrap(response)));
  }

  create(payload: BusinessObjectiveSaveRequest): Observable<BusinessObjective> {
    return this.http
      .post<ApiResponse<BusinessObjective>>(this.url, payload)
      .pipe(map((response) => this.unwrap(response)));
  }

  update(id: string, payload: BusinessObjectiveSaveRequest): Observable<BusinessObjective> {
    return this.http
      .put<ApiResponse<BusinessObjective>>(`${this.url}/${encodeURIComponent(id)}`, payload)
      .pipe(map((response) => this.unwrap(response)));
  }

  remove(id: string): Observable<void> {
    return this.http.delete<ApiResponse<unknown>>(`${this.url}/${encodeURIComponent(id)}`).pipe(
      map((response) => {
        if (!response.success) throw new Error('Invalid business objective response');
      }),
    );
  }

  kpis(objectiveId: string): Observable<ObjectiveKpi[]> {
    return this.http
      .get<ApiResponse<ObjectiveKpi[]>>(`${this.url}/${encodeURIComponent(objectiveId)}/kpis`)
      .pipe(map((response) => this.unwrap(response)));
  }

  availableKpis(objectiveId: string): Observable<KpiOption[]> {
    return this.http
      .get<ApiResponse<KpiOption[]>>(
        `${this.url}/${encodeURIComponent(objectiveId)}/kpis/available`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  addKpi(objectiveId: string, kpiDefinitionId: string): Observable<ObjectiveKpi> {
    return this.http
      .post<ApiResponse<ObjectiveKpi>>(`${this.url}/${encodeURIComponent(objectiveId)}/kpis`, {
        kpiDefinitionId,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  removeKpi(objectiveId: string, kpiId: string): Observable<void> {
    return this.http
      .delete<ApiResponse<unknown>>(
        `${this.url}/${encodeURIComponent(objectiveId)}/kpis/${encodeURIComponent(kpiId)}`,
      )
      .pipe(
        map((response) => {
          if (!response.success) throw new Error('Invalid business objective response');
        }),
      );
  }

  private params(filter: BusinessObjectiveFilter): HttpParams {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filter)) {
      if (value !== undefined && value !== null && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return params;
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data == null) {
      throw new Error('Invalid business objective response');
    }
    return response.data;
  }
}
