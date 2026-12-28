import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import {
  PlanCellInput,
  PlanCompletion,
  PlanDepartmentKpi,
  PlanEmployee,
  PlanMonthInput,
  PlanQuarterInput,
  ApplyVersionInput,
  PlanVersionDetail,
  TargetPlanDraft,
  TargetPlanDraftItem,
  VersionCellInput,
  VersionKpiInput,
  VersionImpact,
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

  /** The plan; `withKpis` are read as if they had just been put into it, for a version that adds them. */
  get(branchId: string, year: number, withKpis: readonly string[] = []): Observable<YearPlan> {
    let params = new HttpParams().set('branchId', branchId).set('year', year);
    for (const id of withKpis) {
      params = params.append('withKpis', id);
    }
    return this.http
      .get<ApiResponse<YearPlan>>(`${this.url}/year-plan`, { params })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** The employees behind a published year: targets, monthly results and secondary targets (`year-plan/employees`). */
  employees(branchId: string, year: number): Observable<PlanEmployee[]> {
    const params = new HttpParams().set('branchId', branchId).set('year', year);
    return this.http
      .get<ApiResponse<{ year: number; rows: PlanEmployee[] }>>(`${this.url}/year-plan/employees`, {
        params,
      })
      .pipe(map((response) => this.unwrap(response).rows));
  }

  /** How far a branch or a department has met its published year, or one quarter of it (`plan-completion`). */
  completion(
    departmentId: string,
    year: number,
    quarter: number | null = null,
  ): Observable<PlanCompletion> {
    let params = new HttpParams().set('departmentId', departmentId).set('year', year);
    if (quarter !== null) {
      params = params.set('quarter', quarter);
    }
    return this.http
      .get<ApiResponse<PlanCompletion>>(`${this.url}/plan-completion`, { params })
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

  /** `PUT year-plan/departments`: gives KPIs to departments (no number yet) or takes them back. */
  updateDepartments(
    branchId: string,
    year: number,
    add: PlanDepartmentKpi[],
    remove: PlanDepartmentKpi[],
  ): Observable<YearPlan> {
    return this.http
      .put<ApiResponse<YearPlan>>(`${this.url}/year-plan/departments`, {
        branchId,
        year,
        add,
        remove,
      })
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

  /** `PUT year-plan/months`: the 3 DRAFT months of a quarter (branch months follow the departments). */
  saveMonths(branchId: string, year: number, rows: PlanMonthInput[]): Observable<YearPlan> {
    return this.http
      .put<ApiResponse<YearPlan>>(`${this.url}/year-plan/months`, { branchId, year, rows })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** `POST year-plan/versions`: a DRAFT copy of the version in effect. */
  createVersion(branchId: string, year: number, name: string): Observable<PlanVersionDetail> {
    return this.http
      .post<ApiResponse<PlanVersionDetail>>(`${this.url}/year-plan/versions`, {
        branchId,
        year,
        name,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  getVersion(id: string): Observable<PlanVersionDetail> {
    return this.http
      .get<ApiResponse<PlanVersionDetail>>(`${this.url}/year-plan/versions/${id}`)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** `PUT year-plan/versions/{id}/cells`: the server recalculates the totals. */
  saveVersionCells(id: string, cells: VersionCellInput[]): Observable<PlanVersionDetail> {
    return this.http
      .put<ApiResponse<PlanVersionDetail>>(`${this.url}/year-plan/versions/${id}/cells`, { cells })
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Gives KPIs, or departments of a KPI, that the plan in effect does not have, or takes them out of the draft again. */
  saveVersionKpis(
    id: string,
    add: VersionKpiInput[],
    remove: VersionKpiInput[],
  ): Observable<PlanVersionDetail> {
    return this.http
      .put<ApiResponse<PlanVersionDetail>>(`${this.url}/year-plan/versions/${id}/kpis`, {
        add,
        remove,
      })
      .pipe(map((response) => this.unwrap(response)));
  }

  deleteVersion(id: string): Observable<void> {
    return this.http.delete(`${this.url}/year-plan/versions/${id}`).pipe(map(() => undefined));
  }

  versionImpact(id: string): Observable<VersionImpact> {
    return this.http
      .get<ApiResponse<VersionImpact>>(`${this.url}/year-plan/versions/${id}/impact`)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** Sends a draft to the managers of the departments it changes. */
  applyVersion(id: string, input: ApplyVersionInput): Observable<PlanVersionDetail> {
    return this.http
      .post<ApiResponse<PlanVersionDetail>>(`${this.url}/year-plan/versions/${id}/apply`, input)
      .pipe(map((response) => this.unwrap(response)));
  }

  /** The file of the issued document of a draft, in place of the one it had. */
  saveVersionDocument(id: string, file: File): Observable<PlanVersionDetail> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http
      .put<ApiResponse<PlanVersionDetail>>(`${this.url}/year-plan/versions/${id}/document`, form)
      .pipe(map((response) => this.unwrap(response)));
  }

  deleteVersionDocument(id: string): Observable<PlanVersionDetail> {
    return this.http
      .delete<ApiResponse<PlanVersionDetail>>(`${this.url}/year-plan/versions/${id}/document`)
      .pipe(map((response) => this.unwrap(response)));
  }

  versionDocument(id: string): Observable<Blob> {
    return this.http.get(`${this.url}/year-plan/versions/${id}/document`, { responseType: 'blob' });
  }

  /** `GET /import/template?branchId&year`: the workbook to fill in with the numbers of the head office. */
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
