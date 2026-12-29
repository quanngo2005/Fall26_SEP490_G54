import { Component, computed, ElementRef, HostListener, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  notificationLink,
  NotificationItem,
  relativeTimeParts,
} from '../../core/notification.models';
import { NotificationService } from '../../core/notification.service';
import { LayoutIconComponent } from './layout-icon.component';

type BellTab = 'all' | 'unread';

/** Header bell: unread badge and a dropdown with the latest notifications (SCR-NTF-01). */
@Component({
  selector: 'app-notification-bell',
  imports: [RouterLink, LayoutIconComponent],
  templateUrl: './notification-bell.component.html',
  styleUrls: ['./notification-bell.component.scss', './notification-bell.component.part2.scss'],
})
export class NotificationBellComponent extends LocalizedComponent {
  protected readonly notifications = inject(NotificationService);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly open = signal(false);
  readonly tab = signal<BellTab>('all');

  readonly visibleItems = computed(() => {
    const list = this.notifications.recent();
    return this.tab() === 'unread' ? list.filter((item) => !item.isRead) : list;
  });

  get badgeText(): string {
    const count = this.notifications.unreadCount();
    return count > 99 ? '99+' : String(count);
  }

  get bellLabel(): string {
    return this.i18n.translate('notificationCenter.bellLabel', {
      count: this.notifications.unreadCount(),
    });
  }

  toggle(): void {
    const next = !this.open();
    this.open.set(next);
    if (next) {
      this.tab.set(this.notifications.unreadCount() > 0 ? 'unread' : 'all');
      this.notifications.refreshSummary();
    }
  }

  selectTab(next: BellTab): void {
    this.tab.set(next);
  }

  retry(): void {
    this.notifications.refreshSummary();
  }

  @HostListener('document:click', ['$event'])
  closeOnOutsideClick(event: Event): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node))
      this.open.set(false);
  }

  @HostListener('document:keydown.escape')
  close(): void {
    this.open.set(false);
  }

  typeLabel(item: NotificationItem): string {
    return this.localization.notificationCenter.types[item.type] ?? item.type;
  }

  time(item: NotificationItem): string {
    const parts = relativeTimeParts(item.createdAt);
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
    return this.i18n.formatDate(item.createdAt, 'DD/MM HH:mm');
  }

  exactTime(item: NotificationItem): string {
    return this.i18n.formatDate(item.createdAt, 'DD/MM/YYYY HH:mm');
  }

  markAll(): void {
    this.notifications
      .markAllRead()
      .subscribe({ error: () => this.notifications.refreshSummary() });
  }

  openItem(item: NotificationItem): void {
    this.open.set(false);
    if (!item.isRead) this.notifications.markRead(item).subscribe({ error: () => undefined });
    const link = notificationLink(item, this.auth.currentUser()?.permissions);
    if (link) void this.router.navigate(link.commands, { state: link.state });
    else void this.router.navigate(['/notifications']);
  }
}
