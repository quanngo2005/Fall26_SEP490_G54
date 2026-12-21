import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { CdkDropList } from '@angular/cdk/drag-drop';
import { provideRouter, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { HttpErrorResponse } from '@angular/common/http';
import { AuthService } from '../../core/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { RolePermissionService } from '../../core/role-permission.service';
import {
  SidebarConfiguration,
  SidebarConfigurationService,
} from '../../core/sidebar-configuration.service';
import { NavigationService } from '../../shared/layout/navigation.service';
import { SidebarSettingsComponent } from './sidebar-settings.component';

describe('SidebarSettingsComponent', () => {
  const configs: SidebarConfiguration[] = [
    { role: 'employee', itemIds: ['overview', 'myProfile'], version: 1 },
    { role: 'admin', itemIds: ['overview', 'systemConfiguration'], version: 0 },
  ];
  let save: jasmine.Spy;
  beforeEach(() => {
    localStorage.clear();
    save = jasmine
      .createSpy('save')
      .and.callFake((config: SidebarConfiguration) =>
        of({ ...config, version: config.version + 1 }),
      );
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            currentUser: signal({
              id: 'admin',
              fullName: 'Admin',
              roles: ['SYSTEM_ADMIN'],
              permissions: [],
            }),
          },
        },
        {
          provide: SidebarConfigurationService,
          useValue: { all: () => of(configs), current: () => of([configs[1]]), save },
        },
        {
          provide: RolePermissionService,
          useValue: {
            roles: () =>
              of([
                { id: 'role-emp', code: 'EMPLOYEE', name: 'Nhân viên', isSystem: true },
                {
                  id: 'role-admin',
                  code: 'SYSTEM_ADMIN',
                  name: 'Quản trị hệ thống',
                  isSystem: true,
                },
              ]),
            matrix: (roleId: string) =>
              of({
                roleId,
                roleCode: roleId === 'role-admin' ? 'SYSTEM_ADMIN' : 'EMPLOYEE',
                roleName: roleId === 'role-admin' ? 'Quản trị hệ thống' : 'Nhân viên',
                version: 1,
                modules: [
                  {
                    module: 'work',
                    permissions: [
                      {
                        permissionId: 'p-work',
                        code: 'WORK_READ',
                        name: 'Xem công việc',
                        resource: 'work',
                        action: 'read',
                        scope: 'Own',
                        locked: false,
                        allowedScopes: ['Own', 'Dept', 'Branch', 'All'],
                      },
                    ],
                  },
                ],
              }),
          },
        },
      ],
    });
  });
  afterEach(() => localStorage.clear());
  it('edits and saves a role without replacing the admin sidebar with the preview', () => {
    const fixture = TestBed.createComponent(SidebarSettingsComponent);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    component.toggle('organization');
    component.toggle('departments');
    component.move('myProfile', -1);
    expect(
      component
        .preview()
        .find((item) => item.id === 'organization')
        ?.children?.map((item) => item.id),
    ).toEqual(['departments']);
    expect(TestBed.inject(NavigationService).roles()).toEqual(['admin']);
    component.save();
    expect(save).toHaveBeenCalledWith({
      role: 'employee',
      itemIds: ['myProfile', 'overview', 'organization', 'departments'],
      version: 1,
      routes: {},
    });
    expect(component.saved()).toBeTrue();
    expect(component.dirty()).toBeFalse();
    fixture.destroy();
  });
  it('preserves the draft after conflict and translates the rendered error live', () => {
    save.and.returnValue(throwError(() => new HttpErrorResponse({ status: 409 })));
    const fixture = TestBed.createComponent(SidebarSettingsComponent);
    const component = fixture.componentInstance;
    component.toggle('notifications');
    component.save();
    fixture.detectChanges();
    expect(component.dirty()).toBeTrue();
    expect(component.saved()).toBeFalse();
    expect(fixture.nativeElement.textContent).toContain('Cấu hình đã được thay đổi');
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Someone else changed this configuration');
    expect(fixture.nativeElement.textContent).toContain('Role sidebar management');
    fixture.destroy();
  });
  it('reorders through drop and keyboard, saves route overrides and resets them on cancel', () => {
    const fixture = TestBed.createComponent(SidebarSettingsComponent);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    fixture.debugElement
      .query(By.directive(CdkDropList))
      .triggerEventHandler('cdkDropListDropped', { previousIndex: 1, currentIndex: 0 });
    fixture.detectChanges();
    expect(component.draft()).toEqual(['myProfile', 'overview']);
    const handle: HTMLButtonElement = fixture.nativeElement.querySelector('.drag-handle');
    handle.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
    fixture.detectChanges();
    expect(component.draft()).toEqual(['overview', 'myProfile']);
    const route: HTMLSelectElement = fixture.nativeElement.querySelector('#route-myProfile');
    route.value = '/kpi-definitions';
    route.dispatchEvent(new Event('change'));
    expect(component.preview()[1].route).toBe('/kpi-definitions');
    component.save();
    expect(save).toHaveBeenCalledWith({
      role: 'employee',
      itemIds: ['overview', 'myProfile'],
      version: 1,
      routes: { myProfile: '/kpi-definitions' },
    });
    route.value = '';
    route.dispatchEvent(new Event('change'));
    expect(component.preview()[1].route).toBe('');
    component.cancel();
    expect(component.routeFor('myProfile')).toBe('/kpi-definitions');
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(handle.getAttribute('aria-label')).toBe('Drag to reorder menu item');
    expect(route.getAttribute('aria-label')).toBe('Application URL');
    const offered = Array.from<HTMLOptionElement>(route.querySelectorAll('option')).map(
      (option) => option.value,
    );
    expect(offered).toEqual([
      '',
      ...TestBed.inject(NavigationService).routeOptions.filter(
        (route) => !TestBed.inject(NavigationService).adminOnlyRoutes.includes(route),
      ),
    ]);
    route.value = '';
    route.dispatchEvent(new Event('change'));
    expect(component.routeFor('myProfile')).toBe('');
    fixture.destroy();
  });

  it('removes an item with its delete button and keeps required items undeletable', () => {
    const fixture = TestBed.createComponent(SidebarSettingsComponent);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    const buttons = () =>
      fixture.debugElement
        .queryAll(By.css('.order-list .remove-item:not(:disabled)'))
        .map((b) => b.nativeElement);
    expect(component.draft()).toEqual(['overview', 'myProfile']);
    expect(buttons().length).toBe(1);
    buttons()[0].click();
    fixture.detectChanges();
    expect(component.draft()).toEqual(['overview']);
    expect(buttons().length).toBe(0);
    fixture.destroy();
  });

  it('lists unsaved changes and saves only after the confirm dialog', () => {
    const fixture = TestBed.createComponent(SidebarSettingsComponent);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    component.toggle('notifications');
    component.move('myProfile', -1);
    expect(component.changes().map((change) => change.kind)).toEqual(['added', 'moved', 'moved']);
    component.requestSave();
    fixture.detectChanges();
    expect(save).not.toHaveBeenCalled();
    const dialog: HTMLElement = fixture.nativeElement.querySelector('[role="dialog"]');
    expect(dialog.textContent).toContain('Xác nhận lưu thanh điều hướng');
    expect(dialog.querySelectorAll('.diff-table tbody tr').length).toBe(3);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();
    component.requestSave();
    fixture.detectChanges();
    fixture.nativeElement.querySelector('[role="dialog"] .primary').click();
    fixture.detectChanges();
    expect(save).toHaveBeenCalledTimes(1);
    expect(component.confirming()).toBeFalse();
    fixture.destroy();
  });

  it('flags menu items missing required permissions and links to /role-permissions with role & keyword', () => {
    const router = TestBed.inject(Router);
    const navSpy = spyOn(router, 'navigate').and.resolveTo(true);
    const fixture = TestBed.createComponent(SidebarSettingsComponent);
    fixture.detectChanges();
    const component = fixture.componentInstance;

    // EMPLOYEE has WORK_READ but not RISK_EVENT_READ
    expect(component.missingPermissionCodes('myWork')).toEqual([]);
    expect(component.missingPermissionCodes('riskEvents')).toEqual(['RISK_EVENT_READ']);

    component.openPermissions('RISK_EVENT_READ');
    expect(navSpy).toHaveBeenCalledWith(['/role-permissions'], {
      state: { roleId: 'role-emp', keyword: 'RISK_EVENT_READ' },
    });
    fixture.destroy();
  });

  it('uses the shared light admin configuration theme tokens', () => {
    const fixture = TestBed.createComponent(SidebarSettingsComponent);
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;

    const layout = el.querySelector<HTMLElement>('.workspace-layout')!;
    const heading = el.querySelector<HTMLElement>('h1')!;
    const primaryBtn = el.querySelector<HTMLElement>('.btn.primary')!;
    const card = el.querySelector<HTMLElement>('.card')!;

    expect(getComputedStyle(layout).backgroundColor).toBe('rgb(248, 250, 252)');
    expect(getComputedStyle(heading).color).toBe('rgb(0, 43, 73)');
    expect(getComputedStyle(primaryBtn).backgroundColor).toBe('rgb(0, 43, 73)');
    expect(getComputedStyle(card).borderColor).toBe('rgb(226, 232, 240)');
    fixture.destroy();
  });
});
