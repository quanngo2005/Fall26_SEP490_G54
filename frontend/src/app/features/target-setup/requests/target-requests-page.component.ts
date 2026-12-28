import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { catchError, distinctUntilChanged, of, switchMap, throwError } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { DepartmentService } from '../../../core/department.service';
import { NotificationService } from '../../../core/notification.service';
import { fetchAllPages } from '../../../core/period.utils';
import {
  TargetChangeRequest,
  TargetChangeRequestDetail,
  TargetChangeStatus,
} from '../../../core/target-change.models';
import { TargetChangeService } from '../../../core/target-change.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { ActionIconComponent, UiSelectComponent } from '../../../shared/ui';
import { ChangeText } from '../adjust/change-text';
import { RequestIconComponent } from '../adjust/request-badges.component';
import { PlanTabsComponent } from './plan-tabs.component';
import { RequestAnswer, RequestDetailComponent } from './request-detail.component';

const NO_BRANCH = 'NO_BRANCH';
type Shown = Exclude<TargetChangeStatus, 'WITHDRAWN'>;

/**
 * The changes of employee targets the branch manager has to approve (`/target-setup/requests`, contract "Change
 * requests"): the requests of every department on the left, what the picked one does and the answer on the right.
 */
@Component({
  selector: 'app-target-requests-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    ActionIconComponent,
    PlanTabsComponent,
    RequestDetailComponent,
    RequestIconComponent,
    UiSelectComponent,
  ],
  templateUrl: './target-requests-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../plan/target-plan-page.component.scss',
    './target-requests-page.component.scss',
    '../plan/plan-segments.scss',
    '../plan-buttons.scss',
  ],
})
export class TargetRequestsPageComponent extends ChangeText implements OnInit {
  private readonly api = inject(TargetChangeService);
  private readonly departmentApi = inject(DepartmentService);
  private readonly notifications = inject(NotificationService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly branchId = signal<string | null>(null);
  protected readonly requests = signal<TargetChangeRequest[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly busy = signal(false);
  protected readonly message = signal<{ kind: 'ok' | 'error'; text: string } | null>(null);

  protected readonly status = signal<Shown>('PENDING');
  protected readonly department = signal('');
  protected readonly kind = signal('');
  private readonly picked = signal<string | null>(null);
  /** Goes up to load the picked request again. */
  private readonly attempt = signal(0);
  protected readonly detail = signal<TargetChangeRequestDetail | null>(null);
  protected readonly detailFailed = signal(false);

  protected readonly counts = computed(() => {
    const of = (status: Shown) => (this.requests() ?? []).filter((r) => r.status === status).length;
    return {
      PENDING: of('PENDING'),
      APPROVED: of('APPROVED'),
      REJECTED: of('REJECTED'),
      EXPIRED: of('EXPIRED'),
    };
  });
  /** What nobody answered in time only shows when there is any. */
  protected readonly statuses = computed<Shown[]>(() => [
    'PENDING',
    'APPROVED',
    'REJECTED',
    ...(this.counts().EXPIRED ? (['EXPIRED'] as const) : []),
  ]);
  protected readonly departments = computed(() => {
    const names = new Map((this.requests() ?? []).map((r) => [r.departmentId, r.departmentName]));
    return [
      { value: '', label: this.words.all },
      ...[...names].map(([value, label]) => ({ value, label })),
    ];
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
  protected readonly shown = computed(() =>
    (this.requests() ?? []).filter(
      (r) =>
        r.status === this.status() &&
        (!this.department() || r.departmentId === this.department()) &&
        (!this.kind() || r.kind === this.kind()),
    ),
  );
  /** The picked request while the filters show it, else the first one. */
  protected readonly current = computed(
    () => this.shown().find((r) => r.id === this.picked()) ?? this.shown()[0] ?? null,
  );

  constructor() {
    super();
    toObservable(computed(() => `${this.current()?.id ?? ''}|${this.attempt()}`))
      .pipe(
        distinctUntilChanged(),
        switchMap((key) => {
          const id = key.split('|')[0];
          this.detailFailed.set(false);
          if (this.detail()?.request.id !== id) {
            this.detail.set(null);
          }
          return id
            ? this.api.detail(id).pipe(
                catchError(() => {
                  this.detailFailed.set(true);
                  return of(null);
                }),
              )
            : of(null);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((detail) => this.detail.set(detail));
  }

  ngOnInit(): void {
    this.start();
    this.notifications.targetChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refresh());
  }

  protected start(): void {
    this.failed.set(false);
    this.noAccess.set(false);
    fetchAllPages((page, pageSize) => this.departmentApi.list({ page, pageSize }))
      .pipe(
        switchMap((departments) => {
          const branchId = departments.find((d) => d.levelType === 'BRANCH')?.id ?? null;
          this.branchId.set(branchId);
          return branchId ? this.api.received(branchId) : throwError(() => new Error(NO_BRANCH));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (requests) => this.requests.set(requests),
        error: (error: unknown) => {
          this.noAccess.set(
            (error instanceof Error && error.message === NO_BRANCH) ||
              (error instanceof HttpErrorResponse &&
                (error.status === 403 || error.status === 404)),
          );
          this.failed.set(true);
        },
      });
  }

  private refresh(): void {
    const branchId = this.branchId();
    if (branchId) {
      this.api
        .received(branchId)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({ next: (requests) => this.requests.set(requests), error: () => undefined });
    }
  }

  protected setStatus(status: Shown): void {
    this.status.set(status);
    this.message.set(null);
  }

  protected open(id: string): void {
    this.picked.set(id);
    this.message.set(null);
    this.attempt.update((n) => n + 1);
  }

  protected answer(request: TargetChangeRequest, answer: RequestAnswer): void {
    if (this.busy()) {
      return;
    }
    const { detail } = this.words;
    this.busy.set(true);
    this.message.set(null);
    this.api
      .decide(request.id, answer.approve ? 'approve' : 'reject', answer.note)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (decided) => {
          this.busy.set(false);
          this.requests.update((list) =>
            (list ?? []).map((r) => (r.id === decided.id ? decided : r)),
          );
          this.message.set({
            kind: 'ok',
            text: (answer.approve ? detail.approved : detail.rejected).replace(
              '{kpi}',
              request.kpiName,
            ),
          });
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const body =
            error instanceof HttpErrorResponse
              ? (error.error as ApiResponse<unknown> | null)
              : null;
          this.message.set({
            kind: 'error',
            text: detail.failed.replace('{message}', body?.message ?? ''),
          });
          // answered elsewhere, or the numbers moved on
          this.refresh();
          this.attempt.update((n) => n + 1);
        },
      });
  }
}
