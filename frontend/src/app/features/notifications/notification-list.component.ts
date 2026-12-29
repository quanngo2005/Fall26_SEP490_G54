import {
  Component,
  computed,
  DestroyRef,
  effect,
  HostListener,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  NOTIFICATION_TYPE_GROUPS,
  notificationLink,
  NotificationItem,
  NotificationQuery,
  NotificationSeverity,
  NotificationType,
  NotificationTypeGroup,
  notificationTypeGroup,
  notificationTypesInGroup,
  relativeTimeParts,
} from '../../core/notification.models';
import { NotificationService } from '../../core/notification.service';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import {
  SelectOption,
  StatusBadgeComponent,
  TablePaginationComponent,
  UiSelectComponent,
} from '../../shared/ui';

const PAGE_SIZE = 20;
const DATE_TIME = 'DD/MM/YYYY HH:mm';
const SEARCH_DEBOUNCE_MS = 300;

type ReadFilter = 'all' | 'unread' | 'read';
type QuickTab = 'all' | 'unread' | 'important' | 'custom';

/** SCR-NTF-01: the signed-in user's inbox with quick tabs, grouped filters, detail drawer, and mobile cards. Contract: docs/api/NOTIFICATION_CONTRACT.md. */
@Component({
  selector: 'app-notification-list',
  imports: [
    FormsModule,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
    UiSelectComponent,
  ],
  templateUrl: './notification-list.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/drawer.scss',
    './notification-list.component.scss',
    './notification-list.component.part2.scss',
  ],
})
export class NotificationListComponent extends LocalizedComponent {
  private readonly api = inject(NotificationService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private listRequest?: Subscription;
  private searchTimer?: ReturnType<typeof setTimeout>;

  readonly pageSize = PAGE_SIZE;

  readonly keyword = signal('');
  readonly readFilter = signal<ReadFilter>('all');
  readonly typeGroup = signal<NotificationTypeGroup | ''>('');
  readonly typeFilter = signal<NotificationType | ''>('');
  readonly severityFilter = signal<NotificationSeverity | ''>('');
  readonly page = signal(1);

  readonly items = signal<NotificationItem[]>([]);
  readonly totalCount = signal(0);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly markingAll = signal(false);
  readonly selected = signal<NotificationItem | null>(null);

  readonly canSend = computed(() =>
    (this.auth.currentUser()?.permissions ?? []).some(
      (code) => code.toUpperCase().replace(/[.:-]/g, '_') === 'NOTIFICATION_SEND',
    ),
  );
  readonly unreadCount = this.api.unreadCount;

  readonly activeQuickTab = computed<QuickTab>(() => {
    const read = this.readFilter();
    const sev = this.severityFilter();
    if (read === 'all' && sev === '') return 'all';
    if (read === 'unread' && sev === '') return 'unread';
    if (read === 'all' && sev === 'IMPORTANT') return 'important';
    return 'custom';
  });

  readonly readOptions = computed<SelectOption<ReadFilter>[]>(() => {
    const t = this.localization.notificationCenter;
    return [
      { value: 'all', label: t.filterAll },
      { value: 'unread', label: t.filterUnread },
      { value: 'read', label: t.filterRead },
    ];
  });

  readonly groupOptions = computed<SelectOption<NotificationTypeGroup | ''>[]>(() => {
    const t = this.localization.notificationCenter;
    return [
      { value: '', label: t.groupAll },
      ...NOTIFICATION_TYPE_GROUPS.map((group) => ({ value: group, label: t.groups[group] })),
    ];
  });

  readonly typeOptions = computed<SelectOption<NotificationType | ''>[]>(() => {
    const t = this.localization.notificationCenter;
    const group = this.typeGroup();
    const list = notificationTypesInGroup(group);
    return [
      { value: '', label: t.typeAll },
      ...list.map((type) => ({
        value: type,
        label: t.types[type],
        sublabel: group ? undefined : t.groups[notificationTypeGroup(type)],
      })),
    ];
  });

  readonly severityOptions = computed<SelectOption<NotificationSeverity | ''>[]>(() => {
    const t = this.localization.notificationCenter;
    return [
      { value: '', label: t.severityAll },
      { value: 'IMPORTANT', label: t.severities.IMPORTANT },
      { value: 'NORMAL', label: t.severities.NORMAL },
    ];
  });

  readonly hasFilters = computed(
    () =>
      !!this.keyword() ||
      this.readFilter() !== 'all' ||
      !!this.typeGroup() ||
      !!this.typeFilter() ||
      !!this.severityFilter(),
  );

  constructor() {
    super();
    this.destroyRef.onDestroy(() => {
      this.listRequest?.unsubscribe();
      clearTimeout(this.searchTimer);
    });
    this.load();
    // A live notification refreshes the first page so the list never lags behind the bell.
    effect(() => {
      const arrivals = this.api.arrivals();
      untracked(() => {
        if (this.page() === 1 && arrivals > 0) this.load();
      });
    });
    // Keep the table and drawer synchronized when a notification is read from the bell dropdown or a toast.
    effect(() => {
      const updated = this.api.lastRead();
      if (!updated) return;
      untracked(() => this.applyExternalRead(updated));
    });
    effect(() => {
      const version = this.api.allReadVersion();
      if (version === 0) return;
      untracked(() => {
        const readAt = new Date().toISOString();
        const current = this.selected();
        if (current && !current.isRead) {
          this.selected.set({ ...current, isRead: true, readAt: current.readAt ?? readAt });
        }
        if (this.readFilter() === 'unread') {
          this.items.set([]);
          this.totalCount.set(0);
        } else {
          this.items.update((rows) =>
            rows.map((row) => ({ ...row, isRead: true, readAt: row.readAt ?? readAt })),
          );
        }
      });
    });
  }

  selectQuickTab(tab: 'all' | 'unread' | 'important'): void {
    if (tab === 'all') {
      this.readFilter.set('all');
      this.severityFilter.set('');
    } else if (tab === 'unread') {
      this.readFilter.set('unread');
      this.severityFilter.set('');
    } else {
      this.readFilter.set('all');
      this.severityFilter.set('IMPORTANT');
    }
    this.applyFilters();
  }

  onKeywordChange(value: string): void {
    this.keyword.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.applyFilters(), SEARCH_DEBOUNCE_MS);
  }

  clearKeyword(): void {
    clearTimeout(this.searchTimer);
    this.keyword.set('');
    this.applyFilters();
  }

  onReadFilterChange(value: ReadFilter): void {
    this.readFilter.set(value);
    this.applyFilters();
  }

  onTypeGroupChange(group: NotificationTypeGroup | ''): void {
    this.typeGroup.set(group);
    const currentType = this.typeFilter();
    if (group && currentType && notificationTypeGroup(currentType) !== group) {
      this.typeFilter.set('');
      this.applyFilters();
    }
  }

  onTypeFilterChange(value: NotificationType | ''): void {
    this.typeFilter.set(value);
    if (value) this.typeGroup.set(notificationTypeGroup(value));
    this.applyFilters();
  }

  onSeverityFilterChange(value: NotificationSeverity | ''): void {
    this.severityFilter.set(value);
    this.applyFilters();
  }

  applyFilters(): void {
    clearTimeout(this.searchTimer);
    this.page.set(1);
    this.load();
  }

  clearFilters(): void {
    clearTimeout(this.searchTimer);
    this.keyword.set('');
    this.readFilter.set('all');
    this.typeGroup.set('');
    this.typeFilter.set('');
    this.severityFilter.set('');
    this.applyFilters();
  }

  goToPage(page: number): void {
    this.page.set(page);
    this.load();
  }

  load(): void {
    this.listRequest?.unsubscribe();
    this.loading.set(true);
    this.failed.set(false);
    this.listRequest = this.api
      .list(this.buildQuery())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.items.set(result.items);
          this.totalCount.set(result.totalCount);
          this.loading.set(false);
        },
        error: () => {
          this.items.set([]);
          this.totalCount.set(0);
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  inspect(item: NotificationItem): void {
    this.selected.set(item);
    if (!item.isRead) {
      this.api
        .markRead(item)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (updated) => this.applyExternalRead(updated),
          error: () => undefined,
        });
    }
  }

  @HostListener('document:keydown.escape')
  closeDrawer(): void {
    if (this.selected()) this.selected.set(null);
  }

  open(item: NotificationItem, event?: Event): void {
    event?.stopPropagation();
    const link = notificationLink(item, this.auth.currentUser()?.permissions);
    if (!item.isRead) {
      this.api
        .markRead(item)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (updated) => this.applyExternalRead(updated),
          error: () => undefined,
        });
    }
    if (link) {
      this.selected.set(null);
      void this.router.navigate(link.commands, { state: link.state });
    }
  }

  hasLink(item: NotificationItem): boolean {
    return notificationLink(item, this.auth.currentUser()?.permissions) !== null;
  }

  markAllRead(): void {
    this.markingAll.set(true);
    this.api
      .markAllRead()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.markingAll.set(false);
          this.load();
        },
        error: () => {
          this.markingAll.set(false);
          this.failed.set(true);
        },
      });
  }

  openSend(): void {
    void this.router.navigate(['/work-announcements'], { queryParams: { from: 'notifications' } });
  }

  typeLabel(type: NotificationType): string {
    return this.localization.notificationCenter.types[type] ?? type;
  }

  time(value: string): string {
    return this.i18n.formatDate(value, DATE_TIME);
  }

  relativeTime(value: string): string {
    const parts = relativeTimeParts(value);
    const r = this.localization.notificationCenter.relative;
    if (parts.kind === 'justNow') return r.justNow;
    if (parts.kind === 'minutes') {
      return this.i18n.translate('notificationCenter.relative.minutes', {
        count: parts.value ?? 1,
      });
    }
    if (parts.kind === 'hours') {
      return this.i18n.translate('notificationCenter.relative.hours', { count: parts.value ?? 1 });
    }
    if (parts.kind === 'yesterday') return r.yesterday;
    return this.i18n.formatDate(value, DATE_TIME);
  }

  private applyExternalRead(updated: NotificationItem): void {
    if (this.selected()?.id === updated.id) this.selected.set(updated);
    if (!this.items().some((row) => row.id === updated.id)) return;
    if (this.readFilter() === 'unread') {
      const remaining = this.items().filter((row) => row.id !== updated.id);
      this.items.set(remaining);
      this.totalCount.update((count) => Math.max(0, count - 1));
      if (remaining.length === 0 && this.totalCount() > 0) this.load();
      return;
    }
    this.items.update((rows) => rows.map((row) => (row.id === updated.id ? updated : row)));
  }

  private buildQuery(): NotificationQuery {
    const read = this.readFilter();
    return {
      page: this.page(),
      pageSize: PAGE_SIZE,
      keyword: this.keyword().trim(),
      type: this.typeFilter(),
      severity: this.severityFilter(),
      unread: read === 'unread' ? true : read === 'read' ? false : undefined,
    };
  }
}
