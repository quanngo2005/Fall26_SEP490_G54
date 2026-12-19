import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { catchError, EMPTY, finalize, forkJoin, of, Subject, switchMap, tap } from 'rxjs';
import { AppealDetail, AppealListItem, AppealStatus, AppealType } from '../../core/appeal.models';
import { AppealService } from '../../core/appeal.service';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import { EvaluationService } from '../../core/evaluation.service';
import { RouteStateService } from '../../core/route-state.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { AppDatePipe } from '../../shared/pipes';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import {
  SelectOption,
  StatusBadgeComponent,
  StatusBadgeTone,
  TablePaginationComponent,
  UiSelectComponent,
} from '../../shared/ui';
import { AppealCreateModalComponent } from './appeal-create-modal.component';
import {
  APPEAL_STATUS_TONE,
  APPEAL_TYPE_TONE,
  appealCode,
  appealErrorKey,
  appealSubject,
  FORWARDED_STATUSES,
  OPEN_STATUSES,
  RESOLVED_STATUSES,
} from './appeal-display';

type MineTab = 'ALL' | 'OPEN' | 'FORWARDED' | 'RESOLVED';

const TAB_STATUSES: Readonly<Record<MineTab, readonly AppealStatus[]>> = {
  ALL: [],
  OPEN: ['OPEN'],
  FORWARDED: FORWARDED_STATUSES,
  RESOLVED: RESOLVED_STATUSES,
};

@Component({
  selector: 'app-my-appeals',
  imports: [
    FormsModule,
    SidebarComponent,
    HeaderComponent,
    LayoutIconComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
    UiSelectComponent,
    AppDatePipe,
    AppealCreateModalComponent,
  ],
  templateUrl: './my-appeals.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/modal.scss',
    './my-appeals.component.scss',
  ],
})
export class MyAppealsComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(AppealService);
  private readonly evaluations = inject(EvaluationService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly routeState = inject(RouteStateService);
  private readonly reload = new Subject<void>();
  private readonly loadDetail = new Subject<string>();

  protected readonly activeTab = signal<MineTab>('ALL');
  protected readonly searchQuery = signal('');
  protected readonly periodFilter = signal('ALL');
  private readonly router = inject(Router);
  protected readonly typeFilter = signal<AppealType | 'ALL'>('ALL');
  protected readonly page = signal(1);

  protected readonly items = signal<AppealListItem[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly pageSize = signal(0);
  protected readonly counts = signal({ all: 0, open: 0, forwarded: 0, resolved: 0 });
  protected readonly periods = signal<EvaluationPeriodOption[]>([]);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);

  protected readonly selectedId = signal<string | null>(null);
  protected readonly detail = signal<AppealDetail | null>(null);
  protected readonly detailLoading = signal(false);
  protected readonly detailFailed = signal(false);
  protected readonly notice = signal<string | null>(null);
  protected readonly errorKey = signal<string | null>(null);

  protected readonly createModalOpen = signal(false);
  protected readonly createEvalId = signal<string | null>(null);
  protected readonly createType = signal<AppealType>('WORK');
  protected readonly createWorkId = signal<string | null>(null);
  protected readonly createRiskEventId = signal<string | null>(null);

  protected readonly selectedAppeal = computed<AppealListItem | null>(() => {
    const id = this.selectedId();
    const fromList = this.items().find((item) => item.id === id);
    if (fromList) return fromList;
    const loaded = this.detail();
    if (!loaded || loaded.id !== id) return null;
    return {
      id: loaded.id,
      performanceEvaluationId: loaded.performanceEvaluationId,
      evaluationPeriodId: loaded.evaluationPeriodId,
      evaluationPeriodName: loaded.evaluationPeriodName,
      appealType: loaded.appealType,
      workId: loaded.workId,
      workCode: loaded.workCode,
      workTitle: loaded.workTitle,
      riskEventId: loaded.riskEventId,
      riskEventCode: loaded.riskEvent?.code ?? null,
      riskEventType: loaded.riskEvent?.eventType ?? null,
      riskEventSeverity: loaded.riskEvent?.severity ?? null,
      employeeId: loaded.employeeId,
      employeeCode: loaded.employeeCode,
      employeeName: loaded.employeeName,
      status: loaded.status,
      filedAt: loaded.filedAt,
      forwardedAt: loaded.forwardedAt,
      decidedAt: loaded.decidedAt,
      submittedToHoAt: loaded.submittedToHoAt,
      updatedAt: loaded.updatedAt,
      jobPositionTitle: null,
      forwardedByEmployeeName: loaded.forwardedByEmployeeName,
      dmNote: loaded.dmNote,
      resolvedByEmployeeName: loaded.resolvedByEmployeeName,
      note: loaded.note,
    };
  });

  protected readonly filteredItems = computed(() => {
    const query = this.searchQuery().trim().toLowerCase();
    if (!query) return this.items();
    return this.items().filter((item) => {
      const text = `${appealCode(item.id)} ${appealSubject(item)}`.toLowerCase();
      return text.includes(query);
    });
  });

  protected readonly periodOptions = computed<SelectOption<string>[]>(() => [
    { value: 'ALL', label: this.localization.appeals.allPeriods },
    ...this.periods().map((p) => ({ value: p.id, label: p.code })),
  ]);

  protected readonly typeOptions = computed<SelectOption<AppealType | 'ALL'>[]>(() => [
    { value: 'ALL', label: this.localization.appeals.allTypes },
    { value: 'WORK', label: this.localization.appeals.type.WORK },
    { value: 'RISK_EVENT', label: this.localization.appeals.type.RISK_EVENT },
  ]);

  constructor() {
    super();
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.failed.set(false);
          const base = { scope: 'MINE' as const, ...this.baseFilter() };
          return forkJoin({
            list: this.api.list({
              ...base,
              status: TAB_STATUSES[this.activeTab()],
              page: this.page(),
            }),
            all: this.api.list({ ...base, pageSize: 1 }),
            open: this.api.list({ ...base, status: ['OPEN'], pageSize: 1 }),
            forwarded: this.api.list({ ...base, status: FORWARDED_STATUSES, pageSize: 1 }),
            resolved: this.api.list({ ...base, status: RESOLVED_STATUSES, pageSize: 1 }),
          }).pipe(
            tap(({ list, all, open, forwarded, resolved }) => {
              this.items.set(list.items);
              this.totalCount.set(list.totalCount);
              this.pageSize.set(list.pageSize);
              this.counts.set({
                all: all.totalCount,
                open: open.totalCount,
                forwarded: forwarded.totalCount,
                resolved: resolved.totalCount,
              });
            }),
            catchError(() => {
              this.failed.set(true);
              return EMPTY;
            }),
            finalize(() => this.loading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.loadDetail
      .pipe(
        switchMap((id) => {
          this.detail.set(null);
          this.detailLoading.set(true);
          this.detailFailed.set(false);
          return this.api.detail(id).pipe(
            tap((detail) => this.detail.set(detail)),
            catchError(() => {
              this.detailFailed.set(true);
              return EMPTY;
            }),
            finalize(() => this.detailLoading.set(false)),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();
  }

  ngOnInit(): void {
    this.evaluations
      .periods()
      .pipe(
        catchError(() => of([])),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((periods) => this.periods.set(periods));
    this.reload.next();

    const linked = this.routeState.value('appealId');
    if (linked) {
      this.selectedId.set(linked);
      this.loadDetail.next(linked);
    }

    const navState = (history.state ?? {}) as {
      openAppeal?: boolean;
      evaluationId?: string;
      appealType?: AppealType;
      workId?: string | null;
      riskEventId?: string | null;
    };
    if (navState.openAppeal && navState.evaluationId) {
      this.createEvalId.set(navState.evaluationId);
      this.createType.set(navState.appealType ?? 'WORK');
      this.createWorkId.set(navState.workId ?? null);
      this.createRiskEventId.set(navState.riskEventId ?? null);
      this.createModalOpen.set(true);
    }
  }

  protected onAppealCreated(): void {
    this.createModalOpen.set(false);
    this.notice.set(this.localization.myEvaluation.appealSuccess);
    this.reload.next();
  }

  protected openCreateModal(): void {
    this.errorKey.set(null);
    const existing = this.createEvalId();
    if (existing) {
      this.createType.set('WORK');
      this.createWorkId.set(null);
      this.createRiskEventId.set(null);
      this.createModalOpen.set(true);
      return;
    }

    const periodId =
      this.periodFilter() !== 'ALL' ? this.periodFilter() : (this.periods()[0]?.id ?? null);
    if (!periodId) {
      this.errorKey.set('appeals.errors.validation');
      return;
    }

    this.evaluations
      .getPersonalEvaluation(periodId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (evalData) => {
          if (!evalData.evaluationId) {
            this.errorKey.set('appeals.errors.invalidState');
            return;
          }
          this.createEvalId.set(evalData.evaluationId);
          this.createType.set('WORK');
          this.createWorkId.set(null);
          this.createRiskEventId.set(null);
          this.createModalOpen.set(true);
        },
        error: () => this.errorKey.set('appeals.errors.generic'),
      });
  }

  protected retry(): void {
    this.reload.next();
  }

  protected setTab(tab: MineTab): void {
    this.activeTab.set(tab);
    this.page.set(1);
    this.reload.next();
  }

  protected setPeriod(periodId: string): void {
    this.periodFilter.set(periodId);
    this.page.set(1);
    this.reload.next();
  }

  protected setType(type: AppealType | 'ALL'): void {
    this.typeFilter.set(type);
    this.page.set(1);
    this.reload.next();
  }

  protected goToPage(page: number): void {
    this.page.set(page);
    this.reload.next();
  }

  protected selectAppeal(item: AppealListItem): void {
    void this.router.navigate(['/appeals/detail'], { state: { appealId: item.id } });
  }

  protected closeDrawer(): void {
    this.selectedId.set(null);
    this.detail.set(null);
  }

  protected selectNext(): void {
    this.step(1);
  }

  protected selectPrev(): void {
    this.step(-1);
  }

  protected onWithdraw(appeal: AppealListItem): void {
    this.errorKey.set(null);
    this.api
      .withdraw(appeal.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.notice.set(this.localization.appeals.withdrawn);
          this.reload.next();
          this.loadDetail.next(appeal.id);
        },
        error: (error: unknown) => this.errorKey.set(appealErrorKey(error)),
      });
  }

  protected statusLabel(status: AppealStatus): string {
    return this.localization.appeals.status[status];
  }

  protected statusTone(status: AppealStatus): StatusBadgeTone {
    return APPEAL_STATUS_TONE[status];
  }

  protected typeLabel(type: AppealType): string {
    return this.localization.appeals.type[type];
  }

  protected typeTone(type: AppealType): StatusBadgeTone {
    return APPEAL_TYPE_TONE[type];
  }

  protected subject(item: AppealListItem): string {
    return appealSubject(item);
  }

  protected code(item: AppealListItem): string {
    return appealCode(item.id);
  }

  protected outcome(item: AppealListItem): string {
    if (item.status === 'WITHDRAWN') return this.localization.appeals.status.WITHDRAWN;
    if (OPEN_STATUSES.includes(item.status)) {
      return item.dmNote ?? this.localization.appeals.notAvailable;
    }
    return item.note ?? item.dmNote ?? this.localization.appeals.notAvailable;
  }

  protected showingText(): string {
    const total = this.totalCount();
    const from = total === 0 ? 0 : (this.page() - 1) * this.pageSize() + 1;
    return this.i18n.translate('appeals.showing', {
      from,
      to: from === 0 ? 0 : from + this.items().length - 1,
      total,
    });
  }

  protected errorText(): string {
    const key = this.errorKey();
    return key ? this.i18n.translate(key) : '';
  }

  private baseFilter(): { periodId?: string; appealType?: AppealType } {
    const period = this.periodFilter();
    const type = this.typeFilter();
    return {
      ...(period !== 'ALL' ? { periodId: period } : {}),
      ...(type !== 'ALL' ? { appealType: type } : {}),
    };
  }

  private step(direction: 1 | -1): void {
    const list = this.filteredItems();
    const index = list.findIndex((item) => item.id === this.selectedId());
    const next = list[index + direction];
    if (index < 0 || !next) return;
    this.selectedId.set(next.id);
    this.loadDetail.next(next.id);
  }
}
