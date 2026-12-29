import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import {
  MyTargetConfirmResult,
  MyTargetChange,
  MyTargetFeedback,
  MyTargetFeedbackRequest,
  MyTargetProgress,
  MyTargetYear,
  ProgressPeriod,
} from './my-targets.models';

/**
 * HTTP client for the employee "my-targets" endpoints (docs/api/TARGET_ALLOCATION_CONTRACT.md § Employee side).
 * Owned by `features/my-targets/**`: new calls for this feature go here, never in `core/`.
 */
@Injectable({ providedIn: 'root' })
export class MyTargetsService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/my-targets`;

  year(year: number): Observable<MyTargetYear> {
    return this.http
      .get<ApiResponse<MyTargetYear>>(`${this.url}/${year}`)
      .pipe(map((response) => response.data));
  }

  confirm(year: number): Observable<MyTargetConfirmResult> {
    return this.http
      .post<ApiResponse<MyTargetConfirmResult>>(`${this.url}/${year}/confirm`, {})
      .pipe(map((response) => response.data));
  }

  feedback(year: number, request: MyTargetFeedbackRequest): Observable<MyTargetFeedback> {
    return this.http
      .post<ApiResponse<MyTargetFeedback>>(`${this.url}/${year}/feedback`, request)
      .pipe(map((response) => response.data));
  }

  /** What the employee sent about a KPI, latest first, with the replies. */
  myFeedback(year: number, kpiId: string): Observable<MyTargetFeedback[]> {
    const params = new HttpParams().set('kpiId', kpiId);
    return this.http
      .get<ApiResponse<MyTargetFeedback[]>>(`${this.url}/${year}/my-feedback`, { params })
      .pipe(map((response) => response.data));
  }

  /** The feedback of a department's employees, every year, latest first. */
  received(departmentId: string): Observable<MyTargetFeedback[]> {
    const params = new HttpParams().set('departmentId', departmentId);
    return this.http
      .get<ApiResponse<MyTargetFeedback[]>>(`${this.url}/feedback`, { params })
      .pipe(map((response) => response.data));
  }

  changes(year: number, employeeId: string, kpiId: string): Observable<MyTargetChange[]> {
    const params = new HttpParams().set('employeeId', employeeId).set('kpiId', kpiId);
    return this.http
      .get<ApiResponse<MyTargetChange[]>>(`${this.url}/${year}/change-log`, { params })
      .pipe(map((response) => response.data));
  }

  reply(feedbackId: string, reply: string): Observable<MyTargetFeedback> {
    return this.http
      .post<ApiResponse<MyTargetFeedback>>(`${this.url}/feedback/${feedbackId}/reply`, { reply })
      .pipe(map((response) => response.data));
  }

  progress(year: number, period: ProgressPeriod): Observable<MyTargetProgress> {
    const params = new HttpParams().set('period', period);
    return this.http
      .get<ApiResponse<MyTargetProgress>>(`${this.url}/${year}/progress`, { params })
      .pipe(map((response) => response.data));
  }
}
