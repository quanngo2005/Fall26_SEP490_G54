import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import { PlanCellInput, PlanQuarterInput, YearPlan } from './target-plan.models';

/** `/target-assignments/year-plan`: the BM year plan (docs/api/TARGET_ALLOCATION_CONTRACT.md, "Year plan"). */
@Injectable({ providedIn: 'root' })
export class TargetPlanService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/target-assignments`;

  get(branchId: string, year: number): Observable<YearPlan> {
    const params = new HttpParams().set('branchId', branchId).set('year', year);
    return this.http
      .get<ApiResponse<YearPlan>>(`${this.url}/year-plan`, { params })
      .pipe(map((response) => this.unwrap(response)));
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
