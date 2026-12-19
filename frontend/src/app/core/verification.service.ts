import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import { PagedResult } from './paged-result.model';
import {
  VerificationDecisionPayload,
  VerificationDecisionResult,
  VerificationDossier,
  VerificationHistoryItem,
  VerificationQueueItem,
} from './verification.models';

@Injectable({ providedIn: 'root' })
export class VerificationService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/verifications`;

  queue(page: number): Observable<PagedResult<VerificationQueueItem>> {
    const params = new HttpParams().set('page', page);
    return this.http
      .get<ApiResponse<PagedResult<VerificationQueueItem>>>(this.url, { params })
      .pipe(map((response) => this.unwrap(response)));
  }

  dossier(submissionId: string): Observable<VerificationDossier> {
    return this.http
      .get<ApiResponse<VerificationDossier>>(
        `${this.url}/${encodeURIComponent(submissionId)}/dossier`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  history(submissionId: string): Observable<VerificationHistoryItem[]> {
    return this.http
      .get<ApiResponse<VerificationHistoryItem[]>>(
        `${this.url}/${encodeURIComponent(submissionId)}/history`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  submitDecision(
    submissionId: string,
    payload: VerificationDecisionPayload,
  ): Observable<VerificationDecisionResult> {
    return this.http
      .post<ApiResponse<VerificationDecisionResult>>(
        `${this.url}/${encodeURIComponent(submissionId)}/decision`,
        payload,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Evidence files require the bearer token, so they are fetched as a blob instead of linked directly. */
  evidence(evidenceId: string): Observable<Blob> {
    return this.http.get(
      `${environment.apiUrl}/evidence/${encodeURIComponent(evidenceId)}/preview`,
      { responseType: 'blob' },
    );
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data == null)
      throw new Error('Invalid verification response');
    return response.data;
  }
}
