import { HttpErrorResponse } from '@angular/common/http';
import {
  CdkDrag,
  CdkDragDrop,
  CdkDragHandle,
  CdkDropList,
  moveItemInArray,
} from '@angular/cdk/drag-drop';
import { Component, computed, DestroyRef, ElementRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { RoleOption } from '../../core/role-permission.models';
import { RolePermissionService } from '../../core/role-permission.service';
import { RouteStateService } from '../../core/route-state.service';
import {
  SidebarConfiguration,
  SidebarConfigurationService,
} from '../../core/sidebar-configuration.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { LayoutIconComponent } from '../../shared/layout/layout-icon.component';
import {
  MenuKey,
  NavigationItem,
  NavigationService,
  ROLE_MENUS,
  roleCodeForWorkspace,
  WorkspaceRole,
} from '../../shared/layout/navigation.service';
import { ConfirmSaveDialogComponent } from '../../shared/ui/confirm-save-dialog.component';

export interface NavigationChange {
  kind: 'added' | 'removed' | 'moved' | 'route';
  id: MenuKey;
  from?: string;
  to?: string;
}

/** SCR-ADM-04: system parameters plus per-role navigation, with confirm-save dialogs. */
@Component({
  selector: 'app-sidebar-settings',
  imports: [
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    RouterLink,
    CdkDropList,
    CdkDrag,
    CdkDragHandle,
    ConfirmSaveDialogComponent,
  ],
  templateUrl: './sidebar-settings.component.html',
  styleUrls: [
    '../system-parameters/admin-config-shell.scss',
    './sidebar-settings.component.scss',
    './sidebar-settings.component.part2.scss',
    './sidebar-settings.component.part3.scss',
    './diff-table.scss',
  ],
})
export class SidebarSettingsComponent extends LocalizedComponent {
  readonly navigation = inject(NavigationService);
  private readonly api = inject(SidebarConfigurationService);
  private readonly roleApi = inject(RolePermissionService);
  private readonly router = inject(Router);
  private readonly routeState = inject(RouteStateService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private highlightTimer: ReturnType<typeof setTimeout> | null = null;
  readonly selectedRole = signal<WorkspaceRole>('employee');
  readonly configurations = signal<SidebarConfiguration[]>([]);
  readonly roles = signal<RoleOption[]>([]);
  readonly grantedPermissions = signal<ReadonlySet<string> | null>(null);
  readonly highlightedItem = signal<MenuKey | null>(null);
  readonly draft = signal<MenuKey[]>([]);
  readonly draftRoutes = signal<Partial<Record<MenuKey, string>>>({});
  readonly search = signal('');
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly confirming = signal(false);
  readonly error = signal<'loadFailed' | 'saveFailed' | 'conflict' | null>(null);
  readonly saved = signal(false);
  readonly dirty = computed(
    () =>
      JSON.stringify(this.draft()) !== JSON.stringify(this.current()?.itemIds ?? []) ||
      JSON.stringify(this.draftRoutes()) !== JSON.stringify(this.current()?.routes ?? {}),
  );
  readonly preview = computed(() => this.navigation.buildItems(this.draft(), this.draftRoutes()));
  readonly available = computed(() =>
    this.navigation.catalog.flatMap((item) => [item, ...(item.children ?? [])]),
  );
  readonly visibleItems = computed(() => {
    const keyword = this.search().trim().toLocaleLowerCase();
    return keyword
      ? this.available().filter((item) =>
          this.localization.menu[item.id].toLocaleLowerCase().includes(keyword),
        )
      : this.available();
  });
  /** What the admin changed since the last load/save, in display order. */
  readonly changes = computed<NavigationChange[]>(() => {
    const before = this.current()?.itemIds ?? [];
    const after = this.draft();
    const kept = (ids: MenuKey[], other: MenuKey[]) => ids.filter((id) => other.includes(id));
    const keptBefore = kept(before, after);
    const keptAfter = kept(after, before);
    return [
      ...after
        .filter((id) => !before.includes(id))
        .map((id): NavigationChange => ({ kind: 'added', id })),
      ...before
        .filter((id) => !after.includes(id))
        .map((id): NavigationChange => ({ kind: 'removed', id })),
      ...keptAfter
        .filter((id, index) => keptBefore.indexOf(id) !== index)
        .map((id): NavigationChange => ({
          kind: 'moved',
          id,
          from: String(keptBefore.indexOf(id) + 1),
          to: String(keptAfter.indexOf(id) + 1),
        })),
      ...keptAfter
        .filter((id) => this.routeFor(id) !== this.savedRoute(id))
        .map((id): NavigationChange => ({
          kind: 'route',
          id,
          from: this.savedRoute(id),
          to: this.routeFor(id),
        })),
    ];
  });
  readonly canSave = computed(() => this.dirty() && !this.saving());

  constructor() {
    super();
    const requested = this.routeState.value('role');
    const initialRole = this.navigation.workspaceRoles.find((role) => role === requested);
    if (initialRole) this.selectedRole.set(initialRole);
    const requestedItem = this.routeState.value('highlightItem');
    const validItem = this.available().find((item) => item.id === requestedItem)?.id ?? null;
    if (validItem) this.setHighlightedItem(validItem);
    this.destroyRef.onDestroy(() => {
      if (this.highlightTimer) clearTimeout(this.highlightTimer);
    });
    this.load();
    this.loadRoles();
  }

  isChild(id: MenuKey): boolean {
    return this.navigation.catalog.some((item) => item.children?.some((child) => child.id === id));
  }

  private current() {
    return this.configurations().find((config) => config.role === this.selectedRole());
  }

  private catalogRoute(id: MenuKey): string {
    return this.available().find((item) => item.id === id)?.route ?? '';
  }

  private savedRoute(id: MenuKey): string {
    return this.current()?.routes?.[id] ?? this.catalogRoute(id);
  }

  load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.api.all().subscribe({
      next: (configs) => {
        this.configurations.set(configs);
        this.draft.set([...(this.current()?.itemIds ?? [])]);
        this.draftRoutes.set({ ...(this.current()?.routes ?? {}) });
        this.loading.set(false);
        this.scrollToHighlighted();
      },
      error: () => {
        this.error.set('loadFailed');
        this.loading.set(false);
      },
    });
  }

  selectRole(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    const role = this.navigation.workspaceRoles.find((role) => role === value);
    if (!role) return;
    if (this.dirty() && !window.confirm(this.localization.sidebarSettings.discardConfirm)) {
      (event.target as HTMLSelectElement).value = this.selectedRole();
      return;
    }
    this.selectedRole.set(role);
    this.highlightedItem.set(null);
    this.draft.set([...(this.current()?.itemIds ?? [])]);
    this.draftRoutes.set({ ...(this.current()?.routes ?? {}) });
    this.error.set(null);
    this.saved.set(false);
    this.loadRolePermissions(role);
  }

  openPermissions(keyword?: string): void {
    const roleCode = roleCodeForWorkspace(this.selectedRole());
    const role = this.roles().find((r) => r.code.toUpperCase() === roleCode.toUpperCase());
    if (this.dirty() && !window.confirm(this.localization.sidebarSettings.discardConfirm)) {
      return;
    }
    this.router.navigate(['/role-permissions'], {
      state: {
        ...(role ? { roleId: role.id } : { roleCode }),
        ...(keyword ? { keyword } : {}),
      },
    });
  }

  missingPermissionCodes(id: MenuKey): string[] {
    const granted = this.grantedPermissions();
    if (!granted) return [];
    const item = this.findItem(id);
    if (!item?.permission) return [];
    const required = [item.permission].flat().map((code) => code.toUpperCase());
    return required.some((code) => granted.has(code)) ? [] : required;
  }

  missingPermissionHint(id: MenuKey): string {
    const missing = this.missingPermissionCodes(id);
    if (!missing.length) return '';
    const labels = missing
      .map((code) => {
        const key = `permissionMatrix.permissionNames.${code}`;
        const translated = this.i18n.translate(key);
        return translated === key ? code : `${translated} (${code})`;
      })
      .join(' / ');
    return this.i18n.translate('sidebarSettings.missingPermissionTooltip', { permissions: labels });
  }

  private findItem(id: MenuKey): NavigationItem | undefined {
    return this.available().find((item) => item.id === id);
  }

  private setHighlightedItem(id: MenuKey): void {
    this.highlightedItem.set(id);
    if (this.highlightTimer) clearTimeout(this.highlightTimer);
    this.highlightTimer = setTimeout(() => this.highlightedItem.set(null), 4000);
  }

  private scrollToHighlighted(): void {
    const id = this.highlightedItem();
    if (!id) return;
    setTimeout(() => {
      const target = this.host.nativeElement.querySelector<HTMLElement>('.is-highlighted');
      target?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    }, 0);
  }

  private loadRoles(): void {
    this.roleApi
      .roles()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (roles) => {
          this.roles.set(roles);
          this.loadRolePermissions(this.selectedRole());
        },
        error: () => {
          this.grantedPermissions.set(null);
        },
      });
  }

  private loadRolePermissions(workspace: WorkspaceRole): void {
    const roleCode = roleCodeForWorkspace(workspace);
    const role = this.roles().find((r) => r.code.toUpperCase() === roleCode.toUpperCase());
    if (!role) {
      this.grantedPermissions.set(null);
      return;
    }
    this.grantedPermissions.set(null);
    this.roleApi
      .matrix(role.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (matrix) => {
          if (this.selectedRole() !== workspace) return;
          const granted = new Set<string>();
          for (const module of matrix.modules) {
            for (const item of module.permissions) {
              if (item.scope !== null) granted.add(item.code.toUpperCase());
            }
          }
          this.grantedPermissions.set(granted);
        },
        error: () => {
          if (this.selectedRole() === workspace) this.grantedPermissions.set(null);
        },
      });
  }

  required(id: MenuKey): boolean {
    return id === 'overview' || (id === 'systemConfiguration' && this.selectedRole() === 'admin');
  }

  toggle(id: MenuKey): void {
    if (this.required(id)) return;
    this.saved.set(false);
    this.error.set(null);
    this.draft.update((ids) => {
      if (ids.includes(id)) {
        const children = this.navigation.catalog.find((item) => item.id === id)?.children ?? [];
        return ids.filter((key) => key !== id && !children.some((child) => child.id === key));
      }
      const parent = this.navigation.catalog.find((item) =>
        item.children?.some((child) => child.id === id),
      );
      return [...ids, ...(parent && !ids.includes(parent.id) ? [parent.id] : []), id];
    });
    this.draftRoutes.update((routes) =>
      Object.fromEntries(
        Object.entries(routes).filter(([key]) => this.draft().some((id) => id === key)),
      ),
    );
  }

  move(id: MenuKey, direction: number): void {
    this.draft.update((ids) => {
      const index = ids.indexOf(id);
      const target = index + direction;
      if (target < 0 || target >= ids.length) return ids;
      const next = [...ids];
      [next[index], next[target]] = [next[target], next[index]];
      return next;
    });
    this.saved.set(false);
  }

  drop(event: CdkDragDrop<MenuKey[]>): void {
    if (this.saving()) return;
    this.draft.update((ids) => {
      const next = [...ids];
      moveItemInArray(next, event.previousIndex, event.currentIndex);
      return next;
    });
    this.saved.set(false);
  }

  routeFor(id: MenuKey): string {
    return this.draftRoutes()[id] ?? this.catalogRoute(id);
  }

  setRoute(id: MenuKey, event: Event): void {
    const input = event.target as HTMLSelectElement;
    const route = input.value.trim();
    if (id === 'organization' || (id === 'systemConfiguration' && this.selectedRole() === 'admin'))
      return;
    if (
      (route && !this.navigation.routeOptions.includes(route)) ||
      (this.navigation.adminOnlyRoutes.includes(route) && this.selectedRole() !== 'admin')
    ) {
      input.value = this.routeFor(id);
      return;
    }
    input.value = route;
    this.draftRoutes.update((routes) => ({ ...routes, [id]: route }));
    this.saved.set(false);
  }

  restoreDefaults(): void {
    this.draftRoutes.set({});
    const defaults = ROLE_MENUS[this.selectedRole()];
    this.draft.set(
      defaults.flatMap((id) => [
        id,
        ...(this.navigation.catalog
          .find((item) => item.id === id)
          ?.children?.map((child) => child.id) ?? []),
      ]),
    );
    this.saved.set(false);
  }

  cancel(): void {
    this.draft.set([...(this.current()?.itemIds ?? [])]);
    this.draftRoutes.set({ ...(this.current()?.routes ?? {}) });
    this.error.set(null);
    this.saved.set(false);
    this.confirming.set(false);
  }

  /** Title-bar "Lưu": opens the confirm dialog. */
  requestSave(): void {
    if (this.canSave()) this.confirming.set(true);
  }

  closeConfirm(): void {
    if (!this.saving()) this.confirming.set(false);
  }

  unsavedTitle(): string {
    return this.i18n.translate('sidebarSettings.unsavedTitle', {
      count: this.changes().length,
      role: this.localization.workspaceRoles[this.selectedRole()],
    });
  }

  /** "Mới" or "5 → 4" badge shown next to an item in the order list. */
  badge(id: MenuKey): string | null {
    const change = this.changes().find((candidate) => candidate.id === id);
    if (change?.kind === 'added') return this.localization.sidebarSettings.badgeNew;
    return change?.kind === 'moved' ? `${change.from} → ${change.to}` : null;
  }

  changeLabel(change: NavigationChange): string {
    const t = this.localization.sidebarSettings;
    return {
      added: t.changeAdded,
      removed: t.changeRemoved,
      moved: t.changeMoved,
      route: t.changeRoute,
    }[change.kind];
  }

  changeDetail(change: NavigationChange): string {
    const t = this.localization.sidebarSettings;
    const item = this.localization.menu[change.id];
    const route = (value?: string) => value || t.noRoute;
    switch (change.kind) {
      case 'added':
        return this.i18n.translate(
          this.routeFor(change.id)
            ? 'sidebarSettings.changeAddedDetail'
            : 'sidebarSettings.changeAddedNoRoute',
          { item },
        );
      case 'removed':
        return item;
      case 'moved':
        return this.i18n.translate('sidebarSettings.changeMovedDetail', {
          item,
          from: change.from ?? '',
          to: change.to ?? '',
        });
      default:
        return this.i18n.translate('sidebarSettings.changeRouteDetail', {
          item,
          from: route(change.from),
          to: route(change.to),
        });
    }
  }

  save(): void {
    const current = this.current();
    if (!current || this.saving() || !this.dirty()) return;
    this.saving.set(true);
    this.error.set(null);
    this.saved.set(false);
    this.api.save({ ...current, itemIds: this.draft(), routes: this.draftRoutes() }).subscribe({
      next: (config) => {
        this.configurations.update((configs) =>
          configs.map((candidate) => (candidate.role === config.role ? config : candidate)),
        );
        this.draft.set([...config.itemIds]);
        this.draftRoutes.set({ ...(config.routes ?? {}) });
        this.saved.set(true);
        this.saving.set(false);
        this.confirming.set(false);
        this.navigation.reload();
      },
      error: (error: HttpErrorResponse) => {
        this.error.set(error.status === 409 ? 'conflict' : 'saveFailed');
        this.saving.set(false);
        this.confirming.set(false);
      },
    });
  }
}
