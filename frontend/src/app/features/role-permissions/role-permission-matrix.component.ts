import { Component, computed, DestroyRef, HostListener, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { Router, RouterLink } from '@angular/router';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  PERMISSION_SCOPES,
  PermissionScope,
  RoleOption,
  RolePermissionChange,
  RolePermissionItem,
  RolePermissionMatrix,
  RolePermissionModule,
} from '../../core/role-permission.models';
import { RolePermissionService } from '../../core/role-permission.service';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import {
  MenuKey,
  menuItemsForPermission,
  workspaceForRoleCode,
} from '../../shared/layout/navigation.service';

type ScopeFilter = '' | 'none' | PermissionScope | 'locked';

interface Notice {
  kind: 'success' | 'error';
  text: string;
}

const NOTICE_MS = 5000;

@Component({
  selector: 'app-role-permission-matrix',
  imports: [FormsModule, RouterLink, HeaderComponent, SidebarComponent, LayoutIconComponent],
  templateUrl: './role-permission-matrix.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './role-permission-matrix.component.scss',
    './role-permission-matrix.component.part2.scss',
  ],
})
export class RolePermissionMatrixComponent extends LocalizedComponent {
  private readonly api = inject(RolePermissionService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly routeState = inject(RouteStateService);
  private noticeTimer: ReturnType<typeof setTimeout> | null = null;

  protected readonly scopes = PERMISSION_SCOPES;

  protected readonly roles = signal<RoleOption[]>([]);
  protected readonly roleId = signal('');
  protected readonly matrix = signal<RolePermissionMatrix | null>(null);
  /** Pending edits keyed by permissionId; value is the new scope. */
  protected readonly edits = signal<ReadonlyMap<string, PermissionScope | null>>(new Map());
  protected readonly collapsed = signal<ReadonlySet<string>>(new Set());
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly saving = signal(false);
  protected readonly notice = signal<Notice | null>(null);

  protected readonly keyword = signal('');
  protected readonly moduleFilter = signal('');
  protected readonly grantedOnly = signal(false);
  protected readonly scopeFilter = signal<ScopeFilter>('');

  protected readonly modules = computed(() => this.matrix()?.modules ?? []);
  protected readonly dirtyCount = computed(() => this.edits().size);
  protected readonly selectedRole = computed(
    () => this.roles().find((role) => role.id === this.roleId()) ?? null,
  );
  protected readonly selectedWorkspace = computed(() => {
    const code = this.selectedRole()?.code;
    return code ? workspaceForRoleCode(code) : null;
  });

  protected readonly visibleModules = computed<RolePermissionModule[]>(() => {
    const keyword = this.keyword().trim().toLowerCase();
    const moduleId = this.moduleFilter();
    const grantedOnly = this.grantedOnly();
    const scopeFilter = this.scopeFilter();
    return this.modules()
      .filter((module) => !moduleId || module.module === moduleId)
      .map((module) => ({
        ...module,
        permissions: module.permissions.filter((item) => {
          const localizedName = this.permissionLabel(item).toLowerCase();
          const currentScope = this.scopeOf(item);
          const matchesKeyword =
            !keyword ||
            localizedName.includes(keyword) ||
            item.name.toLowerCase().includes(keyword) ||
            item.code.toLowerCase().includes(keyword);
          const matchesGranted = !grantedOnly || currentScope !== null;
          const matchesScope =
            !scopeFilter ||
            (scopeFilter === 'none'
              ? currentScope === null
              : scopeFilter === 'locked'
                ? item.locked
                : currentScope === scopeFilter);
          return matchesKeyword && matchesGranted && matchesScope;
        }),
      }))
      .filter((module) => module.permissions.length > 0);
  });

  constructor() {
    super();
    const initialKeyword = this.routeState.value('keyword');
    if (initialKeyword) this.keyword.set(initialKeyword);
    this.api
      .roles()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (roles) => {
          this.roles.set(roles);
          const requestedId = this.routeState.value('roleId');
          const requestedCode = this.routeState.value('roleCode')?.toUpperCase();
          const initial =
            roles.find((role) => role.id === requestedId) ??
            (requestedCode
              ? roles.find((role) => role.code.toUpperCase() === requestedCode)
              : undefined) ??
            roles[0];
          if (initial) this.loadMatrix(initial.id);
          else this.loading.set(false);
        },
        error: () => {
          this.loading.set(false);
          this.failed.set(true);
        },
      });
    this.destroyRef.onDestroy(() => this.clearNoticeTimer());
  }

  @HostListener('document:keydown', ['$event'])
  protected onKeydown(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 's') {
      event.preventDefault();
      this.save();
    }
  }

  @HostListener('window:beforeunload', ['$event'])
  protected onBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.dirtyCount()) event.preventDefault();
  }

  protected changeRole(roleId: string): void {
    if (roleId === this.roleId()) return;
    if (this.dirtyCount() && !confirm(this.localization.permissionMatrix.confirmDiscard)) {
      const current = this.roleId();
      this.roleId.set('');
      queueMicrotask(() => this.roleId.set(current));
      return;
    }
    this.loadMatrix(roleId);
  }

  protected retry(): void {
    if (this.roleId()) this.loadMatrix(this.roleId());
    else location.reload();
  }

  protected scopeOf(item: RolePermissionItem): PermissionScope | null {
    const edits = this.edits();
    return edits.has(item.permissionId) ? (edits.get(item.permissionId) ?? null) : item.scope;
  }

  protected isDirty(permissionId: string): boolean {
    return this.edits().has(permissionId);
  }

  protected optionsFor(item: RolePermissionItem): readonly PermissionScope[] {
    return item.allowedScopes?.length ? item.allowedScopes : this.scopes;
  }

  protected toggleScopeFilter(filter: Exclude<ScopeFilter, ''>): void {
    const next: ScopeFilter = this.scopeFilter() === filter ? '' : filter;
    this.scopeFilter.set(next);
    if (next === 'none' && this.grantedOnly()) {
      this.grantedOnly.set(false);
    }
  }

  protected onGrantedOnlyChange(checked: boolean): void {
    this.grantedOnly.set(checked);
    if (checked && this.scopeFilter() === 'none') {
      this.scopeFilter.set('');
    }
  }

  protected setScope(item: RolePermissionItem, value: string): void {
    if (item.locked) return;
    const scope = (value || null) as PermissionScope | null;
    const next = new Map(this.edits());
    if (scope === item.scope) next.delete(item.permissionId);
    else next.set(item.permissionId, scope);
    this.edits.set(next);
  }

  protected moduleLabel(moduleKey: string): string {
    const key = `permissionMatrix.modules.${moduleKey}`;
    const resolved = this.i18n.translate(key);
    return resolved === key ? this.localization.permissionMatrix.modules.other : resolved;
  }

  protected moduleCountText(module: RolePermissionModule): string {
    const granted = module.permissions.filter((item) => this.scopeOf(item) !== null).length;
    return this.i18n.translate('permissionMatrix.grantedSummary', {
      granted,
      total: module.permissions.length,
    });
  }

  protected permissionLabel(item: RolePermissionItem): string {
    const key = `permissionMatrix.permissionNames.${item.code}`;
    const resolved = this.i18n.translate(key);
    return resolved === key ? item.name : resolved;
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

  protected linkedMenus(permissionCode: string): MenuKey[] {
    return menuItemsForPermission(permissionCode);
  }

  protected openSidebarSettings(highlightItem?: MenuKey): void {
    const role = this.selectedWorkspace();
    if (!role) return;
    if (this.dirtyCount() && !confirm(this.localization.permissionMatrix.confirmDiscard)) {
      return;
    }
    this.router.navigate(['/sidebar-settings'], {
      state: { role, ...(highlightItem ? { highlightItem } : {}) },
    });
  }

  protected isCollapsed(moduleId: string): boolean {
    return this.collapsed().has(moduleId);
  }

  protected toggleModule(moduleId: string): void {
    const next = new Set(this.collapsed());
    if (next.has(moduleId)) next.delete(moduleId);
    else next.add(moduleId);
    this.collapsed.set(next);
  }

  protected cancel(): void {
    this.edits.set(new Map());
  }

  protected save(): void {
    const matrix = this.matrix();
    if (!matrix || !this.dirtyCount() || this.saving()) return;
    const changes: RolePermissionChange[] = [...this.edits()].map(([permissionId, scope]) => ({
      permissionId,
      scope,
    }));
    this.saving.set(true);
    this.api
      .save(matrix.roleId, { version: matrix.version, changes })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (saved) => {
          this.saving.set(false);
          this.matrix.set(saved);
          this.edits.set(new Map());
          this.showNotice('success', this.localization.permissionMatrix.saved);
        },
        error: (error: unknown) => {
          this.saving.set(false);
          const text =
            error instanceof HttpErrorResponse && error.status === 409
              ? this.localization.permissionMatrix.conflict
              : this.localization.permissionMatrix.saveError;
          this.showNotice('error', text);
        },
      });
  }

  protected dismissNotice(): void {
    this.clearNoticeTimer();
    this.notice.set(null);
  }

  private loadMatrix(roleId: string): void {
    this.roleId.set(roleId);
    this.loading.set(true);
    this.failed.set(false);
    this.api
      .matrix(roleId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (matrix) => {
          if (this.roleId() !== roleId) return;
          this.matrix.set(matrix);
          this.edits.set(new Map());
          this.loading.set(false);
        },
        error: () => {
          if (this.roleId() !== roleId) return;
          this.matrix.set(null);
          this.loading.set(false);
          this.failed.set(true);
        },
      });
  }

  private showNotice(kind: Notice['kind'], text: string): void {
    this.clearNoticeTimer();
    this.notice.set({ kind, text });
    this.noticeTimer = setTimeout(() => this.notice.set(null), NOTICE_MS);
  }

  private clearNoticeTimer(): void {
    if (this.noticeTimer) clearTimeout(this.noticeTimer);
    this.noticeTimer = null;
  }
}
