import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { environment } from '../../environments/environment';
import { RolePermissionService } from './role-permission.service';

describe('RolePermissionService', () => {
  let service: RolePermissionService;
  let http: HttpTestingController;
  const url = `${environment.apiUrl}/roles`;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(RolePermissionService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('unwraps the role list', () => {
    let result: unknown;
    service.roles().subscribe((roles) => (result = roles));
    http.expectOne(url).flush({ success: true, status: 200, data: [{ id: 'r1' }] });
    expect(result).toEqual([{ id: 'r1' }]);
  });

  it('fetches role accounts and role audit history', () => {
    let accounts: unknown;
    let history: unknown;
    service.accounts('r1').subscribe((data) => (accounts = data));
    service.history('r1').subscribe((data) => (history = data));

    http.expectOne(`${url}/r1/accounts`).flush({
      success: true,
      status: 200,
      data: [
        {
          id: 'a1',
          username: 'a@bpms.com',
          employeeCode: 'NV001',
          fullName: 'Nguyễn Văn A',
          departmentName: 'Phòng KD',
          status: 'ACTIVE',
        },
      ],
    });
    http.expectOne(`${url}/r1/history`).flush({
      success: true,
      status: 200,
      data: [
        {
          id: 'h1',
          action: 'Update',
          actorName: 'Admin',
          occurredAt: '2026-12-16T09:00:00Z',
          changes: [],
        },
      ],
    });

    expect(Array.isArray(accounts)).toBeTrue();
    expect(Array.isArray(history)).toBeTrue();
  });

  it('encodes the role id and PUTs changes', () => {
    const payload = { version: 1, changes: [{ permissionId: 'p1', scope: 'Branch' as const }] };
    service.save('a/b', payload).subscribe();
    const req = http.expectOne(`${url}/a%2Fb/permission-matrix`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(payload);
    req.flush({
      success: true,
      status: 200,
      data: { roleId: 'a/b', roleCode: 'DM', roleName: 'Trưởng phòng', version: 2, modules: [] },
    });
  });

  it('errors when the envelope is unsuccessful', () => {
    let failed = false;
    service.matrix('r1').subscribe({ error: () => (failed = true) });
    http
      .expectOne(`${url}/r1/permission-matrix`)
      .flush({ success: false, status: 200, data: null, message: 'x' });
    expect(failed).toBeTrue();
  });
});
