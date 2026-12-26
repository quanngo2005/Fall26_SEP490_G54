import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';

export interface EmployeeImportError {
  column: string;
  code: string;
  message: string;
}

/** A row that names another department: from that day on, `kpiCount` KPIs of the old one have to be handed over. */
export interface EmployeeImportTransfer {
  fromDepartment: string;
  toDepartment: string;
  effectiveFrom: string;
  kpiCount: number;
  managerName: string | null;
}

export interface EmployeeImportRow {
  rowNumber: number;
  action: 'CREATE' | 'UPDATE' | 'INVALID';
  data: Record<string, string | null>;
  errors: EmployeeImportError[];
  transfer?: EmployeeImportTransfer | null;
}

export interface EmployeeImportPreview {
  fileName: string;
  summary: { totalRows: number; valid: number; invalid: number; create: number; update: number };
  rows: EmployeeImportRow[];
}

export interface EmployeeImportResult {
  created: number;
  updated: number;
  skipped: number;
  newAccounts: { employeeCode: string; username: string; temporaryPassword: string }[];
  errors: { rowNumber: number; errors: EmployeeImportError[] }[];
}

@Injectable({ providedIn: 'root' })
export class EmployeeImportService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/data-imports/employees`;

  template(): Observable<Blob> {
    return this.http.get(`${this.url}/template`, { responseType: 'blob' });
  }

  preview(file: File): Observable<EmployeeImportPreview> {
    return this.upload<EmployeeImportPreview>('preview', file);
  }

  commit(file: File): Observable<EmployeeImportResult> {
    return this.upload<EmployeeImportResult>('commit', file);
  }

  private upload<T>(action: string, file: File): Observable<T> {
    const form = new FormData();
    form.append('file', file);
    return this.http.post<ApiResponse<T>>(`${this.url}/${action}`, form).pipe(
      map((response) => {
        if (!response.success || response.data == null)
          throw new Error('Invalid employee import response');
        return response.data;
      }),
    );
  }
}
