import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter, Router } from '@angular/router';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { RolePermissionItem, RolePermissionMatrix } from '../../core/role-permission.models';
import { RolePermissionMatrixComponent } from './role-permission-matrix.component';

const matrix: RolePermissionMatrix = {
  roleId: 'r1',
  roleCode: 'SYSTEM_ADMIN',
  roleName: 'Quản trị hệ thống',
  version: 3,
  modules: [
    {
      module: 'kpi',
      permissions: [
        {
          permissionId: 'p1',
          code: 'TARGET_MANAGE',
          name: 'Giao chỉ tiêu',
          resource: 'target',
          action: 'manage',
          scope: 'Dept',
          locked: false,
          lockReasonCode: null,
          allowedScopes: ['Own', 'Dept', 'Branch', 'All'],
        },
        {
          permissionId: 'p2',
          code: 'ROLE_UPDATE',
          name: 'Quản lý tài khoản và vai trò',
          resource: 'role',
          action: 'update',
          scope: 'All',
          locked: true,
          lockReasonCode: 'ROLE_UPDATE_ADMIN_LOCKED',
          allowedScopes: ['Own', 'Dept', 'Branch', 'All'],
        },
      ],
    },
  ],
};

describe('RolePermissionMatrixComponent', () => {
  let http: HttpTestingController;
  const rolesUrl = `${environment.apiUrl}/roles`;
  const matrixUrl = `${rolesUrl}/r1/permission-matrix`;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [RolePermissionMatrixComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function setup() {
    TestBed.inject(I18nService).setLanguage('vi');
    const fixture = TestBed.createComponent(RolePermissionMatrixComponent);
    fixture.detectChanges();
    http.expectOne(rolesUrl).flush({
      success: true,
      status: 200,
      data: [{ id: 'r1', code: 'SYSTEM_ADMIN', name: 'Quản trị hệ thống', isSystem: true }],
    });
    http.expectOne(matrixUrl).flush({ success: true, status: 200, data: matrix });
    fixture.detectChanges();
    return fixture;
  }

  function flushSidebarRequests() {
    http.match(() => true).forEach((req) => req.flush({ success: true, status: 200, data: [] }));
  }

  it('renders editable and locked permission rows and switches VI/EN labels', () => {
    const fixture = setup();
    flushSidebarRequests();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelectorAll('select.scope-cell').length).toBe(1);
    expect(el.querySelectorAll('.scope-cell.is-locked').length).toBe(1);
    expect(el.textContent).toContain('Giao chỉ tiêu');
    expect(el.textContent).toContain('KPI & Chỉ tiêu');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(el.textContent).toContain('Manage targets');
    expect(el.textContent).toContain('KPIs & Targets');
  });

  it('tracks edits and saves only changed permissions with version', () => {
    const fixture = setup();
    flushSidebarRequests();
    const component = fixture.componentInstance as unknown as {
      setScope: (item: RolePermissionItem, v: string) => void;
      dirtyCount: () => number;
      save: () => void;
    };
    const item = matrix.modules[0].permissions[0];
    component.setScope(item, 'Branch');
    expect(component.dirtyCount()).toBe(1);
    component.setScope(item, 'Dept');
    expect(component.dirtyCount()).toBe(0);

    component.setScope(item, '');
    component.save();
    const req = http.expectOne((r) => r.method === 'PUT' && r.url === matrixUrl);
    expect(req.request.body).toEqual({
      version: 3,
      changes: [{ permissionId: 'p1', scope: null }],
    });
    req.flush({ success: true, status: 200, data: { ...matrix, version: 4 } });
    expect(component.dirtyCount()).toBe(0);
  });

  it('shows conflict error when save returns 409', () => {
    const fixture = setup();
    flushSidebarRequests();
    const component = fixture.componentInstance as unknown as {
      setScope: (item: RolePermissionItem, v: string) => void;
      save: () => void;
    };
    component.setScope(matrix.modules[0].permissions[0], 'All');
    component.save();
    const req = http.expectOne((r) => r.method === 'PUT' && r.url === matrixUrl);
    req.flush(
      { success: false, status: 409, errorCode: 'VERSION_CONFLICT' },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent).toContain('người khác thay đổi');
  });

  it('filters permissions when clicking scope chips and clears on second click', () => {
    const fixture = setup();
    flushSidebarRequests();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelectorAll('tbody tr:not(.group-row)').length).toBe(2);

    const deptChip = el.querySelector<HTMLButtonElement>('.scope-legend .scope-Dept')!;
    deptChip.click();
    fixture.detectChanges();
    expect(deptChip.getAttribute('aria-pressed')).toBe('true');
    expect(el.querySelectorAll('tbody tr:not(.group-row)').length).toBe(1);
    expect(el.textContent).toContain('Giao chỉ tiêu');
    expect(el.textContent).not.toContain('ROLE_UPDATE');

    const lockedChip = el.querySelector<HTMLButtonElement>('.scope-legend .is-locked')!;
    lockedChip.click();
    fixture.detectChanges();
    expect(el.querySelectorAll('tbody tr:not(.group-row)').length).toBe(1);
    expect(el.textContent).toContain('ROLE_UPDATE');

    lockedChip.click();
    fixture.detectChanges();
    expect(lockedChip.getAttribute('aria-pressed')).toBe('false');
    expect(el.querySelectorAll('tbody tr:not(.group-row)').length).toBe(2);
  });

  it('collapses and expands a module in place without moving its header', () => {
    const fixture = setup();
    flushSidebarRequests();
    const el: HTMLElement = fixture.nativeElement;
    const toggle = el.querySelector<HTMLButtonElement>('.group-row .group-toggle')!;

    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(el.querySelectorAll('tbody tr:not(.group-row)').length).toBe(2);

    toggle.click();
    fixture.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(el.querySelectorAll('.group-row').length).toBe(1);
    expect(el.querySelectorAll('tbody tr:not(.group-row)').length).toBe(0);

    toggle.click();
    fixture.detectChanges();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(el.querySelectorAll('tbody tr:not(.group-row)').length).toBe(2);
  });

  it('shows linked sidebar menus on permission rows and navigates to /sidebar-settings for selected role', () => {
    const router = TestBed.inject(Router);
    const navSpy = spyOn(router, 'navigate').and.resolveTo(true);
    const fixture = setup();
    flushSidebarRequests();
    const el: HTMLElement = fixture.nativeElement;

    // ROLE_UPDATE links to rolesPermissions and permissionSetup menus
    const menuTags = Array.from(el.querySelectorAll<HTMLButtonElement>('.menu-tag'));
    const rolesMenuBtn = menuTags.find((node) =>
      node.textContent?.includes('Vai trò & Phân quyền'),
    );
    expect(rolesMenuBtn).toBeDefined();
    rolesMenuBtn!.click();
    expect(navSpy).toHaveBeenCalledWith(['/sidebar-settings'], {
      state: { role: 'admin', highlightItem: 'rolesPermissions' },
    });

    const navBtn = el.querySelector<HTMLButtonElement>('.nav-link-btn')!;
    navBtn.click();
    expect(navSpy).toHaveBeenCalledWith(['/sidebar-settings'], { state: { role: 'admin' } });
  });

  it('keeps permission row cells matching in background and preserves scope select border color', () => {
    const fixture = setup();
    flushSidebarRequests();
    const el: HTMLElement = fixture.nativeElement;
    const row = el.querySelector<HTMLTableRowElement>('tbody tr:not(.group-row)')!;
    const permCell = row.querySelector<HTMLTableCellElement>('th[scope="row"]')!;
    const scopeCell = row.querySelector<HTMLTableCellElement>('td.col-scope')!;
    const select = row.querySelector<HTMLSelectElement>('select.scope-cell.scope-Dept')!;

    expect(getComputedStyle(permCell).backgroundColor).toBe(
      getComputedStyle(scopeCell).backgroundColor,
    );
    expect(getComputedStyle(select).borderColor).toBe('rgb(191, 219, 254)');

    // Disable global row/cell background transitions so getComputedStyle reads the target color immediately.
    row.style.transition = 'none';
    permCell.style.transition = 'none';
    scopeCell.style.transition = 'none';

    const component = fixture.componentInstance as unknown as {
      setScope: (item: RolePermissionItem, v: string) => void;
    };
    component.setScope(matrix.modules[0].permissions[0], 'Branch');
    fixture.detectChanges();

    expect(row.classList.contains('is-dirty')).toBe(true);
    expect(getComputedStyle(permCell).backgroundColor).toBe('rgb(254, 252, 232)');
    expect(getComputedStyle(scopeCell).backgroundColor).toBe('rgb(254, 252, 232)');
  });

  it('renders Option 1 scope labels, data scope header, and localized tooltips in VI and EN', () => {
    const fixture = setup();
    flushSidebarRequests();
    const el: HTMLElement = fixture.nativeElement;

    expect(el.querySelector('thead .col-scope')?.textContent?.trim()).toBe('Phạm vi dữ liệu');
    expect(el.querySelector('.scope-legend')?.textContent).toContain('Phạm vi dữ liệu:');
    expect(el.querySelector('.scope-legend .scope-Own')?.textContent?.trim()).toBe('Của bản thân');
    expect(el.querySelector('.scope-legend .scope-Dept')?.textContent?.trim()).toBe('Trong phòng');
    expect(el.querySelector('.scope-legend .scope-Branch')?.textContent?.trim()).toBe(
      'Trong chi nhánh',
    );
    expect(el.querySelector('.scope-legend .scope-All')?.textContent?.trim()).toBe('Toàn hệ thống');
    expect(el.querySelector('.scope-legend .scope-Own')?.getAttribute('title')).toBe(
      'Chỉ dữ liệu do tài khoản tự tạo hoặc được giao',
    );
    expect(el.querySelector('select.scope-cell')?.getAttribute('title')).toBe(
      'Dữ liệu thuộc phòng ban của tài khoản',
    );

    const optionsVi = Array.from(
      el.querySelectorAll<HTMLOptionElement>('select.scope-cell option'),
    ).map((o) => o.textContent?.trim());
    expect(optionsVi).toEqual([
      'Không cấp',
      'Của bản thân',
      'Trong phòng',
      'Trong chi nhánh',
      'Toàn hệ thống',
    ]);

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(el.querySelector('thead .col-scope')?.textContent?.trim()).toBe('Data scope');
    expect(el.querySelector('.scope-legend')?.textContent).toContain('Data scope:');
    expect(el.querySelector('.scope-legend .scope-Own')?.textContent?.trim()).toBe('Own only');
    expect(el.querySelector('.scope-legend .scope-Dept')?.textContent?.trim()).toBe(
      'Own department',
    );
    expect(el.querySelector('.scope-legend .scope-Branch')?.textContent?.trim()).toBe('Own branch');
    expect(el.querySelector('.scope-legend .scope-All')?.textContent?.trim()).toBe('System-wide');
    expect(el.querySelector('.scope-legend .scope-Own')?.getAttribute('title')).toBe(
      'Only records created by or assigned to the user',
    );
    expect(el.querySelector('select.scope-cell')?.getAttribute('title')).toBe(
      "Records within the user's department",
    );
  });
});
