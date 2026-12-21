import {
  Component,
  computed,
  DestroyRef,
  HostListener,
  inject,
  signal,
  WritableSignal,
} from '@angular/core';
import { Observable } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  PermissionScope,
  RoleAccount,
  RoleAccountStatus,
  RoleAuditHistoryItem,
  RolePermissionItem,
  RolePermissionMatrix,
  RoleSummary,
} from '../../core/role-permission.models';
import { RolePermissionService } from '../../core/role-permission.service';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import { StatusBadgeComponent, StatusBadgeTone, TablePaginationComponent } from '../../shared/ui';

type DetailTab = 'info' | 'permissions' | 'accounts' | 'history';

interface GrantedModule {
  module: string;
  items: RolePermissionItem[];
}

interface Remote<T> {
  loading: boolean;
  failed: boolean;
  data: T | null;
}

const idle = <T>(): Remote<T> => ({ loading: false, failed: false, data: null });

/** Slightly longer than the 180ms exit animation so the drawer is removed only once it is transparent. */
const DRAWER_EXIT_MS = 200;

/** SCR-ADM-03: role list with read-only detail drawer (SCR-ADM-03-D1). */
@Component({
  selector: 'app-role-list',
  imports: [
    FormsModule,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
  ],
  templateUrl: './role-list.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './role-list.component.scss',
  ],
})
export class RoleListComponent extends LocalizedComponent {
  private readonly api = inject(RolePermissionService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private closeTimer: ReturnType<typeof setTimeout> | undefined;

  protected readonly roles = signal<RoleSummary[]>([]);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly keyword = signal('');

  protected readonly selectedId = signal<string | null>(null);
  /** Last opened role. Kept after close so the drawer can play its exit animation with content. */
  protected readonly drawerRole = signal<RoleSummary | null>(null);
  protected readonly closing = signal(false);
  protected readonly tab = signal<DetailTab>('permissions');
  protected readonly matrix = signal<Remote<RolePermissionMatrix>>(idle());
  protected readonly accounts = signal<Remote<RoleAccount[]>>(idle());
  protected readonly history = signal<Remote<RoleAuditHistoryItem[]>>(idle());

  protected readonly visibleRoles = computed(() => {
    const keyword = this.keyword().trim().toLowerCase();
    return this.roles().filter(
      (role) =>
        !keyword ||
        role.code.toLowerCase().includes(keyword) ||
        role.name.toLowerCase().includes(keyword) ||
        (role.description ?? '').toLowerCase().includes(keyword),
    );
  });

  protected readonly summary = computed(() =>
    this.i18n.translate('roleList.summary', { total: this.visibleRoles().length }),
  );

  protected readonly granted = computed<GrantedModule[]>(() => {
    const modules = this.matrix().data?.modules ?? [];
    return modules
      .map((module) => ({
        module: module.module,
        items: module.permissions.filter((item) => item.scope !== null),
      }))
      .filter((module) => module.items.length > 0);
  });

  constructor() {
    super();
    this.destroyRef.onDestroy(() => clearTimeout(this.closeTimer));
    this.load();
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.close();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.api
      .list()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (roles) => {
          this.roles.set(roles);
          this.loading.set(false);
        },
        error: () => {
          this.loading.set(false);
          this.failed.set(true);
        },
      });
  }

  protected toggleRow(role: RoleSummary): void {
    if (role.id === this.selectedId()) {
      this.close();
      return;
    }
    this.open(role);
  }

  protected open(role: RoleSummary): void {
    if (role.id === this.selectedId()) return;
    clearTimeout(this.closeTimer);
    this.closing.set(false);
    this.drawerRole.set(role);
    this.selectedId.set(role.id);
    this.matrix.set(idle());
    this.accounts.set(idle());
    this.history.set(idle());
    this.selectTab(this.tab());
  }

  protected close(): void {
    if (this.selectedId() === null) return;
    // Keep the drawer mounted until its exit animation has finished, then remove it.
    this.selectedId.set(null);
    this.closing.set(true);
    clearTimeout(this.closeTimer);
    this.closeTimer = setTimeout(() => this.closing.set(false), DRAWER_EXIT_MS);
  }

  protected selectTab(tab: DetailTab): void {
    this.tab.set(tab);
    const roleId = this.selectedId();
    if (!roleId) return;
    if (tab === 'permissions' && !this.matrix().data && !this.matrix().loading) {
      this.fetch(this.matrix, () => this.api.matrix(roleId), roleId);
    }
    if (tab === 'accounts' && !this.accounts().data && !this.accounts().loading) {
      this.fetch(this.accounts, () => this.api.accounts(roleId), roleId);
    }
    if (tab === 'history' && !this.history().data && !this.history().loading) {
      this.fetch(this.history, () => this.api.history(roleId), roleId);
    }
  }

  protected retryTab(): void {
    if (this.tab() === 'permissions') this.matrix.set(idle());
    if (this.tab() === 'accounts') this.accounts.set(idle());
    if (this.tab() === 'history') this.history.set(idle());
    this.selectTab(this.tab());
  }

  protected setupPermissions(): void {
    const roleId = this.selectedId();
    if (roleId) this.router.navigate(['/role-permissions'], { state: { roleId } });
  }

  protected statusTone(role: RoleSummary): StatusBadgeTone {
    return role.status === 'Active' ? 'success' : 'neutral';
  }

  protected accountStatusTone(status: RoleAccountStatus): StatusBadgeTone {
    if (status === 'ACTIVE') return 'success';
    if (status === 'LOCKED') return 'danger';
    return 'neutral';
  }

  protected accountStatusLabel(status: RoleAccountStatus): string {
    const t = this.localization.roleList;
    if (status === 'ACTIVE') return t.accountStatusActive;
    if (status === 'LOCKED') return t.accountStatusLocked;
    return t.accountStatusTerminated;
  }

  protected moduleLabel(moduleKey: string): string {
    const key = `permissionMatrix.modules.${moduleKey}`;
    const resolved = this.i18n.translate(key);
    return resolved === key ? this.localization.permissionMatrix.modules.other : resolved;
  }

  protected permissionLabel(code: string, fallbackName: string): string {
    const key = `permissionMatrix.permissionNames.${code}`;
    const resolved = this.i18n.translate(key);
    return resolved === key ? fallbackName : resolved;
  }

  protected lockReasonLabel(reasonCode: string | null | undefined): string {
    if (!reasonCode) return this.localization.permissionMatrix.locked;
    const key = `permissionMatrix.lockReasons.${reasonCode}`;
    const resolved = this.i18n.translate(key);
    return resolved === key ? this.localization.permissionMatrix.locked : resolved;
  }

  protected scopeLabel(scope: PermissionScope | null): string {
    return this.localization.permissionMatrix.scopes[scope ?? 'none'];
  }

  protected scopeHint(scope: PermissionScope | null): string {
    return this.localization.permissionMatrix.scopeHints[scope ?? 'none'];
  }

  protected formatTimestamp(value: string): string {
    return this.i18n.formatDate(value, this.i18n.currentFormatConfig().dateTime);
  }

  private fetch<T>(
    target: WritableSignal<Remote<T>>,
    request: () => Observable<T>,
    roleId: string,
  ): void {
    target.set({ loading: true, failed: false, data: null });
    request()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (data) => {
          if (this.selectedId() === roleId) target.set({ loading: false, failed: false, data });
        },
        error: () => {
          if (this.selectedId() === roleId)
            target.set({ loading: false, failed: true, data: null });
        },
      });
  }
}
