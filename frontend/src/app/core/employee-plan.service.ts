import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import {
  EmployeeAdjustRow,
  EmployeePeriod,
  EmployeePeriodCellInput,
  EmployeePlan,
  EmployeePlanCellInput,
  EmployeePlanDraft,
  EmployeePlanDraftItem,
  EmployeePlanQuarterInput,
  EmployeePlanSummary,
} from './employee-plan.models';

/** `/target-assignments/employee-plan…`: the DM employee plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Employee plan"). */
@Injectable({ providedIn: 'root' })
export class EmployeePlanService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/target-assignments`;

  /** Every year of the department with department numbers or a saved version, newest first. */
  list(departmentId: string): Observable<EmployeePlanSummary[]> {
    return this.http
      .get<ApiResponse<EmployeePlanSummary[]>>(`${this.url}/employee-plans`, {
        params: new HttpParams().set('departmentId', departmentId),
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  get(departmentId: string, year: number): Observable<EmployeePlan> {
    return this.http
      .get<ApiResponse<EmployeePlan>>(`${this.url}/employee-plan`, {
        params: this.scope(departmentId, year),
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  saveCells(
    departmentId: string,
    year: number,
    cells: EmployeePlanCellInput[],
  ): Observable<EmployeePlan> {
    return this.http
      .put<ApiResponse<EmployeePlan>>(`${this.url}/employee-plan/cells`, {
        departmentId,
        year,
        cells,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  saveQuarters(
    departmentId: string,
    year: number,
    rows: EmployeePlanQuarterInput[],
  ): Observable<EmployeePlan> {
    return this.http
      .put<ApiResponse<EmployeePlan>>(`${this.url}/employee-plan/quarters`, {
        departmentId,
        year,
        rows,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Deletes the employee split of a year that is not sent yet; the department numbers stay. */
  deleteYear(departmentId: string, year: number): Observable<void> {
    return this.http
      .delete(`${this.url}/employee-plan`, { params: this.scope(departmentId, year) })
      .pipe(map(() => undefined));
  }

  /** Publishes every KPI of the department to the employees (blocked until the numbers match). */
  publish(deptYearId: string): Observable<void> {
    return this.http
      .post(`${this.url}/${deptYearId}/publish-employees`, null)
      .pipe(map(() => undefined));
  }

  /** Changes a published KPI with a reason; the changed employees must reconfirm. */
  adjust(
    deptYearId: string,
    employees: EmployeeAdjustRow[],
    changeReason: string,
  ): Observable<void> {
    return this.http
      .put(`${this.url}/${deptYearId}/employee-allocation/adjust`, { employees, changeReason })
      .pipe(map(() => undefined));
  }

  /** Detail of a year, quarter or month of a sent year: targets, actuals and progress by employee. */
  getPeriod(departmentId: string, year: number, period: string): Observable<EmployeePeriod> {
    return this.http
      .get<ApiResponse<EmployeePeriod>>(`${this.url}/employee-plan/period`, {
        params: this.scope(departmentId, year).set('period', period),
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Moves numbers between employees of an open period; the department total stays the same. */
  savePeriod(
    departmentId: string,
    year: number,
    period: string,
    reason: string,
    cells: EmployeePeriodCellInput[],
  ): Observable<EmployeePeriod> {
    return this.http
      .put<ApiResponse<EmployeePeriod>>(`${this.url}/employee-plan/period`, {
        departmentId,
        year,
        period,
        reason,
        cells,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  listDrafts(departmentId: string, year: number): Observable<EmployeePlanDraftItem[]> {
    return this.http
      .get<ApiResponse<EmployeePlanDraftItem[]>>(`${this.url}/employee-plan/drafts`, {
        params: this.scope(departmentId, year),
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  getDraft(draftId: string): Observable<EmployeePlanDraft> {
    return this.http
      .get<ApiResponse<EmployeePlanDraft>>(`${this.url}/employee-plan/drafts/${draftId}`)
      .pipe(map((response) => this.unwrap(response)));
  }

  createDraft(
    departmentId: string,
    year: number,
    name: string | null,
    payload: string,
  ): Observable<EmployeePlanDraft> {
    return this.http
      .post<ApiResponse<EmployeePlanDraft>>(`${this.url}/employee-plan/drafts`, {
        departmentId,
        year,
        name,
        payload,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  updateDraft(
    draftId: string,
    change: { name?: string | null; payload?: string | null },
  ): Observable<EmployeePlanDraft> {
    return this.http
      .put<ApiResponse<EmployeePlanDraft>>(`${this.url}/employee-plan/drafts/${draftId}`, change)
      .pipe(map((response) => this.unwrap(response)));
  }

  deleteDraft(draftId: string): Observable<void> {
    return this.http
      .delete(`${this.url}/employee-plan/drafts/${draftId}`)
      .pipe(map(() => undefined));
  }

  private scope(departmentId: string, year: number): HttpParams {
    return new HttpParams().set('departmentId', departmentId).set('year', year);
  }

  /** An empty or failed body is an error, never an automatic success. */
  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data === undefined || response.data === null) {
      throw new Error(response.message ?? 'Empty response');
    }
    return response.data;
  }
}
