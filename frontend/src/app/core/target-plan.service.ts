import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import {
  PlanCellInput,
  PlanQuarterInput,
  TargetPlanDraft,
  TargetPlanDraftItem,
  YearPlan,
  YearPlanSummary,
} from './target-plan.models';

/** `/target-assignments/year-plan`: the BM year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan"). */
@Injectable({ providedIn: 'root' })
export class TargetPlanService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/target-assignments`;

  /** Every year of the branch with a plan or a saved version, newest first (`year-plans`). */
  list(branchId: string): Observable<YearPlanSummary[]> {
    return this.http
      .get<ApiResponse<YearPlanSummary[]>>(`${this.url}/year-plans`, {
        params: new HttpParams().set('branchId', branchId),
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  get(branchId: string, year: number): Observable<YearPlan> {
    const params = new HttpParams().set('branchId', branchId).set('year', year);
    return this.http
      .get<ApiResponse<YearPlan>>(`${this.url}/year-plan`, { params })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Saved versions of a year plan, newest first (`year-plan/drafts`). */
  listDrafts(branchId: string, year: number): Observable<TargetPlanDraftItem[]> {
    const params = new HttpParams().set('branchId', branchId).set('year', year);
    return this.http
      .get<ApiResponse<TargetPlanDraftItem[]>>(`${this.url}/year-plan/drafts`, { params })
      .pipe(map((response) => this.unwrap(response)));
  }

  getDraft(draftId: string): Observable<TargetPlanDraft> {
    return this.http
      .get<ApiResponse<TargetPlanDraft>>(`${this.url}/year-plan/drafts/${draftId}`)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Saves a new version; an empty payload is a plan started with no KPI (201). */
  createDraft(
    branchId: string,
    year: number,
    name: string | null,
    payload: string | null,
  ): Observable<TargetPlanDraft> {
    return this.http
      .post<ApiResponse<TargetPlanDraft>>(`${this.url}/year-plan/drafts`, {
        branchId,
        year,
        name,
        payload,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Renames a version and/or replaces its plan document. Null fields are left as they are. */
  updateDraft(
    draftId: string,
    change: { name?: string | null; payload?: string | null },
  ): Observable<TargetPlanDraft> {
    return this.http
      .put<ApiResponse<TargetPlanDraft>>(`${this.url}/year-plan/drafts/${draftId}`, change)
      .pipe(map((response) => this.unwrap(response)));
  }

  deleteDraft(draftId: string): Observable<void> {
    return this.http.delete(`${this.url}/year-plan/drafts/${draftId}`).pipe(map(() => undefined));
  }

  /** Deletes a year that is still a DRAFT with its KPIs, numbers, quarters and saved versions (204). */
  deleteYear(branchId: string, year: number): Observable<void> {
    const params = new HttpParams().set('branchId', branchId).set('year', year);
    return this.http.delete(`${this.url}/year-plan`, { params }).pipe(map(() => undefined));
  }

  /** Creates the DRAFT plan of a year with the picked KPIs (201). */
  create(branchId: string, year: number, kpiIds: string[]): Observable<YearPlan> {
    return this.http
      .post<ApiResponse<YearPlan>>(`${this.url}/year-plan`, { branchId, year, kpiIds })
      .pipe(map((response) => this.unwrap(response)));
  }

  updateKpis(
    branchId: string,
    year: number,
    add: string[],
    remove: string[],
  ): Observable<YearPlan> {
    return this.http
      .put<ApiResponse<YearPlan>>(`${this.url}/year-plan/kpis`, { branchId, year, add, remove })
      .pipe(map((response) => this.unwrap(response)));
  }

  saveCells(branchId: string, year: number, cells: PlanCellInput[]): Observable<YearPlan> {
    return this.http
      .put<ApiResponse<YearPlan>>(`${this.url}/year-plan/cells`, { branchId, year, cells })
      .pipe(map((response) => this.unwrap(response)));
  }

  saveQuarters(branchId: string, year: number, rows: PlanQuarterInput[]): Observable<YearPlan> {
    return this.http
      .put<ApiResponse<YearPlan>>(`${this.url}/year-plan/quarters`, { branchId, year, rows })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** `GET /import/template?year&branchId`: the workbook pre-filled with the plan's KPIs and department sheet. */
  downloadTemplate(branchId: string, year: number): Observable<Blob> {
    return this.http.get(`${this.url}/import/template`, {
      params: new HttpParams().set('year', year).set('branchId', branchId),
      responseType: 'blob',
    });
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data == null) {
      throw new Error('Invalid year plan response');
    }
    return response.data;
  }
}
