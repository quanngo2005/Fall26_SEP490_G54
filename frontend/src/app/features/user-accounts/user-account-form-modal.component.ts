import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  HostListener,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, debounceTime, distinctUntilChanged, of, Subject, switchMap } from 'rxjs';
import { ApiResponse } from '../../core/api-response.model';
import { DepartmentSummary } from '../../core/department.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { RoleOption } from '../../core/role-permission.models';
import {
  CreateUserAccountPayload,
  EligibleEmployee,
  UserAccountDetail,
  UserAccountSummary,
} from '../../core/user-account.models';
import { UserAccountService } from '../../core/user-account.service';
import { SelectOption, UiSelectComponent } from '../../shared/ui';

const USERNAME_PATTERN = /^[a-z0-9._@-]{3,50}$/;
const EMAIL_PATTERN = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;
const DEFAULT_EMAIL_DOMAIN = '@bpms.com';

function stripDiacritics(value: string): string {
  return value
    .replace(/[đĐ]/g, 'd')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase();
}

function baseEmailFromName(fullName: string): string {
  const words = stripDiacritics(fullName)
    .replace(/[^a-z0-9\s]/g, ' ')
    .trim()
    .split(/\s+/)
    .filter(Boolean);
  if (words.length === 0) return '';
  if (words.length === 1) return words[0];
  return `${words[words.length - 1]}.${words[0]}`;
}

type CreateMode = 'existing' | 'manual';
type AvailabilityState = 'idle' | 'checking' | 'available' | 'taken';
type ServerErrorCode =
  'usernameExists' | 'accountExists' | 'employeeCodeExists' | 'emailExists' | 'saveError';

/** Create (existing employee or manual entry) and edit role dialog. */
@Component({
  selector: 'app-user-account-form-modal',
  imports: [FormsModule, UiSelectComponent],
  templateUrl: './user-account-form-modal.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/modal.scss',
    './user-account-form-modal.component.scss',
  ],
})
export class UserAccountFormModalComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(UserAccountService);
  private readonly destroyRef = inject(DestroyRef);

  /** Account being edited; `null` opens the create form. */
  readonly account = input<UserAccountDetail | null>(null);
  readonly roles = input<RoleOption[]>([]);
  readonly departments = input<DepartmentSummary[]>([]);
  readonly closed = output<void>();
  readonly saved = output<UserAccountDetail>();

  private readonly availabilityQuery$ = new Subject<{ kind: 'name' | 'email'; value: string }>();

  protected readonly defaultEmailDomain = DEFAULT_EMAIL_DOMAIN;
  protected readonly createMode = signal<CreateMode>('existing');
  protected readonly eligible = signal<EligibleEmployee[]>([]);
  protected readonly loadingEmployees = signal(false);
  protected readonly employeesFailed = signal(false);

  protected readonly employeeId = signal('');
  protected readonly fullName = signal('');
  protected readonly email = signal('');
  protected readonly emailTouched = signal(false);
  protected readonly availabilityState = signal<AvailabilityState>('idle');
  protected readonly suggestedEmail = signal<string | null>(null);
  protected readonly branchId = signal('');
  protected readonly departmentId = signal('');
  protected readonly username = signal('');
  protected readonly usernameTouched = signal(false);
  protected readonly roleId = signal('');
  protected readonly initialPassword = signal('');
  protected readonly mustChangePassword = signal(true);

  protected readonly saving = signal(false);
  protected readonly submitted = signal(false);
  protected readonly serverError = signal<ServerErrorCode | null>(null);
  protected readonly created = signal<{ username: string; temporaryPassword: string } | null>(null);
  protected readonly copiedUsername = signal(false);
  protected readonly copied = signal(false);

  protected readonly isEdit = computed(() => this.account() !== null);
  protected readonly isManual = computed(() => !this.isEdit() && this.createMode() === 'manual');
  protected readonly resolvedManualEmail = computed(() => {
    const raw = this.email().trim().toLowerCase();
    if (!raw) return '';
    return raw.includes('@') ? raw : `${raw}${DEFAULT_EMAIL_DOMAIN}`;
  });
  protected readonly employee = computed(
    () => this.eligible().find((item) => item.id === this.employeeId()) ?? null,
  );
  protected readonly employeeSelectOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.userAccounts.employeePlaceholder },
    ...this.eligible().map((item) => ({
      value: item.id,
      label: this.summaryLabel(item),
      sublabel: item.departmentName,
    })),
  ]);
  protected readonly branches = computed(() =>
    this.departments().filter((dept) => dept.levelType === 'BRANCH'),
  );
  protected readonly branchSelectOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.userAccounts.branchPlaceholder },
    ...this.branches().map((branch) => ({ value: branch.id, label: branch.name })),
  ]);
  protected readonly filteredDepartments = computed(() => {
    const selectedBranch = this.branchId();
    const all = this.departments();
    if (!selectedBranch) return all;
    return all.filter(
      (dept) => dept.id === selectedBranch || this.resolveBranchId(dept.id) === selectedBranch,
    );
  });
  protected readonly departmentSelectOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.userAccounts.departmentPlaceholder },
    ...this.filteredDepartments().map((dept) => ({ value: dept.id, label: dept.name })),
  ]);
  protected readonly isBranchManagerRole = computed(
    () => this.roles().find((role) => role.id === this.roleId())?.code === 'BRANCH_MANAGER',
  );
  protected readonly roleSelectOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.userAccounts.rolePlaceholder },
    ...this.roles().map((role) => ({ value: role.id, label: role.name })),
  ]);

  protected readonly usernameError = computed(() => {
    if (this.isManual()) return null;
    if (this.serverError() === 'usernameExists')
      return this.localization.userAccounts.usernameExists;
    if (!this.submitted() || this.isEdit()) return null;
    const value = this.username().trim().toLowerCase();
    if (!value) return this.localization.userAccounts.required;
    return USERNAME_PATTERN.test(value) ? null : this.localization.userAccounts.usernameFormat;
  });

  protected readonly employeeError = computed(() =>
    this.submitted() && !this.isEdit() && !this.isManual() && !this.employeeId()
      ? this.localization.userAccounts.required
      : null,
  );

  protected readonly fullNameError = computed(() =>
    this.submitted() && this.isManual() && !this.fullName().trim()
      ? this.localization.userAccounts.required
      : null,
  );

  protected readonly emailError = computed(() => {
    if (this.serverError() === 'emailExists') return this.localization.userAccounts.emailExists;
    if (this.isManual() && this.serverError() === 'usernameExists')
      return this.localization.userAccounts.usernameExists;
    if (!this.submitted() || !this.isManual()) return null;
    const value = this.resolvedManualEmail();
    if (!value) return this.localization.userAccounts.required;
    if (!EMAIL_PATTERN.test(value)) return this.localization.userAccounts.emailInvalid;
    return USERNAME_PATTERN.test(value) ? null : this.localization.userAccounts.usernameFormat;
  });

  protected readonly departmentError = computed(() => {
    if (!this.submitted() || !this.isManual()) return null;
    if (this.departmentId()) return null;
    if (this.isBranchManagerRole() && this.branchId()) return null;
    return this.localization.userAccounts.required;
  });

  protected readonly initialPasswordError = computed(() => {
    if (!this.submitted() || this.isEdit()) return null;
    const value = this.initialPassword();
    if (!value) return null;
    return value.length >= 8 && value.length <= 100
      ? null
      : this.localization.userAccounts.initialPasswordLength;
  });

  protected readonly roleError = computed(() =>
    this.submitted() && !this.roleId() ? this.localization.userAccounts.required : null,
  );

  protected readonly emailTakenMessage = computed(() => {
    const suggestion = this.suggestedEmail();
    if (this.availabilityState() !== 'taken' || !suggestion) return null;
    return this.localization.userAccounts.emailTakenSuggestion.replace('{email}', suggestion);
  });

  protected readonly isSubmitDisabled = computed(
    () => this.saving() || (this.isManual() && this.availabilityState() === 'taken'),
  );

  ngOnInit(): void {
    const account = this.account();
    if (account) {
      this.roleId.set(account.roleId);
      return;
    }
    this.availabilityQuery$
      .pipe(
        debounceTime(300),
        distinctUntilChanged((a, b) => a.kind === b.kind && a.value === b.value),
        switchMap((query) => {
          if (!query.value) return of(null);
          const params = query.kind === 'name' ? { fullName: query.value } : { email: query.value };
          return this.api.checkAvailability(params).pipe(
            switchMap((result) => of({ query, result })),
            catchError(() => of(null)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((payload) => {
        if (!payload) {
          if (this.availabilityState() === 'checking') this.availabilityState.set('idle');
          return;
        }
        const { query, result } = payload;
        if (query.kind === 'name') {
          if (this.emailTouched()) return;
          if (result.suggestedEmail) {
            this.email.set(this.toDisplayEmail(result.suggestedEmail));
            this.availabilityState.set('available');
            this.suggestedEmail.set(null);
          } else {
            this.availabilityState.set('idle');
          }
          return;
        }
        if (this.resolvedManualEmail() !== query.value) return;
        this.availabilityState.set(result.available ? 'available' : 'taken');
        this.suggestedEmail.set(result.available ? null : result.suggestedEmail);
      });
    this.loadEmployees();
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.close();
  }

  @HostListener('document:keydown.control.s', ['$event'])
  protected onSaveShortcut(event: Event): void {
    event.preventDefault();
    if (!this.created()) this.submit();
  }

  protected setCreateMode(mode: CreateMode): void {
    if (this.createMode() === mode) return;
    this.createMode.set(mode);
    this.submitted.set(false);
    this.serverError.set(null);
  }

  protected loadEmployees(): void {
    this.loadingEmployees.set(true);
    this.employeesFailed.set(false);
    this.api
      .eligibleEmployees()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (employees) => {
          this.eligible.set(employees);
          this.loadingEmployees.set(false);
          if (employees.length === 0) this.createMode.set('manual');
        },
        error: () => {
          this.loadingEmployees.set(false);
          this.employeesFailed.set(true);
        },
      });
  }

  protected selectEmployee(id: string): void {
    this.employeeId.set(id);
    this.serverError.set(null);
    const employee = this.eligible().find((item) => item.id === id);
    this.username.set(employee?.suggestedUsername ?? '');
    this.usernameTouched.set(false);
    this.roleId.set(employee?.suggestedRoleId ?? '');
  }

  protected setFullName(value: string): void {
    this.fullName.set(value);
    if (!this.emailTouched()) {
      const base = baseEmailFromName(value);
      this.email.set(base);
      this.suggestedEmail.set(null);
      if (base) {
        this.availabilityState.set('checking');
        this.availabilityQuery$.next({ kind: 'name', value: value.trim() });
      } else {
        this.availabilityState.set('idle');
        this.availabilityQuery$.next({ kind: 'name', value: '' });
      }
    }
  }

  protected setEmail(value: string): void {
    const normalized = this.toDisplayEmail(value);
    this.email.set(normalized);
    this.emailTouched.set(normalized.trim().length > 0);
    this.suggestedEmail.set(null);
    if (this.serverError() === 'emailExists' || this.serverError() === 'usernameExists') {
      this.serverError.set(null);
    }
    const resolved = this.resolvedManualEmail();
    if (resolved && EMAIL_PATTERN.test(resolved) && USERNAME_PATTERN.test(resolved)) {
      this.availabilityState.set('checking');
      this.availabilityQuery$.next({ kind: 'email', value: resolved });
    } else {
      this.availabilityState.set('idle');
      this.availabilityQuery$.next({ kind: 'email', value: '' });
    }
  }

  protected applySuggestedEmail(): void {
    const suggestion = this.suggestedEmail();
    if (!suggestion) return;
    this.email.set(this.toDisplayEmail(suggestion));
    this.emailTouched.set(true);
    this.availabilityState.set('available');
    this.suggestedEmail.set(null);
    if (this.serverError() === 'emailExists' || this.serverError() === 'usernameExists') {
      this.serverError.set(null);
    }
  }

  private toDisplayEmail(value: string): string {
    const trimmed = value.trim();
    return trimmed.toLowerCase().endsWith(DEFAULT_EMAIL_DOMAIN)
      ? trimmed.slice(0, -DEFAULT_EMAIL_DOMAIN.length)
      : value;
  }

  protected setUsername(value: string): void {
    this.username.set(value);
    this.usernameTouched.set(true);
    if (this.serverError() === 'usernameExists') this.serverError.set(null);
  }

  protected onBranchChange(id: string): void {
    this.branchId.set(id);
    const currentDept = this.departmentId();
    if (currentDept && id && currentDept !== id && this.resolveBranchId(currentDept) !== id) {
      this.departmentId.set('');
    }
    if (id && this.isBranchManagerRole() && !this.departmentId()) {
      this.departmentId.set(id);
    }
  }

  protected onDepartmentChange(id: string): void {
    this.departmentId.set(id);
    if (!id) return;
    const resolvedBranch = this.resolveBranchId(id);
    if (resolvedBranch && this.branchId() !== resolvedBranch) {
      this.branchId.set(resolvedBranch);
    }
  }

  protected onRoleChange(id: string): void {
    this.roleId.set(id);
    const role = this.roles().find((item) => item.id === id);
    if (role?.code === 'BRANCH_MANAGER' && this.branchId() && !this.departmentId()) {
      this.departmentId.set(this.branchId());
    }
  }

  private resolveBranchId(departmentId: string): string {
    const byId = new Map(this.departments().map((dept) => [dept.id, dept]));
    let current = byId.get(departmentId);
    const visited = new Set<string>();
    while (current && !visited.has(current.id)) {
      visited.add(current.id);
      if (current.levelType === 'BRANCH') return current.id;
      current = current.parentDepartmentId ? byId.get(current.parentDepartmentId) : undefined;
    }
    return '';
  }

  protected close(): void {
    if (this.saving() || this.created()) return;
    this.closed.emit();
  }

  protected submit(): void {
    if (this.saving()) return;
    this.submitted.set(true);
    this.serverError.set(null);
    const account = this.account();
    if (account) {
      if (this.roleError()) return;
      this.saving.set(true);
      this.api
        .update(account.id, { roleId: this.roleId() })
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (updated) => {
            this.saving.set(false);
            this.saved.emit(updated);
            this.closed.emit();
          },
          error: (error: unknown) => this.fail(error),
        });
      return;
    }

    const hasError =
      this.roleError() ||
      this.usernameError() ||
      this.initialPasswordError() ||
      (this.isManual()
        ? this.fullNameError() || this.emailError() || this.departmentError()
        : this.employeeError());
    if (hasError || (this.isManual() && this.availabilityState() === 'taken')) return;

    this.saving.set(true);
    const manualEmail = this.resolvedManualEmail();
    const username = this.isManual() ? manualEmail : this.username().trim().toLowerCase();
    const initialPassword = this.initialPassword() || null;
    const payload: CreateUserAccountPayload = this.isManual()
      ? {
          employeeId: null,
          username,
          roleId: this.roleId(),
          mustChangePassword: this.mustChangePassword(),
          initialPassword,
          fullName: this.fullName().trim(),
          email: manualEmail,
          ...(this.branchId() ? { branchId: this.branchId() } : {}),
          departmentId: this.departmentId() || this.branchId(),
        }
      : {
          employeeId: this.employeeId(),
          username,
          roleId: this.roleId(),
          mustChangePassword: this.mustChangePassword(),
          initialPassword,
        };

    this.api
      .create(payload)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.saving.set(false);
          this.created.set({ username, temporaryPassword: result.temporaryPassword });
          this.saved.emit(result.account);
        },
        error: (error: unknown) => this.fail(error),
      });
  }

  protected createdTitle(): string {
    return this.localization.userAccounts.createdTitle.replace(
      '{username}',
      this.created()?.username ?? '',
    );
  }

  protected copyUsername(): void {
    const username = this.created()?.username;
    if (!username) return;
    navigator.clipboard?.writeText(username).then(
      () => this.copiedUsername.set(true),
      () => this.copiedUsername.set(false),
    );
  }

  protected copyPassword(): void {
    const password = this.created()?.temporaryPassword;
    if (!password) return;
    navigator.clipboard?.writeText(password).then(
      () => this.copied.set(true),
      () => this.copied.set(false),
    );
  }

  protected summaryLabel(item: UserAccountSummary | EligibleEmployee): string {
    return `${item.employeeCode} · ${item.fullName}`;
  }

  private fail(error: unknown): void {
    this.saving.set(false);
    const body = error instanceof HttpErrorResponse ? (error.error as ApiResponse<null>) : null;
    switch (body?.errorCode) {
      case 'USERNAME_EXISTS':
        this.recordEmailConflict('usernameExists');
        break;
      case 'ACCOUNT_EXISTS':
        this.serverError.set('accountExists');
        break;
      case 'EMPLOYEE_CODE_EXISTS':
        this.serverError.set('employeeCodeExists');
        break;
      case 'EMAIL_EXISTS':
        this.recordEmailConflict('emailExists');
        break;
      default:
        this.serverError.set('saveError');
    }
  }

  private recordEmailConflict(kind: 'emailExists' | 'usernameExists'): void {
    this.serverError.set(kind);
    if (!this.isManual()) return;
    const rejected = this.resolvedManualEmail();
    if (rejected) {
      this.availabilityState.set('taken');
      this.availabilityQuery$.next({ kind: 'email', value: rejected });
    }
  }
}
