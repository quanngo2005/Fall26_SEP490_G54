import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import {
  SaveTargetChanges,
  TargetAdjustment,
  TargetChangeRequest,
  TargetChangeRequestDetail,
  TargetChangesResult,
} from './target-change.models';

/** Changes of a sent year by a department and the branch manager's answers (contract "Change requests"). */
@Injectable({ providedIn: 'root' })
export class TargetChangeService {
  private readonly http = inject(HttpClient);
  private readonly own = `${environment.apiUrl}/target-assignments/employee-plan`;
  private readonly branch = `${environment.apiUrl}/target-assignments/change-requests`;

  /** The numbers a change starts from. */
  adjustment(departmentId: string, year: number): Observable<TargetAdjustment> {
    const params = new HttpParams().set('departmentId', departmentId).set('year', year);
    return this.http
      .get<ApiResponse<TargetAdjustment>>(`${this.own}/adjustment`, { params })
      .pipe(map(unwrap));
  }

  /** Puts in effect what the department decides and sends the rest to the branch manager. */
  save(changes: SaveTargetChanges): Observable<TargetChangesResult> {
    return this.http
      .post<ApiResponse<TargetChangesResult>>(`${this.own}/changes`, changes)
      .pipe(map(unwrap));
  }

  /** The requests a department sent, latest first. */
  sent(departmentId: string): Observable<TargetChangeRequest[]> {
    const params = new HttpParams().set('departmentId', departmentId);
    return this.http
      .get<ApiResponse<TargetChangeRequest[]>>(`${this.own}/requests`, { params })
      .pipe(map(unwrap));
  }

  withdraw(requestId: string): Observable<void> {
    return this.http.delete(`${this.own}/requests/${requestId}`).pipe(map(() => undefined));
  }

  /** The requests of the departments of a branch, latest first. */
  received(branchId: string): Observable<TargetChangeRequest[]> {
    const params = new HttpParams().set('branchId', branchId);
    return this.http
      .get<ApiResponse<TargetChangeRequest[]>>(this.branch, { params })
      .pipe(map(unwrap));
  }

  detail(requestId: string): Observable<TargetChangeRequestDetail> {
    return this.http
      .get<ApiResponse<TargetChangeRequestDetail>>(`${this.branch}/${requestId}`)
      .pipe(map(unwrap));
  }

  /** Approving puts the numbers in effect; rejecting needs a note. */
  decide(
    requestId: string,
    answer: 'approve' | 'reject',
    note: string | null,
  ): Observable<TargetChangeRequest> {
    return this.http
      .post<ApiResponse<TargetChangeRequest>>(`${this.branch}/${requestId}/${answer}`, { note })
      .pipe(map(unwrap));
  }
}

/** An empty or failed body is an error, never an automatic success. */
function unwrap<T>(response: ApiResponse<T>): T {
  if (!response.success || response.data === undefined || response.data === null) {
    throw new Error(response.message ?? 'Empty response');
  }
  return response.data;
}
