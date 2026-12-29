import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import {
  SubmissionContext,
  SubmissionDetail,
  SubmissionResult,
  WorkTransactions,
} from './result-submission.models';

@Injectable({ providedIn: 'root' })
export class ResultSubmissionService {
  private readonly http = inject(HttpClient);
  private readonly url = environment.apiUrl;

  getSubmission(submissionId: string): Observable<SubmissionDetail> {
    return this.http
      .get<ApiResponse<SubmissionDetail>>(
        `${this.url}/submissions/${encodeURIComponent(submissionId)}`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  getSubmissionsByWork(workId: string): Observable<SubmissionDetail[]> {
    return this.http
      .get<ApiResponse<SubmissionDetail[]>>(
        `${this.url}/works/${encodeURIComponent(workId)}/submissions`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  getSubmissionContext(workId: string): Observable<SubmissionContext> {
    return this.http
      .get<ApiResponse<SubmissionContext>>(
        `${this.url}/works/${encodeURIComponent(workId)}/submission-context`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  createSubmission(workId: string, formData: FormData): Observable<SubmissionResult> {
    return this.http
      .post<ApiResponse<SubmissionResult>>(
        `${this.url}/works/${encodeURIComponent(workId)}/submissions`,
        formData,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Attaches transaction codes to the work; the server reconciles them against the imported data. */
  addTransactionCodes(workId: string, transactionCodes: string[]): Observable<WorkTransactions> {
    return this.http
      .post<ApiResponse<WorkTransactions>>(
        `${this.url}/works/${encodeURIComponent(workId)}/transactions`,
        { transactionCodes },
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  getTransactionCodes(workId: string): Observable<WorkTransactions> {
    return this.http
      .get<ApiResponse<WorkTransactions>>(
        `${this.url}/works/${encodeURIComponent(workId)}/transactions`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Takes a code that has not matched off the work; removing the last one of a submitted work reopens it. */
  removeTransactionCode(workId: string, transactionId: string): Observable<WorkTransactions> {
    return this.http
      .delete<ApiResponse<WorkTransactions>>(
        `${this.url}/works/${encodeURIComponent(workId)}/transactions/${encodeURIComponent(transactionId)}`,
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Corrects the customer CIF of a work that is not confirmed; codes refused for the old CIF are reconciled again. */
  correctCustomerCif(
    workId: string,
    customerCif: string,
    reason: string,
  ): Observable<WorkTransactions> {
    return this.http
      .patch<ApiResponse<WorkTransactions>>(
        `${this.url}/works/${encodeURIComponent(workId)}/customer-cif`,
        { customerCif, reason },
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  withdraw(submissionId: string): Observable<SubmissionResult> {
    return this.http
      .post<ApiResponse<SubmissionResult>>(
        `${this.url}/submissions/${encodeURIComponent(submissionId)}/withdraw`,
        {},
      )
      .pipe(map((response) => this.unwrap(response)));
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data == null) {
      throw new Error(response.message || 'Invalid result submission response');
    }
    return response.data;
  }
}
