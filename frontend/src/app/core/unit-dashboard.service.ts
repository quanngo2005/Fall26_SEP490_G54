import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import { EmployeeLedger, UnitDashboard, UnitTrend } from './unit-dashboard.models';

/** Home page of a department or branch manager (`docs/api/UNIT_DASHBOARD_CONTRACT.md`). */
@Injectable({ providedIn: 'root' })
export class UnitDashboardService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/unit-dashboards`;

  /** The caller's own unit without `unitId`; without `period` the API picks the running one. */
  get(unitId: string | null, period: string | null): Observable<UnitDashboard> {
    return this.read(`${this.url}/${unitId ? encodeURIComponent(unitId) : 'me'}`, { period });
  }

  trend(unitId: string, period: string): Observable<UnitTrend> {
    return this.read(`${this.url}/${encodeURIComponent(unitId)}/trend`, { period });
  }

  export(unitId: string, period: string): Observable<Blob> {
    return this.http.get(`${this.url}/${encodeURIComponent(unitId)}/export`, {
      params: new HttpParams().set('period', period),
      responseType: 'blob',
    });
  }

  ledger(
    employeeId: string,
    periodId: string,
    kpiId: string,
    pageSize: number,
  ): Observable<EmployeeLedger> {
    return this.read(
      `${environment.apiUrl}/performance-dashboard/employees/${encodeURIComponent(employeeId)}/ledger`,
      { periodId, kpiId, pageSize: String(pageSize) },
    );
  }

  private read<T>(url: string, query: Record<string, string | null>): Observable<T> {
    const params = Object.entries(query).reduce(
      (all, [key, value]) => (value === null ? all : all.set(key, value)),
      new HttpParams(),
    );
    return this.http.get<ApiResponse<T>>(url, { params }).pipe(
      map((response) => {
        if (!response?.success || response.data == null) {
          throw new HttpErrorResponse({ status: 200, url, error: response });
        }
        return response.data;
      }),
    );
  }
}
