import {
  Component,
  computed,
  DestroyRef,
  effect,
  HostListener,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { AuditAction, AuditLogDetail } from '../../../core/audit-log.models';
import { AuditLogService } from '../../../core/audit-log.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { StatusBadgeComponent, StatusBadgeTone } from '../../../shared/ui';

const DATE_TIME = 'DD/MM/YYYY HH:mm:ss';

interface ChangeRow {
  column: string;
  oldValue: string;
  newValue: string;
}

/** Side detail drawer for inspecting a single audit log directly from the Admin Dashboard. */
@Component({
  selector: 'app-admin-audit-detail-drawer',
  imports: [RouterLink, StatusBadgeComponent],
  templateUrl: './admin-audit-detail-drawer.component.html',
  styleUrls: ['../../../shared/ui/drawer.scss', './admin-audit-detail-drawer.component.scss'],
})
export class AdminAuditDetailDrawerComponent extends LocalizedComponent {
  private readonly api = inject(AuditLogService);
  private readonly destroyRef = inject(DestroyRef);
  private request?: Subscription;

  readonly logId = input<string | null>(null);
  readonly closed = output<void>();

  protected readonly detail = signal<AuditLogDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<'loadFailed' | 'notFound' | null>(null);

  protected readonly changeRows = computed<ChangeRow[]>(() => {
    const detail = this.detail();
    if (!detail) return [];
    const oldValues = detail.oldValues ?? {};
    const newValues = detail.newValues ?? {};
    const columns =
      detail.changedColumns && detail.changedColumns.length > 0
        ? detail.changedColumns
        : [...new Set([...Object.keys(oldValues), ...Object.keys(newValues)])];
    return columns.map((column) => ({
      column,
      oldValue: this.valueText(oldValues[column]),
      newValue: this.valueText(newValues[column]),
    }));
  });

  constructor() {
    super();
    this.destroyRef.onDestroy(() => this.request?.unsubscribe());
    effect(() => {
      const id = this.logId();
      this.request?.unsubscribe();
      this.detail.set(null);
      this.error.set(null);
      if (!id) {
        this.loading.set(false);
        return;
      }
      this.loading.set(true);
      this.request = this.api
        .get(id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (result) => {
            this.detail.set(result);
            this.loading.set(false);
          },
          error: (err: { status?: number }) => {
            this.error.set(err?.status === 404 ? 'notFound' : 'loadFailed');
            this.loading.set(false);
          },
        });
    });
  }

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.logId()) return;
    this.closed.emit();
  }

  protected actionLabel(action: string): string {
    return this.localization.auditLog.actions[action as AuditAction] ?? action;
  }

  protected actionTone(action: string): StatusBadgeTone {
    switch (action) {
      case 'Create':
        return 'success';
      case 'Update':
        return 'info';
      case 'Delete':
      case 'SoftDelete':
        return 'danger';
      default:
        return 'neutral';
    }
  }

  protected time(value: string | null | undefined): string {
    return this.i18n.formatDate(value, DATE_TIME);
  }

  protected actorLabel(name: string | null): string {
    return name ?? this.localization.auditLog.system;
  }

  protected auditQueryParams(log: AuditLogDetail): Record<string, string> {
    return {
      entityName: log.entityName,
      entityId: log.entityId,
    };
  }

  private valueText(value: unknown): string {
    if (value === undefined || value === null) return this.localization.auditLog.noValue;
    return typeof value === 'string' ? value : JSON.stringify(value);
  }
}
