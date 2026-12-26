import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '../../core/auth.service';
import { AuthenticatedUser } from '../../core/auth.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { environment } from '../../../environments/environment';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { AdminDashboardComponent } from './admin-dashboard/admin-dashboard.component';
import { HomePageComponent } from './home-page.component';
import { QaDashboardComponent } from './qa-dashboard/qa-dashboard.component';
import { UnitDashboardComponent } from './unit-dashboard/unit-dashboard.component';

@Component({ selector: 'app-header', template: '' })
class StubHeaderComponent {}

@Component({ selector: 'app-sidebar', template: '' })
class StubSidebarComponent {}

@Component({ selector: 'app-admin-dashboard', template: '' })
class StubAdminDashboardComponent {}

@Component({ selector: 'app-qa-dashboard', template: '' })
class StubQaDashboardComponent {}

@Component({ selector: 'app-unit-dashboard', template: '' })
class StubUnitDashboardComponent {}

describe('HomePageComponent', () => {
  const user = signal<AuthenticatedUser | null>(null);
  let fixture: ComponentFixture<HomePageComponent>;

  beforeEach(() => {
    user.set(null);
    TestBed.configureTestingModule({
      imports: [HomePageComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { currentUser: user.asReadonly() } },
      ],
    });
    TestBed.overrideComponent(HomePageComponent, {
      remove: {
        imports: [
          HeaderComponent,
          SidebarComponent,
          AdminDashboardComponent,
          QaDashboardComponent,
          UnitDashboardComponent,
        ],
      },
      add: {
        imports: [
          StubHeaderComponent,
          StubSidebarComponent,
          StubAdminDashboardComponent,
          StubQaDashboardComponent,
          StubUnitDashboardComponent,
        ],
      },
    });
    fixture = TestBed.createComponent(HomePageComponent);
  });

  function heading(): string {
    return (fixture.nativeElement as HTMLElement).querySelector('h1')?.textContent ?? '';
  }

  it('greets the signed-in user by full name', () => {
    user.set({
      id: 'id',
      email: 'user@example.test',
      fullName: 'Nguyen Van A',
      roles: [],
      permissions: [],
    });
    fixture.detectChanges();
    expect(heading()).toContain('Nguyen Van A');
  });

  it('falls back to the localized placeholder name when no user is signed in', () => {
    fixture.detectChanges();
    const fallback = TestBed.inject(I18nService).localization.home.fallbackName;
    expect(heading()).toContain(fallback);
  });

  function signIn(permissions: string[], roles: string[] = []): void {
    user.set({ id: 'id', email: 'qa@example.test', fullName: 'QA', roles, permissions });
    fixture.detectChanges();
  }

  const adminDashboard = () =>
    (fixture.nativeElement as HTMLElement).querySelector('app-admin-dashboard');
  const dashboard = () => (fixture.nativeElement as HTMLElement).querySelector('app-qa-dashboard');

  it('shows the admin dashboard for SYSTEM_ADMIN even when quality_flag:read is present', () => {
    signIn(['quality_flag:read', 'role:update'], ['SYSTEM_ADMIN']);
    expect(adminDashboard()).not.toBeNull();
    expect(dashboard()).toBeNull();
    expect(heading()).toBe('');
  });

  for (const role of ['DEPT_MANAGER', 'BRANCH_MANAGER']) {
    it(`shows the unit dashboard for ${role}`, () => {
      signIn(['dashboard:read'], [role]);
      const host = fixture.nativeElement as HTMLElement;
      expect(host.querySelector('app-unit-dashboard')).not.toBeNull();
      expect(heading()).toBe('');
    });
  }

  it('shows the QA dashboard instead of the welcome card with quality_flag:read', () => {
    signIn(['quality_flag:read'], ['VERIFIER']);
    expect(adminDashboard()).toBeNull();
    expect(dashboard()).not.toBeNull();
    expect(heading()).toBe('');
  });

  it('shows the QA dashboard with full access', () => {
    signIn(['full_access']);
    expect(dashboard()).not.toBeNull();
  });

  it('keeps the welcome card for everybody else', () => {
    signIn(['work:read', 'kpi:read']);
    expect(dashboard()).toBeNull();
    expect(heading()).toContain('QA');
  });

  it('requests the employee dashboard and restores the existing welcome card on HTTP 403', () => {
    user.set({
      id: 'employee',
      email: 'user@example.test',
      fullName: 'Teller',
      roles: ['EMPLOYEE'],
      permissions: [],
    });
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    const request = http.expectOne(`${environment.apiUrl}/my-dashboard/sales`);
    expect(heading()).toBe('');
    request.flush({}, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();
    expect(heading()).toContain('Teller');
    http.verify();
  });

  it('preserves the QA dashboard for a user who also has the employee role', () => {
    user.set({
      id: 'qa',
      email: 'user@example.test',
      fullName: 'QA',
      roles: ['EMPLOYEE'],
      permissions: ['quality_flag:read'],
    });
    fixture.detectChanges();
    expect(dashboard()).not.toBeNull();
    TestBed.inject(HttpTestingController).expectNone(`${environment.apiUrl}/my-dashboard/sales`);
  });
});
