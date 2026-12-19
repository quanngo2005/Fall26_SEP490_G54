import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../environments/environment';
import { EmployeeImportService } from './employee-import.service';

describe('EmployeeImportService', () => {
  it('downloads the template and sends the selected file in preview and commit', () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const service = TestBed.inject(EmployeeImportService);
    const http = TestBed.inject(HttpTestingController);
    const url = `${environment.apiUrl}/data-imports/employees`;
    const file = new File(['data'], 'employees.xlsx');
    service.template().subscribe();
    const template = http.expectOne(`${url}/template`);
    expect(template.request.responseType).toBe('blob');
    template.flush(new Blob());
    service.preview(file).subscribe((preview) => expect(preview.summary.valid).toBe(1));
    const preview = http.expectOne(`${url}/preview`);
    expect((preview.request.body as FormData).get('file')).toBe(file);
    preview.flush({
      success: true,
      data: {
        fileName: file.name,
        summary: { totalRows: 1, valid: 1, invalid: 0, create: 1, update: 0 },
        rows: [],
      },
    });
    service.commit(file).subscribe({ error: (error) => expect(error.status).toBe(422) });
    const commit = http.expectOne(`${url}/commit`);
    expect((commit.request.body as FormData).get('file')).toBe(file);
    commit.flush({ success: false }, { status: 422, statusText: 'Unprocessable Entity' });
    http.verify();
  });
});
