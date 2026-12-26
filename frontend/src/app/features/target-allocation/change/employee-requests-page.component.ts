import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { switchMap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { EmployeeService } from '../../../core/employee.service';
import { NotificationService } from '../../../core/notification.service';
import { TargetChangeRequest, TargetChangeStatus } from '../../../core/target-change.models';
import { TargetChangeService } from '../../../core/target-change.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { ActionIconComponent, UiSelectComponent } from '../../../shared/ui';
import { ChangeText } from '../../target-setup/adjust/change-text';
import {
  RequestIconComponent,
  RequestStatusComponent,
} from '../../target-setup/adjust/request-badges.component';
import { SecondaryTabsComponent } from './secondary-tabs.component';

/**
 * The requests a department sent to the branch manager (`/target-allocation/:year/requests`): where each one stands,
 * the answer, and taking back one that is still waiting.
 */
@Component({
  selector: 'app-employee-requests-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    RequestIconComponent,
    RequestStatusComponent,
    SecondaryTabsComponent,
    UiSelectComponent,
  ],
  templateUrl: './employee-requests-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../target-setup/plan/target-plan-page.component.scss',
    '../../target-setup/plan/plan-filters.component.scss',
    './employee-change-page.component.scss',
    './employee-requests-page.component.scss',
    '../../target-setup/plan/plan-segments.scss',
    '../../target-setup/plan-buttons.scss',
  ],
})
export class EmployeeRequestsPageComponent extends ChangeText implements OnInit {
  private readonly api = inject(TargetChangeService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly notifications = inject(NotificationService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = Number(this.route.snapshot.paramMap.get('year'));
  protected readonly department = signal('');
  protected readonly requests = signal<TargetChangeRequest[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);
  protected readonly query = signal('');
  protected readonly status = signal<'ALL' | TargetChangeStatus>('ALL');
  protected readonly kind = signal('');

  protected readonly statuses = computed(() => {
    const all = this.requests() ?? [];
    return (['ALL', 'PENDING', 'APPROVED', 'REJECTED'] as const).map((id) => ({
      id,
      n: id === 'ALL' ? all.length : all.filter((r) => r.status === id).length,
    }));
  });
  protected readonly kinds = computed(() => {
    const { kinds, ratio, all } = this.words;
    return [
      { value: '', label: all },
      { value: 'MONTH', label: kinds.MONTH },
      { value: 'RATIO', label: ratio },
      { value: 'SECONDARY', label: kinds.SECONDARY },
    ];
  });
  protected readonly rows = computed(() => {
    const q = this.query().trim().toLowerCase();
    return (this.requests() ?? []).filter(
      (r) =>
        (this.status() === 'ALL' || r.status === this.status()) &&
        (!this.kind() || r.kind === this.kind()) &&
        `${r.kpiName} ${r.kpiCode}`.toLowerCase().includes(q),
    );
  });

  ngOnInit(): void {
    // back from sending: what was sent is said once
    const notice = (history.state as { notice?: unknown } | null)?.notice;
    if (typeof notice === 'string') {
      this.message.set({ kind: 'ok', text: notice });
      history.replaceState({ ...(history.state as object), notice: undefined }, '');
    }
    this.load();
    this.notifications.targetChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
  }

  protected load(): void {
    this.failed.set(false);
    this.employeeApi
      .me()
      .pipe(
        switchMap((me) => {
          this.department.set(me.departmentName);
          return this.api.sent(me.departmentId);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (requests) => this.requests.set(requests),
        error: () => this.failed.set(true),
      });
  }

  /** "NV034 8 → 6", or what a secondary target grows by. */
  protected changeText(r: TargetChangeRequest): string {
    const changed = r.lines.filter((l) => l.from !== l.to);
    if (r.kind === 'SECONDARY') {
      const added = changed.reduce((sum, l) => sum + l.to - l.from, 0);
      return `${this.text.secondary} ${this.signed(added, r.unit)} ${this.unitOf(r)}`;
    }
    const shown = (v: number) => `${this.num(v, r.unit)}${r.unit === '%' ? '%' : ''}`;
    return (
      changed
        // each change stays on one line
        .map((l) => `${l.employeeCode} ${shown(l.from)} → ${shown(l.to)}`.replace(/ /g, '\u00a0'))
        .join(', ')
    );
  }

  protected withdraw(r: TargetChangeRequest): void {
    const question = this.words.withdrawConfirm
      .replace('{kpi}', r.kpiName)
      .replace('{period}', this.periodText(r.period, r.year).toLowerCase());
    if (!window.confirm(question)) {
      return;
    }
    this.busy.set(true);
    this.api
      .withdraw(r.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.message.set({ kind: 'ok', text: this.words.withdrawn.replace('{kpi}', r.kpiName) });
          this.load();
        },
        error: (error: HttpErrorResponse) => {
          this.busy.set(false);
          const body = error.error as ApiResponse<unknown> | null;
          this.message.set({
            kind: 'error',
            text: this.words.detail.failed.replace('{message}', body?.message ?? ''),
          });
          this.load();
        },
      });
  }

  protected go(path: number[]): void {
    void this.router.navigate(['/target-allocation', ...path]);
  }
}
