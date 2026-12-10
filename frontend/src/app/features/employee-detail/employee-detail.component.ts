import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  catchError,
  distinctUntilChanged,
  EMPTY,
  finalize,
  map,
  Observable,
  of,
  Subject,
  switchMap,
  tap,
} from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { DepartmentService } from '../../core/department.service';
import { DepartmentMember } from '../../core/department.models';
import { EmployeeDetail, EmployeeStatus } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  canViewOrganization,
  FULL_ACCESS_PERMISSION,
  normalizePermission,
} from '../../core/organization.guard';
import { RouteStateService } from '../../core/route-state.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { MetricCardComponent, StatusBadgeComponent, UiSearchInputComponent } from '../../shared/ui';
import type { StatusBadgeTone } from '../../shared/ui';
import { displayNumber, initials } from '../../shared/ui/display';
import { ChangePasswordDialogComponent } from './change-password-dialog.component';
import { ChangePhoneDialogComponent } from './change-phone-dialog.component';

const CANDIDATE_PAGE_SIZE = 20;
/** The key that always means "my own record" (`/employee-detail/me`). */
const SELF_KEY = 'me';

type Dialog = 'phone' | 'password';

@Component({
  selector: 'app-employee-detail',
  imports: [
    RouterLink,
    HeaderComponent,
    SidebarComponent,
    MetricCardComponent,
    StatusBadgeComponent,
    UiSearchInputComponent,
    ChangePhoneDialogComponent,
    ChangePasswordDialogComponent,
  ],
  templateUrl: './employee-detail.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './employee-detail.component.scss',
    './employee-detail.component.part2.scss',
  ],
})
export class EmployeeDetailComponent extends LocalizedComponent {
  private readonly employees = inject(EmployeeService);
  private readonly departments = inject(DepartmentService);
  private readonly route = inject(ActivatedRoute);
  private readonly routeState = inject(RouteStateService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();

  /** `me` or an employee code from the navigation state. Null shows the picker. */
  protected readonly employeeKey = signal<string | null>(null);
  protected readonly employee = signal<EmployeeDetail | null>(null);
  /**
   * True for the signed-in user's own record. Only decides whether the change buttons show; the backend endpoints
   * behind them (`/me/*`) can only ever act on the signed-in account.
   */
  protected readonly isSelf = computed(() => {
    const employee = this.employee();
    if (!employee) return false;
    if (this.employeeKey() === SELF_KEY) return true;
    const email = this.auth.currentUser()?.email;
    return !!email && email.toLowerCase() === employee.email.toLowerCase();
  });
  /** On `/employee-detail/me` there is no list to go back to, so the back link is hidden. */
  protected readonly isOwnAddress = computed(() => this.employeeKey() === SELF_KEY);
  /** Only users with `ORGANIZATION_READ` (or `FULL_ACCESS`) can open `/departments`. */
  protected readonly canViewDepartment = computed(() =>
    canViewOrganization(this.auth.currentUser()?.permissions),
  );
  /**
   * Direct manager navigation requires `employee:read` scope that reaches the manager:
   * `All`/`Branch` roles can open any manager in scope; `DEPT_MANAGER` can only open managers
   * within their own department subtree (not their own manager in the parent branch).
   */
  protected readonly canViewManager = computed(() => {
    const user = this.auth.currentUser();
    if (!user) return false;
    const perms = (user.permissions ?? []).map((permission) => normalizePermission(permission));
    if (perms.includes(FULL_ACCESS_PERMISSION)) return true;
    const roles = new Set((user.roles ?? []).map((role) => role.trim().toUpperCase()));
    if (roles.has('SYSTEM_ADMIN') || roles.has('HR_OFFICER') || roles.has('BRANCH_MANAGER')) {
      return true;
    }
    return roles.has('DEPT_MANAGER') && !this.isSelf();
  });
  protected readonly dialog = signal<Dialog | null>(null);
  /** Confirmation of the last completed change, shown after its popup closed. */
  protected readonly notice = signal<string | null>(null);
  /** Which contact field was most recently copied to the clipboard. */
  protected readonly copiedField = signal<'email' | 'phone' | null>(null);
  private copyTimer: ReturnType<typeof setTimeout> | null = null;
  /** Localized system roles for the signed-in user when viewing their own record. */
  protected readonly roleLabels = computed(() => {
    if (!this.isSelf()) return [];
    const roles = this.auth.currentUser()?.roles ?? [];
    const labels = this.localization.employee;
    return roles.map((role) => {
      switch (role.trim().toUpperCase()) {
        case 'EMPLOYEE':
          return labels.roleEmployee;
        case 'DEPT_MANAGER':
          return labels.roleDeptManager;
        case 'BRANCH_MANAGER':
          return labels.roleBranchManager;
        case 'HR_OFFICER':
          return labels.roleHrOfficer;
        case 'VERIFIER':
          return labels.roleVerifier;
        case 'SYSTEM_ADMIN':
          return labels.roleSystemAdmin;
        default:
          return role;
      }
    });
  });
  /** Roster row of the employee; null when the department roster has no data for them. */
  protected readonly roster = signal<DepartmentMember | null>(null);
  protected readonly candidates = signal<EmployeeDetail[]>([]);
  protected readonly candidateTotal = signal(0);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly notFound = signal(false);
  protected keyword = '';

  constructor() {
    super();
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          this.notFound.set(false);
          const key = this.employeeKey();
          return (key ? this.loadDetail(key) : this.loadCandidates()).pipe(
            catchError((error: unknown) => {
              this.notFound.set(error instanceof HttpErrorResponse && error.status === 404);
              this.failed.set(true);
              return EMPTY;
            }),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    // `/employee-detail/me` is the user's own record; any other employee comes in the navigation state.
    const ownRecord = this.route.snapshot.data['self'] === true;
    this.routeState
      .watch('employeeCode')
      .pipe(
        map((code) => (ownRecord ? SELF_KEY : code)),
        distinctUntilChanged(),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((key) => {
        this.employeeKey.set(key);
        this.employee.set(null);
        this.roster.set(null);
        this.dialog.set(null);
        this.notice.set(null);
        this.reload.next();
      });
    this.destroyRef.onDestroy(() => {
      if (this.copyTimer) {
        clearTimeout(this.copyTimer);
      }
    });
  }

  protected refresh(): void {
    this.reload.next();
  }

  protected openDialog(dialog: Dialog): void {
    this.notice.set(null);
    this.dialog.set(dialog);
  }

  protected closeDialog(): void {
    this.dialog.set(null);
  }

  protected phoneChanged(): void {
    this.dialog.set(null);
    this.notice.set(this.localization.profile.phoneSaved);
    this.reload.next();
  }

  protected passwordChanged(): void {
    this.dialog.set(null);
    this.notice.set(this.localization.profile.passwordChanged);
  }

  protected search(): void {
    this.reload.next();
  }

  protected display(value: number | null | undefined): string {
    return displayNumber(
      value,
      this.i18n.currentLanguage(),
      this.localization.employee.notAvailable,
    );
  }

  protected text(value: string | null | undefined): string {
    return value?.trim() ? value : this.localization.employee.notAvailable;
  }

  protected initials(name: string): string {
    return initials(name);
  }

  protected statusLabel(status: EmployeeStatus | null): string {
    const text = this.localization.employee;
    switch (status) {
      case 'ACTIVE':
        return text.statusActive;
      case 'INACTIVE':
        return text.statusInactive;
      case 'ON_LEAVE':
        return text.statusOnLeave;
      case 'TERMINATED':
        return text.statusTerminated;
      default:
        return text.notAvailable;
    }
  }

  protected isActive(status: EmployeeStatus | null): boolean {
    return status === 'ACTIVE';
  }

  protected statusTone(status: EmployeeStatus | null): StatusBadgeTone {
    switch (status) {
      case 'ACTIVE':
        return 'success';
      case 'ON_LEAVE':
        return 'warning';
      case 'TERMINATED':
        return 'danger';
      default:
        return 'neutral';
    }
  }

  protected scoreToneClass(score: number | null | undefined): string {
    if (score === null || score === undefined) return '';
    if (score >= 80) return 'tone-good';
    if (score >= 60) return 'tone-warn';
    return 'tone-bad';
  }

  protected scoreBarPercent(score: number | null | undefined): number {
    if (score === null || score === undefined || !Number.isFinite(score)) return 0;
    return Math.max(0, Math.min(100, Math.round(score)));
  }

  protected copyText(field: 'email' | 'phone', value: string | null | undefined): void {
    const trimmed = value?.trim();
    if (!trimmed) return;
    if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
      void navigator.clipboard.writeText(trimmed).catch(() => undefined);
    }
    this.copiedField.set(field);
    if (this.copyTimer) {
      clearTimeout(this.copyTimer);
    }
    this.copyTimer = setTimeout(() => {
      this.copiedField.set(null);
      this.copyTimer = null;
    }, 2000);
  }

  protected dismissNotice(): void {
    this.notice.set(null);
  }

  private fetch(key: string): Observable<EmployeeDetail> {
    return key === SELF_KEY ? this.employees.me() : this.employees.byCode(key);
  }

  private loadDetail(key: string): Observable<void> {
    return this.fetch(key).pipe(
      tap((employee) => this.employee.set(employee)),
      switchMap((employee) =>
        this.departments
          .members(employee.departmentId, { keyword: employee.employeeCode, pageSize: 10 })
          .pipe(
            map((page) => page.items.find((member) => member.id === employee.id) ?? null),
            // The roster is secondary data scoped by the department permission; N/A when unavailable.
            catchError(() => of(null)),
          ),
      ),
      tap((member) => this.roster.set(member)),
      map(() => undefined),
    );
  }

  private loadCandidates(): Observable<void> {
    return this.employees
      .list({ keyword: this.keyword.trim(), pageSize: CANDIDATE_PAGE_SIZE })
      .pipe(
        tap((page) => {
          this.candidates.set(page.items);
          this.candidateTotal.set(page.totalCount);
        }),
        map(() => undefined),
      );
  }
}

export default EmployeeDetailComponent;
