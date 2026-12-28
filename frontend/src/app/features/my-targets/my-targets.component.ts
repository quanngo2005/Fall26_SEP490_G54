import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, forkJoin, Observable, of, throwError } from 'rxjs';
import { BusinessDateService } from '../../core/business-date.service';
import { EmployeeDetail } from '../../core/employee.models';
import { EmployeeService } from '../../core/employee.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { KpiDefinitionService } from '../../core/kpi-definition.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { RightDrawerComponent } from '../../shared/target/right-drawer/right-drawer.component';
import { PaceBarComponent } from '../../shared/target/pace-bar/pace-bar.component';
import { ActionIconComponent } from '../../shared/ui';
import { StatusBadgeComponent } from '../../shared/ui/status-badge.component';
import { salesStatusTone } from '../home/sales-dashboard/sales-dashboard-display';
import { businessClock } from '../work-board/work-board.utils';
import { MyTargetsService } from '../../core/my-targets.service';
import { MyFeedbackDrawerComponent } from './my-feedback-drawer.component';
import {
  AckStatus,
  MyTargetChange,
  MyTargetKpi,
  MyTargetProgress,
  MyTargetProgressKpi,
  MyTargetYear,
  ProgressPeriod,
} from '../../core/my-targets.models';
import {
  ProgressBucket,
  QUARTER_KEYS,
  QuarterKey,
  YearViewRow,
  bannerFor,
  buildYearViewRows,
  changedYearCell,
  deltaVsPreviousYearPercent,
  averageAchievedPercent,
  filterProgress,
  groupChips,
  groupKpis,
  isIncreasedOver15,
  isNewKpi,
  missingToTarget,
  progressCardCounts,
  sortByPaceGap,
  summaryCards,
  yearElapsedPercent,
} from './my-targets.utils';

type ViewMode = 'list' | 'quarter' | 'year';
type ListFilter = 'ALL' | 'INCREASED' | 'SECONDARY' | string;
type YearValueMode = 'ACHIEVED_TARGET' | 'TARGET_ONLY';

type DrawerState =
  | { readonly kind: 'FEEDBACK'; readonly kpi: MyTargetKpi }
  | {
      readonly kind: 'KPI_DETAIL';
      readonly kpi: MyTargetProgressKpi;
      readonly tab: 'QUARTER' | 'CONTRIBUTIONS' | 'HISTORY';
    };

const CONFLICT = 409;

/** E1-E7: the employee's own targets for a year — confirm/reconfirm, feedback, quarter/year progress. */
@Component({
  selector: 'app-my-targets',
  standalone: true,
  imports: [
    RouterLink,
    HeaderComponent,
    SidebarComponent,
    RightDrawerComponent,
    PaceBarComponent,
    StatusBadgeComponent,
    ActionIconComponent,
    MyFeedbackDrawerComponent,
  ],
  templateUrl: './my-targets.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    '../../shared/ui/modal.scss',
    './my-targets.component.scss',
    './my-targets.component.part2.scss',
  ],
})
export class MyTargetsComponent extends LocalizedComponent {
  private readonly api = inject(MyTargetsService);
  private readonly employees = inject(EmployeeService);
  private readonly kpiApi = inject(KpiDefinitionService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly today = inject(BusinessDateService).pinned() ?? businessClock(new Date()).date;

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly traceId = signal<string | null>(null);
  protected readonly data = signal<MyTargetYear | null>(null);
  protected readonly me = signal<EmployeeDetail | null>(null);
  protected readonly kpiGroupById = signal<ReadonlyMap<string, string>>(new Map());

  protected readonly statusTone = salesStatusTone;
  protected readonly year = signal(Number(this.today.slice(0, 4)));
  protected readonly view = signal<ViewMode>('list');
  protected readonly listFilter = signal<ListFilter>('ALL');

  protected readonly progressBucket = signal<ProgressBucket>('NEEDS_ATTENTION');
  protected readonly progressLoading = signal(false);
  protected readonly progress = signal<MyTargetProgress | null>(null);

  protected readonly yearRowsLoading = signal(false);
  protected readonly yearRows = signal<readonly YearViewRow[] | null>(null);
  protected readonly yearCumulativePercent = signal<number | null>(null);
  protected readonly yearValueMode = signal<YearValueMode>('ACHIEVED_TARGET');

  protected readonly drawer = signal<DrawerState | null>(null);
  protected readonly confirmDialogOpen = signal(false);
  protected readonly sending = signal(false);
  protected readonly toast = signal<{ kind: 'success' | 'error'; text: string } | null>(null);

  /** The changes of the KPI in the detail drawer; null while loading. */
  protected readonly changes = signal<MyTargetChange[] | null>(null);
  protected readonly changesFailed = signal(false);

  private toastTimer: ReturnType<typeof setTimeout> | undefined;

  protected readonly summary = computed(() => {
    const data = this.data();
    return data ? summaryCards(data) : null;
  });

  protected readonly banner = computed(() => {
    const data = this.data();
    return data ? bannerFor(data) : null;
  });

  protected readonly groups = computed(() => {
    const data = this.data();
    return data ? groupKpis(data.kpis, this.kpiGroupById()) : [];
  });

  protected readonly chips = computed(() => groupChips(this.groups()));

  protected readonly filteredKpis = computed(() => {
    const data = this.data();
    if (!data) return [];
    const filter = this.listFilter();
    if (filter === 'ALL') return data.kpis;
    if (filter === 'INCREASED') return data.kpis.filter(isIncreasedOver15);
    if (filter === 'SECONDARY') return data.kpis.filter((k) => k.secondary !== null);
    const group = this.groups().find((g) => g.id === filter);
    return group ? group.kpis : data.kpis;
  });

  /** "Locked" (D-E7): a past, already-confirmed year is read-only. */
  protected readonly locked = computed(() => {
    const data = this.data();
    return (
      data !== null && data.ackStatus === 'CONFIRMED' && data.year < Number(this.today.slice(0, 4))
    );
  });

  protected readonly progressCounts = computed(() => {
    const progress = this.progress();
    return progress ? progressCardCounts(progress.kpis) : null;
  });

  protected readonly progressRows = computed(() => {
    const progress = this.progress();
    if (!progress) return [];
    return sortByPaceGap(filterProgress(progress.kpis, this.progressBucket()));
  });

  constructor() {
    super();
    this.destroyRef.onDestroy(() => clearTimeout(this.toastTimer));
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const yearParam = Number(params.get('year'));
      const nextYear = Number.isInteger(yearParam) && yearParam > 0 ? yearParam : this.year();
      const nextView = (params.get('view') as ViewMode | null) ?? 'list';
      const changed = nextYear !== this.year() || nextView !== this.view();
      this.year.set(nextYear);
      this.view.set(nextView);
      if (changed || this.data() === null) {
        this.load();
      } else if (nextView === 'quarter' && !this.progress()) {
        this.loadProgress();
      } else if (nextView === 'year' && !this.yearRows()) {
        this.loadYearView();
      }
    });
  }

  private setQuery(partial: Partial<{ year: number; view: ViewMode }>): void {
    this.router.navigate([], {
      relativeTo: this.route,
      queryParams: partial,
      queryParamsHandling: 'merge',
    });
  }

  protected goToView(view: ViewMode): void {
    this.setQuery({ view });
  }

  // ---- loading ---------------------------------------------------------------------------------

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    this.traceId.set(null);
    forkJoin({
      year: this.api.year(this.year()),
      me: this.employees.me(),
      kpis: this.kpiApi.list({ pageSize: 200 }),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ year, me, kpis }) => {
          this.data.set(year);
          this.me.set(me);
          this.kpiGroupById.set(new Map(kpis.items.map((k) => [k.id, k.kpiGroupName])));
          this.loading.set(false);
          if (this.view() === 'quarter') this.loadProgress();
          if (this.view() === 'year') this.loadYearView();
        },
        error: (error: HttpErrorResponse) => {
          this.failed.set(true);
          this.loading.set(false);
          this.traceId.set((error.error?.traceId as string | undefined) ?? null);
        },
      });
  }

  private currentPeriod(): ProgressPeriod {
    const month = Number(this.today.slice(5, 7));
    const quarter = Math.ceil(month / 3);
    return `Q${quarter}` as ProgressPeriod;
  }

  protected loadProgress(): void {
    this.progressLoading.set(true);
    this.api
      .progress(this.year(), this.currentPeriod())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (progress) => {
          this.progress.set(progress);
          this.progressLoading.set(false);
        },
        error: () => this.progressLoading.set(false),
      });
  }

  protected loadYearView(): void {
    this.yearRowsLoading.set(true);
    const quarters = QUARTER_KEYS;
    forkJoin({
      yearTotal: this.api.progress(this.year(), 'YEAR'),
      ...Object.fromEntries(quarters.map((q) => [q, this.api.progress(this.year(), q)])),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          const byQuarter = Object.fromEntries(
            quarters.map((q) => [q, (result as Record<string, MyTargetProgress>)[q].kpis]),
          ) as Record<QuarterKey, readonly MyTargetProgressKpi[]>;
          this.yearRows.set(
            buildYearViewRows(result.yearTotal.kpis, byQuarter, this.year(), this.today),
          );
          this.yearCumulativePercent.set(averageAchievedPercent(result.yearTotal.kpis));
          this.yearRowsLoading.set(false);
        },
        error: () => this.yearRowsLoading.set(false),
      });
  }

  // ---- E1/E3 confirm -----------------------------------------------------------------------------

  protected openConfirmDialog(): void {
    if (this.sending()) return;
    this.confirmDialogOpen.set(true);
  }

  protected closeConfirmDialog(): void {
    this.confirmDialogOpen.set(false);
  }

  protected confirm(): void {
    if (this.sending()) return;
    this.sending.set(true);
    this.api
      .confirm(this.year())
      .pipe(
        catchError((error: HttpErrorResponse) =>
          error.status === CONFLICT ? of(null) : this.failWith(error),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.sending.set(false);
        this.confirmDialogOpen.set(false);
        if (result) {
          this.showToast('success', this.localization.targetEmp.confirmSuccess);
          this.load();
        }
      });
  }

  private failWith(error: HttpErrorResponse): Observable<never> {
    this.showToast('error', this.localization.targetEmp.actionFailed);
    this.sending.set(false);
    return throwError(() => error);
  }

  protected ackLabel(status: AckStatus): string {
    const text = this.localization.targetEmp;
    switch (status) {
      case 'PENDING':
        return text.ackPending;
      case 'RECONFIRM':
        return text.ackReconfirm;
      default:
        return text.ackConfirmed;
    }
  }

  // ---- E2 feedback drawer -------------------------------------------------------------------------

  protected openFeedback(kpi: MyTargetKpi): void {
    this.drawer.set({ kind: 'FEEDBACK', kpi });
  }

  /** From the progress of a KPI to its feedback. */
  protected feedbackOn(kpiId: string): void {
    const kpi = this.data()?.kpis.find((k) => k.kpiId === kpiId);
    this.drawer.set(kpi ? { kind: 'FEEDBACK', kpi } : null);
  }

  protected closeDrawer(): void {
    this.drawer.set(null);
  }

  protected feedbackSent(): void {
    this.showToast('success', this.localization.targetEmp.feedbackSent);
    this.drawer.set(null);
    this.load();
  }

  // ---- E4/E5 quarter progress ----------------------------------------------------------------------

  protected setProgressBucket(bucket: ProgressBucket): void {
    this.progressBucket.set(bucket);
  }

  protected openKpiDetail(kpi: MyTargetProgressKpi): void {
    this.drawer.set({ kind: 'KPI_DETAIL', kpi, tab: 'QUARTER' });
  }

  protected setDetailTab(tab: 'QUARTER' | 'CONTRIBUTIONS' | 'HISTORY'): void {
    const state = this.drawer();
    if (state?.kind !== 'KPI_DETAIL') return;
    this.drawer.set({ ...state, tab });
    if (tab === 'HISTORY') this.loadChanges(state.kpi.kpiId);
  }

  private loadChanges(kpiId: string): void {
    this.changes.set(null);
    this.changesFailed.set(false);
    this.api
      .changes(this.year(), this.data()!.employeeId, kpiId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (list) =>
          this.changes.set(list.filter((c) => c.action === 'ADJUST' && c.oldValue !== c.newValue)),
        error: () => this.changesFailed.set(true),
      });
  }

  /** "Quý 1", "Tháng 2 · Chỉ tiêu phụ". */
  protected changePeriod(change: MyTargetChange): string {
    const t = this.localization.targetEmp;
    const code = change.period.replace('*', '');
    const name =
      code === 'YEAR'
        ? t.colYearPlain
        : (code.startsWith('Q') ? t.quarterN : t.monthN).replace('{n}', code.slice(1));
    return change.period.endsWith('*') ? `${name} · ${t.secondary}` : name;
  }

  /** The secondary target of the running quarter, 0 without one. */
  protected secondaryOfQuarter(kpiId: string): number {
    const kpi = this.data()?.kpis.find((k) => k.kpiId === kpiId);
    return kpi?.secondary?.quarters[Number(this.currentPeriod().slice(1)) - 1] ?? 0;
  }

  protected missing(kpi: MyTargetProgressKpi): number | null {
    return missingToTarget(kpi.progress);
  }

  // ---- E6 year view ---------------------------------------------------------------------------------

  protected toggleYearValueMode(): void {
    this.yearValueMode.update((mode) =>
      mode === 'ACHIEVED_TARGET' ? 'TARGET_ONLY' : 'ACHIEVED_TARGET',
    );
  }

  protected elapsedPercent(): number {
    return yearElapsedPercent(this.today, this.year());
  }

  // ---- shared helpers -----------------------------------------------------------------------------

  protected deltaPercent(kpi: MyTargetKpi): number | null {
    return deltaVsPreviousYearPercent(kpi);
  }

  protected isNew(kpi: MyTargetKpi): boolean {
    return isNewKpi(kpi);
  }

  protected isIncreased(kpi: MyTargetKpi): boolean {
    return isIncreasedOver15(kpi);
  }

  /** How many KPIs the manager changed; a change in the quarters alone carries no count. */
  protected reconfirmTitle(): string {
    const count = this.data()?.kpis.filter((kpi) => kpi.changed).length ?? 0;
    return count
      ? this.i18n.translate('targetEmp.reconfirmBannerTitle', { count })
      : this.localization.targetEmp.reconfirmBannerAny;
  }

  protected changedCell(kpi: MyTargetKpi) {
    return changedYearCell(kpi);
  }

  /** VND amounts scale to triệu / tỷ (D15); every other unit keeps up to two decimals (CSAT 4,82). */
  protected number(value: number | null, unit?: string): string {
    if (value === null) return '—';
    if (unit?.toUpperCase() === 'VND') {
      return this.i18n.formatBillion(value);
    }
    return this.i18n.formatNumber(Math.round(value * 100) / 100);
  }

  protected percent(value: number | null): string {
    if (value === null) return '—';
    const sign = value >= 0 ? '+' : '';
    return `${sign}${this.i18n.formatNumber(value, 1)}%`;
  }

  protected dateOnly(value: string | null): string {
    return this.i18n.formatDate(value, 'DD/MM/YYYY');
  }

  protected dateTime(value: string | null): string {
    return this.i18n.formatDate(value, 'HH:mm DD/MM/YYYY');
  }

  private showToast(kind: 'success' | 'error', text: string): void {
    clearTimeout(this.toastTimer);
    this.toast.set({ kind, text });
    this.toastTimer = setTimeout(() => this.toast.set(null), 4000);
  }

  protected dismissToast(): void {
    clearTimeout(this.toastTimer);
    this.toast.set(null);
  }
}
