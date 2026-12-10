import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter, RouterLink } from '@angular/router';
import { By } from '@angular/platform-browser';
import { of, throwError } from 'rxjs';
import { AuthenticatedUser } from '../../core/auth.models';
import { AuthService } from '../../core/auth.service';
import { DepartmentService } from '../../core/department.service';
import { EmployeeDetail } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { ProfileService } from '../../core/profile.service';
import { FakeRouteState, provideRouteState } from '../../core/route-state.testing';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { EmployeeDetailComponent } from './employee-detail.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const employee: EmployeeDetail = {
  id: '5eed0000-0000-0000-0007-000000000004',
  employeeCode: 'NV004',
  fullName: 'Lê Minh Châu',
  email: 'chau@example.test',
  phone: null,
  departmentId: '5eed0000-0000-0000-0001-000000000004',
  departmentCode: 'CN-HN-KD1',
  departmentName: 'Nhóm Kinh doanh 1',
  jobPositionId: '5eed0000-0000-0000-0006-000000000001',
  jobPositionCode: 'CV-KD',
  jobPositionTitle: 'Chuyên viên Kinh doanh',
  managerId: null,
  managerCode: null,
  managerName: null,
  status: 'ACTIVE',
  directReportsCount: 0,
  lastSyncAt: '2026-10-01T00:00:00+00:00',
  updatedAt: '2026-10-01T00:00:00+00:00',
};
const withManager: EmployeeDetail = {
  ...employee,
  phone: '0901000004',
  managerId: '5eed0000-0000-0000-0007-000000000002',
  managerCode: 'NV002',
  managerName: 'Trần Thị Bình',
};
const emptyPage = { items: [], totalCount: 0, page: 1, pageSize: 20 };
const guid = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;

describe('EmployeeDetailComponent', () => {
  const employees = {
    detail: jasmine.createSpy('detail'),
    byCode: jasmine.createSpy('byCode'),
    me: jasmine.createSpy('me'),
    list: jasmine.createSpy('list'),
  };
  const departments = { members: jasmine.createSpy('members') };
  const profiles = { updatePhone: jasmine.createSpy('updatePhone') };
  const auth = {
    currentUser: signal<AuthenticatedUser | null>(null),
    changePassword: jasmine.createSpy('changePassword'),
  };
  /** Route data of the matched route: `self` is set only on `/employee-detail/me`. */
  let routeData: { self?: boolean };
  let routeState: FakeRouteState;
  const openOwnRecord = () => (routeData.self = true);
  const openEmployee = (employeeCode: string) => routeState.set({ employeeCode });

  beforeEach(async () => {
    for (const spy of [
      ...Object.values(employees),
      departments.members,
      profiles.updatePhone,
      auth.changePassword,
    ]) {
      spy.calls.reset();
    }
    employees.list.and.returnValue(of(emptyPage));
    employees.byCode.and.returnValue(of(employee));
    employees.me.and.returnValue(of(employee));
    employees.detail.and.returnValue(of(employee));
    departments.members.and.returnValue(of(emptyPage));
    auth.currentUser.set({
      id: 'account-9',
      email: 'someone.else@example.test',
      fullName: 'Someone Else',
      roles: ['EMPLOYEE'],
      permissions: [],
    });
    routeData = {};
    const state = provideRouteState();
    routeState = state.fake;
    await TestBed.configureTestingModule({
      imports: [EmployeeDetailComponent],
      providers: [
        provideRouter([]),
        { provide: EmployeeService, useValue: employees },
        { provide: DepartmentService, useValue: departments },
        { provide: ProfileService, useValue: profiles },
        { provide: AuthService, useValue: auth },
        { provide: ActivatedRoute, useValue: { snapshot: { data: routeData } } },
        ...state.providers,
      ],
    })
      .overrideComponent(EmployeeDetailComponent, {
        remove: { imports: [HeaderComponent, SidebarComponent] },
        add: { imports: [HeaderStub, SidebarStub] },
      })
      .compileComponents();
    TestBed.inject(I18nService).setLanguage('vi');
  });

  async function render(): Promise<ComponentFixture<EmployeeDetailComponent>> {
    const fixture = TestBed.createComponent(EmployeeDetailComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  const actions = (root: HTMLElement) => root.querySelector('.hero-actions');

  it('shows a real empty picker without sample employees and switches language live', async () => {
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    expect(employees.byCode).not.toHaveBeenCalled();
    expect(employees.me).not.toHaveBeenCalled();
    expect(root.textContent).toContain('Không tìm thấy cán bộ');
    expect(root.textContent).not.toContain('Nguyễn Văn An');
    expect(root.querySelector('input[type="search"]')?.getAttribute('aria-label')).toBe(
      'Tìm theo tên, mã cán bộ hoặc email...',
    );
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(root.textContent).toContain('No employees found');
    expect(root.querySelector('input[type="search"]')?.getAttribute('aria-label')).toBe(
      'Search by name, employee code or email...',
    );
  });

  // ---- record from the navigation state --------------------------------------------------------------------------

  it('loads the employee by the code in the navigation state and renders N/A for missing data', async () => {
    openEmployee('NV004');
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    expect(employees.byCode).toHaveBeenCalledWith('NV004');
    expect(employees.detail).not.toHaveBeenCalled();
    expect(departments.members).toHaveBeenCalledWith(employee.departmentId, {
      keyword: 'NV004',
      pageSize: 10,
    });
    expect(root.textContent).toContain('Lê Minh Châu');
    expect(root.textContent).toContain('N/A');
    expect(root.textContent).not.toContain('(024)');
  });

  it('loads the signed-in user\'s own record for the "me" key', async () => {
    openOwnRecord();
    await render();

    expect(employees.me).toHaveBeenCalledTimes(1);
    expect(employees.byCode).not.toHaveBeenCalled();
  });

  it('shows roster figures when present', async () => {
    openEmployee('NV004');
    departments.members.and.returnValue(
      of({
        items: [
          {
            id: employee.id,
            employeeCode: 'NV004',
            fullName: employee.fullName,
            departmentId: employee.departmentId,
            departmentName: employee.departmentName,
            jobPositionId: employee.jobPositionId,
            jobPositionTitle: employee.jobPositionTitle,
            status: 'ACTIVE',
            openWorkCount: 7,
            performanceScore: 88.5,
          },
        ],
        totalCount: 1,
        page: 1,
        pageSize: 10,
      }),
    );
    const fixture = await render();
    expect(fixture.nativeElement.textContent).toContain('88,5');
    expect(fixture.nativeElement.textContent).toContain('7');
  });

  it('still renders the profile when the department roster is forbidden', async () => {
    openEmployee('NV004');
    departments.members.and.returnValue(throwError(() => new Error('403')));
    const fixture = await render();
    expect(fixture.nativeElement.textContent).toContain('Lê Minh Châu');
    expect(fixture.nativeElement.querySelector('[role="alert"]')).toBeNull();
  });

  it('shows an error with retry and never substitutes sample data', async () => {
    openEmployee('NV004');
    employees.byCode.and.returnValue(throwError(() => new Error('500')));
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('[role="alert"]')?.textContent).toContain('Không thể tải');
    expect(root.textContent).not.toContain('Nguyễn Văn An');
    employees.byCode.and.returnValue(of(employee));
    root.querySelector<HTMLButtonElement>('[role="alert"] button')?.click();
    fixture.detectChanges();
    expect(root.querySelector('[role="alert"]')).toBeNull();
    expect(root.textContent).toContain('Lê Minh Châu');
  });

  // ---- no id in any link ------------------------------------------------------------------------

  /** Each employee link points at `/employee-detail/profile` and carries the code in its navigation state. */
  const employeeLinks = (fixture: ComponentFixture<EmployeeDetailComponent>, selector = 'a') =>
    fixture.debugElement
      .queryAll(By.css(selector))
      .filter((el) => el.nativeElement.getAttribute('href') === '/employee-detail/profile')
      .map((el) => el.injector.get(RouterLink).state);

  it('links to the manager and the department without any id in the URL', async () => {
    auth.currentUser.set({
      ...auth.currentUser()!,
      roles: ['BRANCH_MANAGER'],
      permissions: ['ORGANIZATION_READ'],
    });
    openEmployee('NV004');
    employees.byCode.and.returnValue(of(withManager));
    const fixture = await render();
    const hrefs = Array.from(fixture.nativeElement.querySelectorAll('a[href]')).map((a) =>
      decodeURIComponent((a as HTMLAnchorElement).getAttribute('href') ?? ''),
    );

    expect(employeeLinks(fixture)).toContain({ employeeCode: 'NV002' });
    expect(hrefs).toContain('/departments?department=CN-HN-KD1');
    expect(hrefs.filter((href) => href.includes('NV002'))).toEqual([]);
    expect(hrefs.filter((href) => guid.test(href))).toEqual([]);
  });

  it('renders the manager and department as static badges when the signed-in user lacks scope to open them', async () => {
    openOwnRecord();
    employees.me.and.returnValue(of(withManager));
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;

    expect(employeeLinks(fixture)).toEqual([]);
    expect(root.querySelector('span.manager-pill.is-static')?.textContent).toContain(
      'Trần Thị Bình',
    );
    expect(root.querySelector('a[href*="/departments"]')).toBeNull();
  });

  it('links each picker row by employee code in the navigation state, never in the URL', async () => {
    employees.list.and.returnValue(
      of({
        items: [employee, { ...withManager, id: 'another-id', employeeCode: 'NV005' }],
        totalCount: 2,
        page: 1,
        pageSize: 20,
      }),
    );
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    const hrefs = Array.from(root.querySelectorAll('td a[href]')).map((a) =>
      a.getAttribute('href'),
    );

    expect(hrefs).toEqual(['/employee-detail/profile', '/employee-detail/profile']);
    expect(employeeLinks(fixture, 'td a')).toEqual([
      { employeeCode: 'NV004' },
      { employeeCode: 'NV005' },
    ]);
    expect(hrefs.filter((href) => guid.test(href ?? ''))).toEqual([]);
  });

  // ---- own record: change phone / password ------------------------------------------------------

  it('enables the change buttons on /employee-detail/me', async () => {
    openOwnRecord();
    const fixture = await render();

    const labels = Array.from(actions(fixture.nativeElement)!.querySelectorAll('button')).map((b) =>
      b.textContent?.trim(),
    );
    expect(labels).toEqual(['Đổi số điện thoại', 'Đổi mật khẩu']);
  });

  it('recognises the own record when opened by code (same email as the signed-in user)', async () => {
    auth.currentUser.set({ ...auth.currentUser()!, email: 'CHAU@example.test' });
    openEmployee('NV004');
    const fixture = await render();

    expect(actions(fixture.nativeElement)).not.toBeNull();
  });

  it("shows no change buttons on someone else's record", async () => {
    openEmployee('NV004');
    const fixture = await render();

    expect(actions(fixture.nativeElement)).toBeNull();
    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();
  });

  it('shows no change buttons in the picker or while signed out', async () => {
    auth.currentUser.set(null);
    openEmployee('NV004');
    const fixture = await render();

    expect(actions(fixture.nativeElement)).toBeNull();
  });

  it('opens the phone popup prefilled with the stored number', async () => {
    openOwnRecord();
    employees.me.and.returnValue(of(withManager));
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;

    root.querySelector<HTMLButtonElement>('.hero-actions button')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(root.querySelector('[role="dialog"]')!.getAttribute('aria-labelledby')).toBe(
      'phone-title',
    );
    expect(root.querySelector<HTMLInputElement>('#profile-phone')!.value).toBe('0901000004');
  });

  it('closes the popup on Cancel without reloading', async () => {
    openOwnRecord();
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    root.querySelector<HTMLButtonElement>('.hero-actions button')!.click();
    fixture.detectChanges();

    Array.from(root.querySelectorAll<HTMLButtonElement>('.modal-footer button'))
      .find((b) => b.textContent?.includes('Hủy'))!
      .click();
    fixture.detectChanges();

    expect(root.querySelector('[role="dialog"]')).toBeNull();
    expect(employees.me).toHaveBeenCalledTimes(1);
  });

  it('reloads the record and confirms after the phone number was changed', async () => {
    openOwnRecord();
    employees.me.and.returnValue(of(withManager));
    profiles.updatePhone.and.returnValue(of({ phone: '0987654321' }));
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    root.querySelector<HTMLButtonElement>('.hero-actions button')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const input = root.querySelector<HTMLInputElement>('#profile-phone')!;
    input.value = '0987654321';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.modal-footer button[type="submit"]')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(profiles.updatePhone).toHaveBeenCalledOnceWith('0987654321');
    expect(root.querySelector('[role="dialog"]')).toBeNull();
    expect(employees.me).toHaveBeenCalledTimes(2);
    expect(root.querySelector('.page-notice')!.textContent).toContain('Đã cập nhật số điện thoại');
  });

  it('confirms after the password was changed and clears the confirmation when another popup opens', async () => {
    openOwnRecord();
    auth.changePassword.and.returnValue(of({} as never));
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    const settle = async () => {
      fixture.detectChanges();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    const type = async (selector: string, value: string) => {
      const input = root.querySelector<HTMLInputElement>(selector)!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    };

    Array.from(root.querySelectorAll<HTMLButtonElement>('.hero-actions button'))
      .find((b) => b.textContent?.includes('Đổi mật khẩu'))!
      .click();
    await settle();
    await type('#current-password', 'Current-Password-1');
    await type('#new-password', 'Brand-New-Password-2');
    await type('#confirm-password', 'Brand-New-Password-2');
    root.querySelector<HTMLButtonElement>('.modal-footer button[type="submit"]')!.click();
    await settle();

    expect(root.querySelector('[role="dialog"]')).toBeNull();
    expect(root.querySelector('.page-notice')!.textContent).toContain('Đã đổi mật khẩu');
    expect(employees.me).toHaveBeenCalledTimes(1);

    root.querySelector<HTMLButtonElement>('.hero-actions button')!.click();
    await settle();
    expect(root.querySelector('.page-notice')).toBeNull();
  });

  it('forgets the popup and confirmation when the user moves to another record', async () => {
    auth.currentUser.set({ ...auth.currentUser()!, email: employee.email });
    openEmployee('NV004');
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    root.querySelector<HTMLButtonElement>('.hero-actions button')!.click();
    fixture.detectChanges();
    expect(root.querySelector('[role="dialog"]')).not.toBeNull();

    employees.byCode.and.returnValue(of({ ...withManager, email: 'manager@example.test' }));
    openEmployee('NV002');
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(root.querySelector('[role="dialog"]')).toBeNull();
    expect(actions(root)).toBeNull();
  });

  it('dismisses the confirmation notice and applies semantic status and score tones', async () => {
    openOwnRecord();
    employees.me.and.returnValue(of({ ...withManager, status: 'ON_LEAVE' }));
    departments.members.and.returnValue(
      of({
        items: [
          {
            id: employee.id,
            employeeCode: 'NV004',
            fullName: employee.fullName,
            departmentId: employee.departmentId,
            departmentName: employee.departmentName,
            jobPositionId: employee.jobPositionId,
            jobPositionTitle: employee.jobPositionTitle,
            status: 'ON_LEAVE',
            openWorkCount: 3,
            performanceScore: 86,
          },
        ],
        totalCount: 1,
        page: 1,
        pageSize: 10,
      }),
    );
    profiles.updatePhone.and.returnValue(of({ phone: '0987654321' }));

    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;
    expect(root.querySelector('app-status-badge .tone-warning')).not.toBeNull();
    expect(root.querySelector('.metric-value.tone-good')).not.toBeNull();

    root.querySelector<HTMLButtonElement>('.hero-actions button')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    const input = root.querySelector<HTMLInputElement>('#profile-phone')!;
    input.value = '0987654321';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.modal-footer button[type="submit"]')!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(root.querySelector('.page-notice')).not.toBeNull();
    root.querySelector<HTMLButtonElement>('.notice-dismiss')!.click();
    fixture.detectChanges();
    expect(root.querySelector('.page-notice')).toBeNull();
  });

  it('shows system role chips, inline add-phone trigger, and copy feedback on /employee-detail/me', async () => {
    auth.currentUser.set({
      ...auth.currentUser()!,
      roles: ['VERIFIER'],
    });
    openOwnRecord();
    employees.me.and.returnValue(of({ ...employee, username: 'verifier.hn', phone: null }));
    const fixture = await render();
    const root: HTMLElement = fixture.nativeElement;

    expect(root.querySelector('.breadcrumb-current')?.textContent?.trim()).toBe('Hồ sơ của tôi');
    expect(root.querySelector('.role-chip')?.textContent?.trim()).toBe('Kiểm soát chất lượng');
    expect(root.textContent).toContain('verifier.hn');

    const copyBtn = root.querySelector<HTMLButtonElement>('.copy-btn')!;
    copyBtn.click();
    fixture.detectChanges();
    expect(root.querySelector('.copied-tag')?.textContent?.trim()).toBe('Đã sao chép');

    root.querySelector<HTMLButtonElement>('.inline-action-link')!.click();
    fixture.detectChanges();
    expect(root.querySelector('[role="dialog"]')?.getAttribute('aria-labelledby')).toBe(
      'phone-title',
    );
  });
});
