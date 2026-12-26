import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { RoleSummary } from '../../core/role-permission.models';
import { RoleListComponent } from './role-list.component';

const roles: RoleSummary[] = [
  {
    id: 'r1',
    code: 'DEPT_MANAGER',
    name: 'Trưởng phòng',
    description: 'Quản lý phòng ban của mình',
    isSystem: true,
    accountCount: 4,
    status: 'Active',
  },
  {
    id: 'r2',
    code: 'SYSTEM_ADMIN',
    name: 'Quản trị hệ thống',
    description: 'Quản trị hệ thống',
    isSystem: true,
    accountCount: 2,
    status: 'Active',
  },
];

describe('RoleListComponent', () => {
  let http: HttpTestingController;
  const rolesUrl = `${environment.apiUrl}/roles`;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [RoleListComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function setup() {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(RoleListComponent);
    fixture.detectChanges();
    http.expectOne(rolesUrl).flush({ success: true, status: 200, data: roles });
    fixture.detectChanges();
    return fixture;
  }

  it('renders roles without Type column, shows Số tài khoản, and filters by keyword', () => {
    const fixture = setup();
    const el: HTMLElement = fixture.nativeElement;
    const headers = Array.from(el.querySelectorAll('thead th')).map((th) => th.textContent?.trim());
    expect(headers).toEqual(['Mã vai trò', 'Tên vai trò', 'Mô tả', 'Số tài khoản', 'Trạng thái']);
    expect(el.querySelectorAll('tbody tr').length).toBe(2);

    const input = el.querySelector('input[type="search"]') as HTMLInputElement;
    input.value = 'SYSTEM_ADMIN';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.textContent).toContain('Quản trị hệ thống');
  });

  it('opens the drawer and loads granted permissions, accounts, and audit history', () => {
    const fixture = setup();
    const el: HTMLElement = fixture.nativeElement;
    (el.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();

    http.expectOne(`${rolesUrl}/r1/permission-matrix`).flush({
      success: true,
      status: 200,
      data: {
        roleId: 'r1',
        roleCode: 'DEPT_MANAGER',
        roleName: 'Trưởng phòng',
        version: 100,
        modules: [
          {
            module: 'work',
            permissions: [
              {
                permissionId: 'p1',
                code: 'WORK_READ',
                name: 'Xem công việc',
                resource: 'work',
                action: 'read',
                scope: 'Dept',
                locked: false,
                lockReasonCode: null,
                allowedScopes: ['Own', 'Dept', 'Branch', 'All'],
              },
              {
                permissionId: 'p2',
                code: 'WORK_CREATE',
                name: 'Tạo công việc',
                resource: 'work',
                action: 'create',
                scope: null,
                locked: false,
                lockReasonCode: null,
                allowedScopes: ['Own', 'Dept', 'Branch', 'All'],
              },
            ],
          },
        ],
      },
    });
    fixture.detectChanges();

    const permRows = el.querySelectorAll('.drawer .perm-row:not(.perm-head)');
    expect(permRows.length).toBe(1);
    expect(permRows[0].textContent).toContain('Xem công việc');
    expect(permRows[0].textContent).toContain('Trong phòng');
    const permChip = permRows[0].querySelector<HTMLElement>('.scope-chip')!;
    expect(permChip.getAttribute('title')).toBe('Dữ liệu thuộc phòng ban của tài khoản');

    const tabs = Array.from(el.querySelectorAll<HTMLButtonElement>('.drawer [role="tab"]'));
    tabs[2].click();
    fixture.detectChanges();
    http.expectOne(`${rolesUrl}/r1/accounts`).flush({
      success: true,
      status: 200,
      data: [
        {
          id: 'acc1',
          username: 'manager@bpms.com',
          employeeCode: 'NV002',
          fullName: 'Nguyễn Văn B',
          departmentName: 'Phòng Kinh doanh',
          status: 'ACTIVE',
        },
      ],
    });
    fixture.detectChanges();
    expect(el.textContent).toContain('NV002');
    expect(el.textContent).toContain('Nguyễn Văn B');

    tabs[3].click();
    fixture.detectChanges();
    http.expectOne(`${rolesUrl}/r1/history`).flush({
      success: true,
      status: 200,
      data: [
        {
          id: 'h1',
          action: 'Update',
          actorName: 'Development Administrator',
          occurredAt: '2026-12-16T09:00:00Z',
          changes: [
            {
              permissionCode: 'WORK_READ',
              permissionName: 'Xem công việc',
              oldScope: 'Own',
              newScope: 'Dept',
            },
          ],
        },
      ],
    });
    fixture.detectChanges();
    expect(el.textContent).toContain('Development Administrator');
    expect(el.textContent).toContain('Xem công việc');

    // Live EN switch updates headers and permission labels
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(el.textContent).toContain('Roles & permissions');
    expect(el.textContent).toContain('View work');
    expect(el.textContent).toContain('Own department');

    tabs[1].click();
    fixture.detectChanges();
    expect(el.querySelector('.drawer')?.textContent).toContain('Data scope');
    expect(el.querySelector('.drawer .scope-chip')?.getAttribute('title')).toBe(
      "Records within the user's department",
    );
  });
});
