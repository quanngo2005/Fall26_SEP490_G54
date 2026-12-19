import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import { SalesDashboard, SalesKpiDetail } from './sales-dashboard.models';

@Injectable({ providedIn: 'root' })
export class SalesDashboardService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/my-dashboard/sales`;

  get(periodId?: string): Observable<SalesDashboard> {
    return this.read<SalesDashboard>(this.url, periodId);
  }

  export(periodId?: string): Observable<Blob> {
    const params = periodId ? new HttpParams().set('periodId', periodId) : new HttpParams();
    return this.http.get(`${this.url}/export`, { params, responseType: 'blob' });
  }

  getKpi(kpiId: string, periodId?: string): Observable<SalesKpiDetail> {
    return this.read<SalesKpiDetail>(`${this.url}/kpis/${encodeURIComponent(kpiId)}`, periodId);
  }

  private read<T>(url: string, periodId?: string): Observable<T> {
    const params = periodId ? new HttpParams().set('periodId', periodId) : new HttpParams();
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
