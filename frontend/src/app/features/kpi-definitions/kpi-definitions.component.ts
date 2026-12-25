import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Subject, catchError, forkJoin, of, switchMap, tap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { BulkSubmitCandidate } from '../../core/batch-submit.models';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import { EvaluationService } from '../../core/evaluation.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { JobPositionSummary } from '../../core/job-position.models';
import { JobPositionService } from '../../core/job-position.service';
import {
  KPI_CREDIT_ROLES,
  KPI_DATA_SOURCES,
  KpiDefinition,
  KpiGroupOption,
  KpiStatus,
  KpiSummary,
} from '../../core/kpi-definition.models';
import { KpiDefinitionService } from '../../core/kpi-definition.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import { LayoutIconComponent } from '../../shared/layout/layout-icon.component';
import {
  BulkSubmitBarComponent,
  SelectOption,
  StatusBadgeComponent,
  StatusBadgeTone,
  TablePaginationComponent,
  UiSelectComponent,
} from '../../shared/ui';
import { serverMessage } from '../campaigns/campaign.utils';
import { businessClock } from '../work-board/work-board.utils';
import { KpiDeactivateBatchModalComponent } from './kpi-deactivate-batch-modal.component';
import { KpiDecision, KpiDecisionModalComponent } from './kpi-decision-modal.component';
import { KpiDetailDrawerComponent, KpiViewerMode } from './kpi-detail-drawer.component';
import { KpiReactivateBatchModalComponent } from './kpi-reactivate-batch-modal.component';
import { KpiRejectBatchModalComponent } from './kpi-reject-batch-modal.component';
import {
  EMPTY_FILTERS,
  AGGREGATION_KEYS,
  SavedFilters,
  StatusTab,
  actionsFor,
  groupByProduct,
  isExpiringSoon,
  periodShort,
  summaryCount,
} from './kpi-definitions.utils';
import {
  KpiFormMode,
  KpiFormModalComponent,
  KpiFormResult,
  KpiFormValues,
} from './kpi-form-modal.component';

const NOTICE_MS = 5000;
const PAGE_SIZES = [20, 50, 100] as const;
const MAKER_CANNOT_BE_CHECKER = 'MAKER_CANNOT_BE_CHECKER';

interface FormState {
  mode: KpiFormMode;
  kpi: KpiDefinition | null;
  prefill: Partial<KpiFormValues> | null;
}

/** SCR-STRAT-02: the KPI catalog. The System Admin maintains it; the Branch Manager approves what is sent. */
@Component({
  selector: 'app-kpi-definitions',
  imports: [
    FormsModule,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    BulkSubmitBarComponent,
    StatusBadgeComponent,
    TablePaginationComponent,
    UiSelectComponent,
    KpiDeactivateBatchModalComponent,
    KpiReactivateBatchModalComponent,
    KpiRejectBatchModalComponent,
    KpiFormModalComponent,
    KpiDecisionModalComponent,
    KpiDetailDrawerComponent,
  ],
  templateUrl: './kpi-definitions.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './kpi-definitions.component.scss',
    './kpi-definitions.part2.scss',
  ],
})
export class KpiDefinitionsComponent extends LocalizedComponent {
  private readonly api = inject(KpiDefinitionService);
  private readonly auth = inject(AuthService);
  private readonly jobPositions = inject(JobPositionService);
  private readonly evaluations = inject(EvaluationService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload = new Subject<void>();
  private readonly today = businessClock(new Date()).date;
  private noticeTimer: ReturnType<typeof setTimeout> | undefined;

  protected readonly creditRoles = KPI_CREDIT_ROLES;
  protected readonly dataSources = KPI_DATA_SOURCES;
  protected readonly aggregationKey = AGGREGATION_KEYS;
  protected readonly pageSizes = PAGE_SIZES;

  protected readonly kpis = signal<KpiDefinition[]>([]);
  protected readonly groups = signal<KpiGroupOption[]>([]);
  protected readonly positions = signal<JobPositionSummary[]>([]);
  protected readonly periods = signal<EvaluationPeriodOption[]>([]);
  protected readonly summary = signal<KpiSummary | null>(null);
  protected readonly totalCount = signal(0);
  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);

  protected readonly tab = signal<StatusTab>('PENDING_APPROVAL');
  protected readonly selected = signal<KpiDefinition | null>(null);
  protected readonly form = signal<FormState | null>(null);
  protected readonly decision = signal<{ kpi: KpiDefinition; initial: KpiDecision } | null>(null);
  protected readonly deactivateOpen = signal(false);
  protected readonly rejectOpen = signal(false);
  protected readonly reactivateOpen = signal(false);
  protected readonly notice = signal<{ kind: 'success' | 'error'; text: string } | null>(null);

  protected filters: SavedFilters = { ...EMPTY_FILTERS };
  protected page = 1;
  protected pageSize: number = PAGE_SIZES[0];

  /** What the signed-in user can do with the catalog. */
  private readonly permissions = computed(
    () =>
      new Set(
        (this.auth.currentUser()?.permissions ?? []).map((p) =>
          p.toUpperCase().replace(/[.:-]/g, '_'),
        ),
      ),
  );
  protected readonly canManage = computed(() => this.permissions().has('KPI_MANAGE'));
  protected readonly canApprove = computed(() => this.permissions().has('KPI_APPROVE'));
  protected readonly canRequest = computed(() => this.permissions().has('KPI_REQUEST'));
  protected readonly viewerMode = computed<KpiViewerMode>(() =>
    this.canManage() ? 'admin' : this.canApprove() ? 'approver' : 'viewer',
  );
  protected readonly isApprover = computed(() => this.viewerMode() === 'approver');
  protected readonly showSelection = computed(() => {
    if (!this.canManage() && !this.canApprove()) return false;
    const currentTab = this.tab();
    if (this.isApprover()) {
      return (
        currentTab === 'ALL' ||
        currentTab === 'DRAFT' ||
        currentTab === 'REJECTED' ||
        currentTab === 'PENDING_APPROVAL' ||
        currentTab === 'ACTIVE' ||
        currentTab === 'INACTIVE'
      );
    }
    return (
      currentTab === 'ALL' ||
      currentTab === 'DRAFT' ||
      currentTab === 'REJECTED' ||
      currentTab === 'ACTIVE' ||
      currentTab === 'INACTIVE'
    );
  });
  protected readonly showActionsColumn = computed(
    () => this.isApprover() && (this.tab() === 'PENDING_APPROVAL' || this.tab() === 'ALL'),
  );
  protected readonly tableColspan = computed(
    () => 9 + (this.showSelection() ? 1 : 0) + (this.showActionsColumn() ? 1 : 0),
  );
  protected readonly selectedIds = signal<ReadonlySet<string>>(new Set());
  protected readonly selectionMode = computed<
    'submit' | 'approve' | 'deactivate' | 'reactivate' | null
  >(() => {
    const currentTab = this.tab();
    if (currentTab === 'PENDING_APPROVAL') return this.isApprover() ? 'approve' : null;
    if (currentTab === 'DRAFT' || currentTab === 'REJECTED') {
      return this.isApprover() ? 'approve' : 'submit';
    }
    if (currentTab === 'ACTIVE') return 'deactivate';
    if (currentTab === 'INACTIVE') return 'reactivate';
    const picked = this.selectedIds();
    const first = this.kpis().find((kpi) => picked.has(kpi.id));
    if (!first) return null;
    if (first.status === 'ACTIVE') return 'deactivate';
    if (first.status === 'INACTIVE') return 'reactivate';
    return this.isApprover() ? 'approve' : 'submit';
  });
  protected readonly currentQuarterCode = computed(
    () => this.kpis().find((kpi) => kpi.currentQuarterCode)?.currentQuarterCode ?? null,
  );
  protected readonly currentQuarterLabel = computed(() => {
    const code = this.currentQuarterCode();
    return code ? periodShort({ code }) : '';
  });
  protected readonly reactivateEndPeriods = computed(() => {
    const currentCode = this.currentQuarterCode();
    return this.quarters().filter(
      (period) =>
        period.status !== 'LOCKED' &&
        period.status !== 'CLOSED' &&
        (!currentCode || period.code >= currentCode),
    );
  });
  protected readonly allSelectedPending = computed(() => {
    const picked = this.selectedIds();
    if (picked.size === 0) return false;
    const selected = this.kpis().filter((kpi) => picked.has(kpi.id));
    return selected.length > 0 && selected.every((kpi) => kpi.status === 'PENDING_APPROVAL');
  });
  protected readonly eligibleOnPage = computed(() =>
    this.kpis().filter((kpi) => this.canSelectRow(kpi)),
  );
  protected readonly allEligibleSelected = computed(() => {
    const eligible = this.eligibleOnPage();
    const picked = this.selectedIds();
    return eligible.length > 0 && eligible.every((kpi) => picked.has(kpi.id));
  });
  protected readonly someEligibleSelected = computed(() => {
    const eligible = this.eligibleOnPage();
    const picked = this.selectedIds();
    return !this.allEligibleSelected() && eligible.some((kpi) => picked.has(kpi.id));
  });
  protected readonly canToggleSelectAll = computed(() => {
    if (!this.showSelection() || this.busy()) return false;
    if (this.selectionMode() !== null) return this.eligibleOnPage().length > 0;
    const hasPrimary = this.kpis().some((kpi) =>
      this.isApprover() ? this.isApproveEligible(kpi) : this.isSubmitEligible(kpi),
    );
    const hasDeactivate = this.kpis().some((kpi) => this.isDeactivateEligible(kpi));
    const hasReactivate = this.kpis().some((kpi) => this.isReactivateEligible(kpi));
    const buckets = [hasPrimary, hasDeactivate, hasReactivate].filter(Boolean).length;
    return buckets === 1;
  });
  protected readonly selectedCandidates = computed<BulkSubmitCandidate[]>(() => {
    const picked = this.selectedIds();
    const quarter = this.currentQuarterLabel();
    const mode = this.selectionMode();
    return this.kpis()
      .filter((kpi) => picked.has(kpi.id))
      .map((kpi) => ({
        id: kpi.id,
        code: kpi.code,
        name: kpi.name,
        meta:
          mode === 'deactivate' && quarter
            ? this.i18n.translate('kpiCatalog.deactivateMeta', { quarter })
            : mode === 'reactivate' && quarter
              ? this.i18n.translate('kpiCatalog.reactivateMeta', { quarter })
              : this.effectiveText(kpi),
      }));
  });

  protected readonly groupsByProduct = computed(() => groupByProduct(this.kpis()));
  protected readonly quarters = computed(() =>
    this.periods().filter((p) => p.periodType === 'QUARTER'),
  );
  protected readonly periodOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.kpiCatalog.filterPeriodAll },
    ...this.quarters().map((period) => ({ value: period.id, label: this.periodLabel(period) })),
  ]);
  protected readonly positionOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.kpiCatalog.filterPositionAll },
    ...this.positions().map((position) => ({ value: position.id, label: position.title })),
  ]);
  protected readonly creditOptions = computed<SelectOption[]>(() => {
    const text = this.localization.kpiCatalog;
    return [
      { value: '', label: text.filterCreditAll },
      ...this.creditRoles.map((role) => ({
        value: role,
        label: role === 'PROCESSOR' ? text.creditProcessor : text.creditReferrer,
      })),
    ];
  });
  protected readonly sourceOptions = computed<SelectOption[]>(() => {
    const text = this.localization.kpiCatalog;
    return [
      { value: '', label: text.filterSourceAll },
      ...this.dataSources.map((source) => ({
        value: source,
        label: source === 'TRANSACTION' ? text.sourceTransaction : text.sourceRating,
      })),
    ];
  });
  protected readonly groupOptions = computed<SelectOption[]>(() => [
    { value: '', label: this.localization.kpiCatalog.filterGroupAll },
    ...this.groups().map((group) => ({
      value: group.id,
      label: group.name,
      sublabel: group.code,
    })),
  ]);
  protected readonly products = computed(() => [
    ...new Set(
      this.kpis()
        .map((kpi) => kpi.productName)
        .filter((name): name is string => !!name),
    ),
  ]);
  protected readonly units = computed(() =>
    [...new Set(this.kpis().map((kpi) => kpi.unit))].sort(),
  );

  /** The tabs; a status with no KPI is left out, except the ones the main flow needs. */
  protected readonly tabs = computed<{ id: StatusTab; label: string }[]>(() => {
    const text = this.localization.kpiCatalog;
    const summary = this.summary();
    const all: { id: StatusTab; label: string; always: boolean }[] = [
      { id: 'ALL', label: text.tabAll, always: true },
      { id: 'PENDING_APPROVAL', label: text.tabPending, always: true },
      { id: 'ACTIVE', label: text.tabActive, always: true },
      { id: 'DRAFT', label: text.tabDraft, always: true },
      { id: 'REJECTED', label: text.tabRejected, always: false },
      { id: 'INACTIVE', label: text.tabInactive, always: true },
      { id: 'ARCHIVED', label: text.tabArchived, always: false },
    ];
    return all
      .filter((tab) => tab.always || (summary !== null && summaryCount(summary, tab.id) > 0))
      .map((tab) => ({ id: tab.id, label: tab.label }));
  });

  protected readonly pageCount = computed(() =>
    Math.max(1, Math.ceil(this.totalCount() / this.pageSize)),
  );

  constructor() {
    super();
    this.reload
      .pipe(
        tap(() => {
          this.loading.set(true);
          this.failed.set(false);
        }),
        switchMap(() =>
          forkJoin({
            list: this.api.list({
              keyword: this.filters.keyword.trim(),
              status: this.tab() === 'ALL' ? undefined : (this.tab() as KpiStatus),
              kpiGroupId: this.filters.groupId,
              jobPositionId: this.filters.positionId,
              creditRole: (this.filters.creditRole || undefined) as
                KpiDefinition['creditRole'] | undefined,
              dataSource: (this.filters.dataSource || undefined) as
                KpiDefinition['dataSource'] | undefined,
              effectiveAtPeriodId: this.filters.periodId,
              page: this.page,
              pageSize: this.pageSize,
            }),
            summary: this.api.summary().pipe(catchError(() => of(null))),
          }).pipe(
            catchError(() => {
              this.failed.set(true);
              return of(null);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.loading.set(false);
        if (!result) return;
        this.kpis.set(result.list.items);
        this.totalCount.set(result.list.totalCount);
        this.pruneSelection(result.list.items);
        if (result.summary) this.summary.set(result.summary);
        const open = this.selected();
        if (open) this.selected.set(result.list.items.find((kpi) => kpi.id === open.id) ?? open);
      });

    forkJoin({
      groups: this.api.groups().pipe(catchError(() => of([] as KpiGroupOption[]))),
      positions: this.jobPositions
        .list({ pageSize: 100 })
        .pipe(catchError(() => of({ items: [] as JobPositionSummary[] }))),
      periods: this.evaluations
        .periods()
        .pipe(catchError(() => of([] as EvaluationPeriodOption[]))),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(({ groups, positions, periods }) => {
        this.groups.set(groups);
        this.positions.set(positions.items);
        this.periods.set(periods);
      });

    this.destroyRef.onDestroy(() => clearTimeout(this.noticeTimer));
    // A Branch Manager comes to the list to decide, so it opens on the KPIs that are waiting.
    if (this.viewerMode() === 'approver') this.tab.set('PENDING_APPROVAL');
    this.refresh();
  }

  // ---- Loading and filters ---------------------------------------------------------------------

  protected refresh(resetPage = false): void {
    if (resetPage) {
      this.page = 1;
      this.clearSelection();
    }
    this.reload.next();
  }

  protected chooseTab(tab: StatusTab): void {
    this.tab.set(tab);
    this.clearSelection();
    this.refresh(true);
  }

  protected setPageSize(size: number): void {
    this.pageSize = Number(size);
    this.clearSelection();
    this.refresh(true);
  }

  protected goToPage(page: number): void {
    this.page = Math.min(Math.max(1, page), this.pageCount());
    this.clearSelection();
    this.refresh();
  }

  protected clearKeyword(): void {
    this.filters.keyword = '';
    this.clearSelection();
    this.refresh(true);
  }

  protected get rangeText(): string {
    const total = this.totalCount();
    const from = total === 0 ? 0 : (this.page - 1) * this.pageSize + 1;
    const to = Math.min(this.page * this.pageSize, total);
    return this.i18n.translate('kpiCatalog.rowsInfo', { from, to, total });
  }

  /** The pagination footer: the row range, plus the pending count for the Branch Manager. */
  protected get footerText(): string {
    const pending =
      this.isApprover() && this.tab() === 'PENDING_APPROVAL'
        ? ` · ${this.i18n.translate('kpiCatalog.pendingCount', { count: this.totalCount() })}`
        : '';
    return `${this.rangeText}${pending}`;
  }

  /** "{size} / page" with the size left as a placeholder for the pagination component. */
  protected get pageSizeTemplate(): string {
    return this.i18n.translate('kpiCatalog.perPage', { size: '{size}' });
  }

  protected tabCount(tab: StatusTab): number | null {
    const summary = this.summary();
    return summary ? summaryCount(summary, tab) : null;
  }

  // ---- Row helpers -------------------------------------------------------------------------------

  protected actions(kpi: KpiDefinition) {
    return actionsFor(kpi.status);
  }

  protected expiring(kpi: KpiDefinition): boolean {
    return isExpiringSoon(kpi, this.today);
  }

  protected effectiveText(kpi: KpiDefinition): string {
    if (!kpi.effectiveFrom) return this.localization.department.notAvailable;
    const end = kpi.effectiveTo ? periodShort(kpi.effectiveTo) : this.localization.kpiCatalog.noEnd;
    return `${periodShort(kpi.effectiveFrom)} → ${end}`;
  }

  protected positionsText(kpi: KpiDefinition): string {
    return (
      kpi.jobPositions.map((position) => position.title).join(', ') ||
      this.localization.department.notAvailable
    );
  }

  protected statusTone(kpi: KpiDefinition): StatusBadgeTone {
    if (this.expiring(kpi)) return 'warning';
    switch (kpi.status) {
      case 'ACTIVE':
        return 'success';
      case 'PENDING_APPROVAL':
        return 'warning';
      case 'REJECTED':
        return 'danger';
      default:
        return 'neutral';
    }
  }

  protected statusLabel(status: KpiStatus): string {
    const text = this.localization.kpiCatalog;
    const labels: Record<KpiStatus, string> = {
      DRAFT: text.statusDraft,
      PENDING_APPROVAL: text.statusPending,
      REJECTED: text.statusRejected,
      ACTIVE: text.statusActive,
      INACTIVE: text.statusInactive,
      ARCHIVED: text.statusArchived,
    };
    return labels[status];
  }

  protected dateTime(value: string | null): string {
    return value
      ? this.i18n.formatDate(value, 'DD/MM/YYYY HH:mm')
      : this.localization.department.notAvailable;
  }

  protected productTitle(product: string | null): string {
    return product
      ? this.i18n.translate('kpiCatalog.productGroup', { product })
      : this.localization.kpiCatalog.noProductGroup;
  }

  protected periodLabel(period: EvaluationPeriodOption): string {
    return periodShort({ code: period.code });
  }

  // ---- Opening and closing ------------------------------------------------------------------------

  protected open(kpi: KpiDefinition): void {
    this.selected.set(kpi);
  }

  protected openCreate(): void {
    this.form.set({ mode: 'create', kpi: null, prefill: null });
  }

  protected openRequest(): void {
    this.form.set({ mode: 'request', kpi: null, prefill: null });
  }

  protected openEdit(kpi: KpiDefinition): void {
    this.selected.set(null);
    this.form.set({ mode: 'edit', kpi, prefill: null });
  }

  protected openDecision(kpi: KpiDefinition, initial: KpiDecision): void {
    if (initial === 'APPROVE' && kpi.status !== 'PENDING_APPROVAL') {
      this.approveNow(kpi);
      return;
    }
    this.decision.set({ kpi, initial });
  }

  // ---- Results of the dialogs and the row actions ---------------------------------------------------

  protected onFormSaved(result: KpiFormResult): void {
    const state = this.form();
    const text = this.localization.kpiCatalog;
    const code = result.kpi.code;
    this.form.set(null);

    if (state?.mode === 'request')
      this.show('success', this.i18n.translate('kpiCatalog.toastRequested', { code }));
    else if (result.autoApproved)
      this.show(
        'success',
        this.i18n.translate(
          state?.mode === 'edit'
            ? 'kpiCatalog.toastUpdatedApproved'
            : 'kpiCatalog.toastCreatedApproved',
          { code },
        ),
      );
    else if (result.submitFailed) this.show('error', text.toastFailed);
    else if (result.submitted)
      this.show('success', this.i18n.translate('kpiCatalog.toastSubmitted', { code }));
    else if (state?.mode === 'edit')
      this.show('success', this.i18n.translate('kpiCatalog.toastUpdated', { code }));
    else this.show('success', this.i18n.translate('kpiCatalog.toastCreated', { code }));

    if (result.pair)
      this.form.set({ mode: 'create', kpi: null, prefill: this.processorPrefill(result.kpi) });
    this.refresh();
  }

  /** The Processor item that goes with a Referrer item starts from the same product, positions, file and period. */
  private processorPrefill(kpi: KpiDefinition): Partial<KpiFormValues> {
    return {
      kpiGroupId: kpi.kpiGroupId,
      positionIds: kpi.jobPositions.map((position) => position.id),
      creditRole: 'PROCESSOR',
      dataSource: kpi.dataSource,
      productName: kpi.productName ?? '',
      unit: kpi.unit,
      direction: kpi.direction,
      aggregationType: kpi.aggregationType,
      fromPeriodId: kpi.effectiveFrom?.id ?? '',
      toPeriodId: kpi.effectiveTo?.id ?? '',
    };
  }

  protected onDecided(event: { decision: KpiDecision; kpi: KpiDefinition }): void {
    const key =
      event.decision === 'APPROVE' ? 'kpiCatalog.toastApproved' : 'kpiCatalog.toastRejected';
    this.decision.set(null);
    this.selected.set(null);
    this.show('success', this.i18n.translate(key, { code: event.kpi.code }));
    this.refresh();
  }

  protected submitForApproval(kpi: KpiDefinition): void {
    this.changeStatus(kpi, 'PENDING_APPROVAL', 'kpiCatalog.toastSubmitted');
  }

  private isSubmitEligible(kpi: KpiDefinition): boolean {
    return kpi.status === 'DRAFT' || kpi.status === 'REJECTED';
  }

  private isApproveEligible(kpi: KpiDefinition): boolean {
    return kpi.status === 'DRAFT' || kpi.status === 'REJECTED' || kpi.status === 'PENDING_APPROVAL';
  }

  private isDeactivateEligible(kpi: KpiDefinition): boolean {
    return kpi.status === 'ACTIVE' && kpi.canDeactivateFromNextPeriod === true;
  }

  private isReactivateEligible(kpi: KpiDefinition): boolean {
    return kpi.status === 'INACTIVE';
  }

  protected canSelectRow(kpi: KpiDefinition): boolean {
    if (!this.showSelection()) return false;
    const mode = this.selectionMode();
    if (mode === 'submit') return this.isSubmitEligible(kpi);
    if (mode === 'approve') return this.isApproveEligible(kpi);
    if (mode === 'deactivate') return this.isDeactivateEligible(kpi);
    if (mode === 'reactivate') return this.isReactivateEligible(kpi);
    return (
      (this.isApprover() ? this.isApproveEligible(kpi) : this.isSubmitEligible(kpi)) ||
      this.isDeactivateEligible(kpi) ||
      this.isReactivateEligible(kpi)
    );
  }

  protected rowCheckboxTitle(kpi: KpiDefinition): string {
    const text = this.localization.kpiCatalog;
    if (this.canSelectRow(kpi)) {
      return this.i18n.translate('kpiCatalog.bulkSelectRow', { code: kpi.code });
    }
    const mode = this.selectionMode();
    if (mode === 'reactivate') return text.bulkLockedOtherToReactivate;
    if (this.isReactivateEligible(kpi)) return text.bulkLockedToReactivate;
    if (mode === 'submit' && this.isDeactivateEligible(kpi)) return text.bulkLockedToSubmit;
    if (mode === 'approve' && this.isDeactivateEligible(kpi)) return text.bulkLockedToApprove;
    if (mode === 'deactivate') {
      if (this.isApprover() && this.isApproveEligible(kpi)) {
        return text.bulkLockedToDeactivateFromApprove;
      }
      if (!this.isApprover() && this.isSubmitEligible(kpi)) return text.bulkLockedToDeactivate;
    }
    if (kpi.status === 'ACTIVE') {
      const periods = kpi.futureActiveTargetPeriods ?? [];
      if (periods.length > 0) {
        return this.i18n.translate('kpiCatalog.bulkBlockedByTargets', {
          periods: periods.join(', '),
        });
      }
      if (!kpi.currentQuarterCode) return text.deactivateHelperNoQuarter;
      return text.bulkAlreadyStopping;
    }
    return text.bulkIneligible;
  }

  protected isRowSelected(kpi: KpiDefinition): boolean {
    return this.selectedIds().has(kpi.id);
  }

  protected toggleRowSelection(kpi: KpiDefinition): void {
    if (!this.canSelectRow(kpi)) return;
    this.selectedIds.update((current) => {
      const next = new Set(current);
      if (next.has(kpi.id)) next.delete(kpi.id);
      else next.add(kpi.id);
      return next;
    });
  }

  protected toggleSelectAllPage(): void {
    if (!this.canToggleSelectAll()) return;
    const mode = this.selectionMode();
    const eligible =
      mode === 'submit'
        ? this.kpis().filter((kpi) => this.isSubmitEligible(kpi))
        : mode === 'approve'
          ? this.kpis().filter((kpi) => this.isApproveEligible(kpi))
          : mode === 'deactivate'
            ? this.kpis().filter((kpi) => this.isDeactivateEligible(kpi))
            : mode === 'reactivate'
              ? this.kpis().filter((kpi) => this.isReactivateEligible(kpi))
              : this.eligibleOnPage();
    if (eligible.length === 0) return;
    if (this.allEligibleSelected()) {
      this.clearSelection();
      return;
    }
    this.selectedIds.set(new Set(eligible.map((kpi) => kpi.id)));
  }

  protected clearSelection(): void {
    this.deactivateOpen.set(false);
    this.rejectOpen.set(false);
    this.reactivateOpen.set(false);
    if (this.selectedIds().size > 0) this.selectedIds.set(new Set());
  }

  protected approveNow(kpi: KpiDefinition): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.api.approveBatch([kpi.id]).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.selected.set(null);
        if (result.failedCount === 0) {
          this.show('success', this.i18n.translate('kpiCatalog.toastApproved', { code: kpi.code }));
          this.refresh();
          return;
        }
        this.show('error', result.failed[0]?.message ?? this.localization.kpiCatalog.toastFailed);
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.show('error', this.errorText(error));
        if (error.status === 409 || error.status === 404) this.refresh();
      },
    });
  }

  protected approveSelectedBatch(): void {
    const ids = [...this.selectedIds()];
    if (ids.length === 0 || this.busy()) return;
    this.busy.set(true);
    this.api.approveBatch(ids).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.selected.set(null);
        if (result.failedCount === 0) {
          this.clearSelection();
          this.show(
            'success',
            this.i18n.translate('kpiCatalog.approveSuccess', { count: result.succeededCount }),
          );
          this.refresh();
          return;
        }
        this.selectedIds.set(new Set(result.failed.map((f) => f.id)));
        const reasons = result.failed.map((f) => `${f.code ?? f.id}: ${f.message}`).join('; ');
        const msgKey =
          result.succeededCount > 0 ? 'kpiCatalog.approvePartial' : 'kpiCatalog.approveAllFailed';
        this.show(
          'error',
          this.i18n.translate(msgKey, {
            succeeded: result.succeededCount,
            failed: result.failedCount,
            reasons,
          }),
        );
        if (result.succeededCount > 0) this.refresh();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.show('error', serverMessage(error) ?? this.errorText(error));
        if (error.status === 409 || error.status === 404) this.refresh();
      },
    });
  }

  protected rejectSelectedBatch(reason: string): void {
    const ids = [...this.selectedIds()];
    if (ids.length === 0 || this.busy()) return;
    this.busy.set(true);
    this.api.rejectBatch(ids, reason).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.rejectOpen.set(false);
        this.selected.set(null);
        if (result.failedCount === 0) {
          this.clearSelection();
          this.show(
            'success',
            this.i18n.translate('kpiCatalog.rejectSuccess', { count: result.succeededCount }),
          );
          this.refresh();
          return;
        }
        this.selectedIds.set(new Set(result.failed.map((f) => f.id)));
        const reasons = result.failed.map((f) => `${f.code ?? f.id}: ${f.message}`).join('; ');
        const msgKey =
          result.succeededCount > 0 ? 'kpiCatalog.rejectPartial' : 'kpiCatalog.rejectAllFailed';
        this.show(
          'error',
          this.i18n.translate(msgKey, {
            succeeded: result.succeededCount,
            failed: result.failedCount,
            reasons,
          }),
        );
        if (result.succeededCount > 0) this.refresh();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.show('error', serverMessage(error) ?? this.errorText(error));
        if (error.status === 409 || error.status === 404) this.refresh();
      },
    });
  }

  protected reactivateSelectedBatch(effectiveToPeriodId: string | null): void {
    const ids = [...this.selectedIds()];
    if (ids.length === 0 || this.busy()) return;
    this.busy.set(true);
    const request$ = this.isApprover()
      ? this.api.reactivateBatchDirect(ids, effectiveToPeriodId)
      : this.api.reactivateBatch(ids, effectiveToPeriodId);
    request$.subscribe({
      next: (result) => {
        this.busy.set(false);
        this.reactivateOpen.set(false);
        this.selected.set(null);
        if (result.failedCount === 0) {
          this.clearSelection();
          this.show(
            'success',
            this.i18n.translate('kpiCatalog.reactivateSuccess', { count: result.succeededCount }),
          );
          this.refresh();
          return;
        }
        this.selectedIds.set(new Set(result.failed.map((f) => f.id)));
        const reasons = result.failed.map((f) => `${f.code ?? f.id}: ${f.message}`).join('; ');
        const msgKey =
          result.succeededCount > 0
            ? 'kpiCatalog.reactivatePartial'
            : 'kpiCatalog.reactivateAllFailed';
        this.show(
          'error',
          this.i18n.translate(msgKey, {
            succeeded: result.succeededCount,
            failed: result.failedCount,
            reasons,
          }),
        );
        if (result.succeededCount > 0) this.refresh();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.show('error', serverMessage(error) ?? this.errorText(error));
        if (error.status === 409 || error.status === 404) this.refresh();
      },
    });
  }

  protected deactivateSelectedBatch(reason: string): void {
    const ids = [...this.selectedIds()];
    if (ids.length === 0 || this.busy()) return;
    this.busy.set(true);
    const request$ = this.isApprover()
      ? this.api.deactivateBatchDirect(ids, reason)
      : this.api.deactivateBatch(ids, reason);
    request$.subscribe({
      next: (result) => {
        this.busy.set(false);
        this.deactivateOpen.set(false);
        this.selected.set(null);
        if (result.failedCount === 0) {
          this.clearSelection();
          this.show(
            'success',
            this.i18n.translate('kpiCatalog.deactivateSuccess', { count: result.succeededCount }),
          );
          this.refresh();
          return;
        }
        this.selectedIds.set(new Set(result.failed.map((f) => f.id)));
        const reasons = result.failed.map((f) => `${f.code ?? f.id}: ${f.message}`).join('; ');
        const msgKey =
          result.succeededCount > 0
            ? 'kpiCatalog.deactivatePartial'
            : 'kpiCatalog.deactivateAllFailed';
        this.show(
          'error',
          this.i18n.translate(msgKey, {
            succeeded: result.succeededCount,
            failed: result.failedCount,
            reasons,
          }),
        );
        if (result.succeededCount > 0) this.refresh();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.show('error', serverMessage(error) ?? this.errorText(error));
        if (error.status === 409 || error.status === 404) this.refresh();
      },
    });
  }

  protected submitSelectedBatch(): void {
    const ids = [...this.selectedIds()];
    if (ids.length === 0 || this.busy()) return;
    this.busy.set(true);
    this.api.submitBatch(ids).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.selected.set(null);
        if (result.failedCount === 0) {
          this.clearSelection();
          this.show(
            'success',
            this.i18n.translate('kpiCatalog.bulkSuccess', { count: result.succeededCount }),
          );
          this.refresh();
          return;
        }
        this.selectedIds.set(new Set(result.failed.map((f) => f.id)));
        const reasons = result.failed.map((f) => `${f.code ?? f.id}: ${f.message}`).join('; ');
        const msgKey =
          result.succeededCount > 0 ? 'kpiCatalog.bulkPartial' : 'kpiCatalog.bulkAllFailed';
        this.show(
          'error',
          this.i18n.translate(msgKey, {
            succeeded: result.succeededCount,
            failed: result.failedCount,
            reasons,
          }),
        );
        if (result.succeededCount > 0) this.refresh();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.show('error', serverMessage(error) ?? this.errorText(error));
        if (error.status === 409 || error.status === 404) this.refresh();
      },
    });
  }

  private pruneSelection(items: readonly KpiDefinition[]): void {
    const current = this.selectedIds();
    if (current.size === 0) return;
    const eligibleIds = new Set(items.filter((k) => this.canSelectRow(k)).map((k) => k.id));
    const pruned = new Set([...current].filter((id) => eligibleIds.has(id)));
    if (pruned.size !== current.size) this.selectedIds.set(pruned);
  }

  protected setActive(kpi: KpiDefinition, status: 'ACTIVE' | 'INACTIVE'): void {
    this.changeStatus(kpi, status, 'kpiCatalog.toastStatusChanged');
  }

  private changeStatus(kpi: KpiDefinition, status: KpiStatus, toastKey: string): void {
    if (this.busy()) return;
    this.busy.set(true);
    const request$ = this.isApprover()
      ? this.api.changeStatusDirect(kpi.id, status)
      : this.api.changeStatus(kpi.id, status);
    request$.subscribe({
      next: () => {
        this.busy.set(false);
        this.selected.set(null);
        this.show('success', this.i18n.translate(toastKey, { code: kpi.code }));
        this.refresh();
      },
      error: (error: HttpErrorResponse) => {
        this.busy.set(false);
        this.show('error', this.errorText(error));
        if (error.status === 409 || error.status === 404) this.refresh();
      },
    });
  }

  private errorText(error: HttpErrorResponse): string {
    const text = this.localization.kpiCatalog;
    if (error.status === 422 && error.error?.errorCode === MAKER_CANNOT_BE_CHECKER)
      return text.toastMaker;
    if (error.status === 409) return text.toastConflict;
    if (error.status === 404) return text.toastNotFound;
    return serverMessage(error) ?? text.toastFailed;
  }

  // ---- Notices and storage ---------------------------------------------------------------------------

  protected dismissNotice(): void {
    clearTimeout(this.noticeTimer);
    this.notice.set(null);
  }

  private show(kind: 'success' | 'error', text: string): void {
    clearTimeout(this.noticeTimer);
    this.notice.set({ kind, text });
    this.noticeTimer = setTimeout(() => this.notice.set(null), NOTICE_MS);
  }
}
