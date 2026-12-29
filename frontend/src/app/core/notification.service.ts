import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import type { HubConnection } from '@microsoft/signalr';
import { firstValueFrom, map, Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ApiResponse } from './api-response.model';
import { AuthService } from './auth.service';
import {
  NotificationItem,
  NotificationQuery,
  NotificationRecipientOption,
  SendNotificationRequest,
} from './notification.models';
import { PagedResult } from './paged-result.model';

const RECENT_LIMIT = 8;
const TOAST_LIMIT = 3;
const TOAST_MS = 8000;
const TOAST_RESUME_MIN_MS = 1500;
const RETRY_MS = 15000;
const SEEN_LIMIT = 200;

interface ToastTimerState {
  handle: ReturnType<typeof setTimeout> | null;
  startedAt: number;
  remainingMs: number;
}

/**
 * Notification inbox (REST) plus the live push channel (SignalR `/hubs/notifications`). The channel is opened while
 * someone is signed in and closed at sign-out; a notification is always stored first, so a missed push is never lost.
 */
@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly url = `${environment.apiUrl}/notifications`;
  private connection: HubConnection | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | undefined;
  private readonly toastTimers = new Map<string, ToastTimerState>();
  private readonly seenIds = new Set<string>();
  private session = 0;

  readonly unreadCount = signal(0);
  /** Newest notifications for the bell dropdown. */
  readonly recent = signal<NotificationItem[]>([]);
  readonly recentLoading = signal(false);
  readonly recentFailed = signal(false);
  /** Important notifications that just arrived, shown as pop-ups. */
  readonly toasts = signal<NotificationItem[]>([]);
  /** Count of important notifications pushed out of the 3-toast stack while still active. */
  readonly overflowToastCount = signal(0);
  /** Bumps on every live notification so open lists know to refresh. */
  readonly arrivals = signal(0);
  /** Latest item marked read (from bell, toast, or list) so open views stay synchronized. */
  readonly lastRead = signal<NotificationItem | null>(null);
  /** Bumps whenever markAllRead succeeds so open views clear unread badges immediately. */
  readonly allReadVersion = signal(0);

  list(query: NotificationQuery): Observable<PagedResult<NotificationItem>> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== undefined && value !== null && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return this.http
      .get<ApiResponse<PagedResult<NotificationItem>>>(this.url, { params })
      .pipe(map((response) => this.unwrap(response)));
  }

  fetchUnreadCount(): Observable<number> {
    return this.http
      .get<ApiResponse<{ count: number }>>(`${this.url}/unread-count`)
      .pipe(map((response) => this.unwrap(response).count));
  }

  /** Marks one notification read and keeps the bell in step. */
  markRead(item: NotificationItem): Observable<NotificationItem> {
    return this.http
      .post<ApiResponse<NotificationItem>>(`${this.url}/${encodeURIComponent(item.id)}/read`, {})
      .pipe(
        map((response) => this.unwrap(response)),
        map((updated) => {
          this.applyRead(updated, !item.isRead);
          return updated;
        }),
      );
  }

  markAllRead(): Observable<number> {
    return this.http.post<ApiResponse<{ count: number }>>(`${this.url}/read-all`, {}).pipe(
      map((response) => this.unwrap(response).count),
      map((changed) => {
        const readAt = new Date().toISOString();
        this.unreadCount.set(0);
        this.recent.update((items) =>
          items.map((i) => ({ ...i, isRead: true, readAt: i.readAt ?? readAt })),
        );
        this.allReadVersion.update((v) => v + 1);
        return changed;
      }),
    );
  }

  recipients(): Observable<NotificationRecipientOption[]> {
    return this.http
      .get<ApiResponse<NotificationRecipientOption[]>>(`${this.url}/recipients`)
      .pipe(map((response) => this.unwrap(response)));
  }

  send(request: SendNotificationRequest): Observable<number> {
    return this.http
      .post<ApiResponse<{ recipientCount: number }>>(this.url, request)
      .pipe(map((response) => this.unwrap(response).recipientCount));
  }

  /** Reloads the unread total and the dropdown list. */
  refreshSummary(): void {
    const session = this.session;
    this.recentLoading.set(true);
    this.recentFailed.set(false);
    this.fetchUnreadCount().subscribe({
      next: (count) => session === this.session && this.unreadCount.set(count),
      error: () => session === this.session && this.recentFailed.set(true),
    });
    this.list({ page: 1, pageSize: RECENT_LIMIT }).subscribe({
      next: (page) => {
        if (session !== this.session) return;
        this.recent.set(page.items);
        this.recentLoading.set(false);
      },
      error: () => {
        if (session !== this.session) return;
        this.recentFailed.set(true);
        this.recentLoading.set(false);
      },
    });
  }

  dismissToast(id: string): void {
    this.clearToastTimer(id);
    this.toasts.update((items) => items.filter((item) => item.id !== id));
    if (this.toasts().length === 0) this.overflowToastCount.set(0);
  }

  pauseToast(id: string): void {
    const state = this.toastTimers.get(id);
    if (!state || state.handle === null) return;
    clearTimeout(state.handle);
    const elapsed = Date.now() - state.startedAt;
    state.handle = null;
    state.remainingMs = Math.max(TOAST_RESUME_MIN_MS, state.remainingMs - elapsed);
  }

  resumeToast(id: string): void {
    const state = this.toastTimers.get(id);
    if (!state || state.handle !== null) return;
    state.startedAt = Date.now();
    state.handle = setTimeout(() => this.dismissToast(id), state.remainingMs);
  }

  clearOverflowToasts(): void {
    this.overflowToastCount.set(0);
  }

  /** Applies a notification pushed over SignalR. */
  receive(item: NotificationItem): void {
    if (this.seenIds.has(item.id) || this.recent().some((existing) => existing.id === item.id)) {
      return;
    }
    this.rememberSeen(item.id);
    this.recent.update((items) => [item, ...items].slice(0, RECENT_LIMIT));
    if (!item.isRead) this.unreadCount.update((count) => count + 1);
    this.arrivals.update((value) => value + 1);
    if (item.severity === 'IMPORTANT') {
      const dropped = this.toasts().slice(TOAST_LIMIT - 1);
      if (dropped.length > 0) {
        this.overflowToastCount.update((count) => count + dropped.length);
        for (const old of dropped) this.clearToastTimer(old.id);
      }
      this.toasts.update((items) => [item, ...items].slice(0, TOAST_LIMIT));
      const handle = setTimeout(() => this.dismissToast(item.id), TOAST_MS);
      this.toastTimers.set(item.id, { handle, startedAt: Date.now(), remainingMs: TOAST_MS });
    }
  }

  private clearToastTimer(id: string): void {
    const state = this.toastTimers.get(id);
    if (state?.handle !== null && state?.handle !== undefined) {
      clearTimeout(state.handle);
    }
    this.toastTimers.delete(id);
  }

  private rememberSeen(id: string): void {
    if (this.seenIds.size >= SEEN_LIMIT) {
      const oldest = this.seenIds.values().next().value;
      if (oldest !== undefined) this.seenIds.delete(oldest);
    }
    this.seenIds.add(id);
  }

  private applyRead(updated: NotificationItem, changed: boolean): void {
    this.recent.update((items) => items.map((i) => (i.id === updated.id ? updated : i)));
    if (changed) this.unreadCount.update((count) => Math.max(0, count - 1));
    this.lastRead.set(updated);
  }

  /** Opens the live channel and loads the bell for the signed-in user (called once by the app shell). */
  activate(): void {
    this.deactivate();
    const session = ++this.session;
    this.refreshSummary();
    void this.connect(session);
  }

  /** Closes the live channel and forgets the previous user's notifications. */
  deactivate(): void {
    this.session++;
    clearTimeout(this.retryTimer);
    this.retryTimer = undefined;
    for (const state of this.toastTimers.values()) {
      if (state.handle !== null) clearTimeout(state.handle);
    }
    this.toastTimers.clear();
    this.seenIds.clear();
    const connection = this.connection;
    this.connection = null;
    if (connection) void connection.stop();
    this.unreadCount.set(0);
    this.recent.set([]);
    this.toasts.set([]);
    this.overflowToastCount.set(0);
    this.lastRead.set(null);
    this.recentFailed.set(false);
    this.recentLoading.set(false);
  }

  private async connect(session: number): Promise<void> {
    // Loaded on demand so the SignalR client stays out of the initial bundle.
    const { HubConnectionBuilder, HubConnectionState, LogLevel } =
      await import('@microsoft/signalr');
    if (session !== this.session) return;
    const connection = new HubConnectionBuilder()
      .withUrl(`${environment.apiUrl}/hubs/notifications`, {
        // Refreshes an expired access token first: the factory runs again on every automatic reconnect.
        accessTokenFactory: async () => {
          await firstValueFrom(this.auth.ensureAuthenticated());
          return this.auth.accessToken() ?? '';
        },
      })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.None)
      .build();
    connection.on('notification', (item: NotificationItem) => {
      if (session === this.session) this.receive(item);
    });
    connection.onreconnected(() => {
      if (session === this.session) this.refreshSummary();
    });
    connection.onclose(() => {
      if (session !== this.session) return;
      this.connection = null;
      this.scheduleRetry(session);
    });
    this.connection = connection;

    try {
      await connection.start();
    } catch {
      // The inbox still works over REST; try the live channel again later while this session lasts.
      if (session !== this.session) return;
      this.connection = null;
      this.scheduleRetry(session);
      return;
    }

    if (session !== this.session && connection.state !== HubConnectionState.Disconnected) {
      void connection.stop();
    }
  }

  private scheduleRetry(session: number): void {
    clearTimeout(this.retryTimer);
    this.retryTimer = setTimeout(() => {
      if (session === this.session) void this.connect(session);
    }, RETRY_MS);
  }

  private unwrap<T>(response: ApiResponse<T>): T {
    if (!response.success || response.data == null) {
      throw new Error(response.message ?? 'Invalid notification response');
    }
    return response.data;
  }
}
