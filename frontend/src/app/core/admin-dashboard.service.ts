import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { AdminDashboard } from './admin-dashboard.models';
import { ApiResponse } from './api-response.model';

/** System Administrator home dashboard. Contract: docs/api/ADMIN_DASHBOARD_CONTRACT.md. */
@Injectable({ providedIn: 'root' })
export class AdminDashboardService {
  private readonly http = inject(HttpClient);
  private readonly api = environment.apiUrl;

  get(): Observable<AdminDashboard> {
    return this.http
      .get<ApiResponse<AdminDashboard>>(`${this.api}/admin-dashboard`)
      .pipe(map((response) => response.data));
  }
}
