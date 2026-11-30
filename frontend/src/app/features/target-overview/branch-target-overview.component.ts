import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, input, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, ParamMap, Router } from '@angular/router';
import { forkJoin, of, switchMap } from 'rxjs';
import { ApiResponse } from '../../core/api-response.model';
import { AuthService } from '../../core/auth.service';
import { DepartmentService } from '../../core/department.service';
import { DepartmentSummary } from '../../core/department.models';
import { EmployeeService } from '../../core/employee.service';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import { EvaluationService } from '../../core/evaluation.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { KpiDefinition } from '../../core/kpi-definition.models';
import { KpiDefinitionService } from '../../core/kpi-definition.service';
import { normalizePermission } from '../../core/organization.guard';
import {
  DepartmentTargetDecisionRequest,
  DepartmentTargetHandover,
  DepartmentTargetHandovers,
  TargetAssignment,
  TargetSetup,
} from '../../core/target-assignment.models';
import { TargetAssignmentService } from '../../core/target-assignment.service';
import { RightDrawerComponent } from '../../shared/target/right-drawer/right-drawer.component';
import { ImportBranchTargetModalComponent } from './import-branch-target-modal/import-branch-target-modal.component';
import { KpiQuarterModalComponent } from './kpi-quarter-modal/kpi-quarter-modal.component';
import { AppNumberPipe } from '../../shared/pipes';
import { TargetCellComponent } from './target-cell.component';
import { TargetOverviewService } from '../../core/target-overview.service';
import {
  availableYears,
  buildAllocationHeatmap,
  buildBranchQuarterRows,
  buildDepartmentQuarterRows,
  ColumnFormat,
  columnFormat,
  fetchAllPages,
  findQuarterPeriod,
  findYearPeriod,
  groupKpiRows,
  HeatmapData,
  includesText,
  KpiQuarterRow,
} from './target-overview.utils';
import { SuggestButtonComponent } from '../../shared/target/suggest-button/suggest-button.component';

/** Grants "Thiết lập mục tiêu năm" (same permission the backend checks: target:manage). */
const TARGET_MANAGE_PERMISSION = 'TARGET_MANAGE';
const FULL_ACCESS_PERMISSION = 'FULL_ACCESS';

/**
 * W2/W8 strings. Pending merge into `core/i18n/localization.json` (`docs/plans/ta-v3-bm.pending.json`, section
 * `targetBm`) - cast narrowly here so the rest of the app keeps compiling before the merge; the heatmap tab and
 * drawer are the only things that read it, and they render on demand (tab click / row click), not on load.
 */
interface TargetBmOverviewText {
  readonly tabKpi: string;
  readonly tabHeatmap: string;
  readonly heatmapNote: string;
  readonly heatmapColDepartment: string;
  readonly heatmapLegendMatched: string;
  readonly heatmapLegendMismatch: string;
  readonly heatmapLegendNotEligible: string;
  readonly heatmapBelowThreshold: string;
  readonly heatmapLoading: string;
  readonly heatmapFailed: string;
  readonly heatmapRetry: string;
  readonly heatmapEmpty: string;
  readonly drawerYearCol: string;
  readonly drawerStatusCol: string;
  readonly drawerViewPerformance: string;
  readonly drawerRemindManager: string;
  readonly drawerRemindSending: string;
  readonly drawerRemindSent: string;
  readonly drawerEmpty: string;
}

const QUARTERS = [1, 2, 3, 4] as const;
type ViewMode = 'BRANCH' | 'DEPARTMENT';
/** The "Chia quý" filter: `MISMATCH` covers both `SHORT` and `OVER` row states. */
type SplitFilter = '' | 'MATCHED' | 'MISMATCH' | 'NOT_SPLIT' | 'FIXED';
/** W1 "Theo KPI" / W2 "Theo phòng (heatmap)" tab. */
type OverviewTab = 'KPI' | 'HEATMAP';
type ReminderState = 'IDLE' | 'SENDING' | 'SENT' | 'ERROR';

@Component({
  selector: 'app-branch-target-overview',
  imports: [
    SuggestButtonComponent,
    FormsModule,
    TargetCellComponent,
    ImportBranchTargetModalComponent,
    KpiQuarterModalComponent,
    AppNumberPipe,
    RightDrawerComponent,
  ],
  templateUrl: './branch-target-overview.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    '../../shared/target/target-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './target-overview.scss',
  ],
})
export class BranchTargetOverviewComponent extends LocalizedComponent implements OnInit {
  private readonly targetApi = inject(TargetAssignmentService);
  private readonly overviewApi = inject(TargetOverviewService);
  private readonly evaluationApi = inject(EvaluationService);
  private readonly kpiApi = inject(KpiDefinitionService);
  private readonly departmentApi = inject(DepartmentService);
  private readonly authApi = inject(AuthService);
  private readonly employeeApi = inject(EmployeeService);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute, { optional: true });
  private readonly destroyRef = inject(DestroyRef);

  protected readonly quarters = QUARTERS;

  /**
   * Department manager mode: the same overview, locked to the signed-in manager's own department (no branch
   * switch, heatmap, import or setup actions).
   */
  readonly departmentScope = input(false);
  private readonly ownDepartment = signal<{ id: string; name: string } | null>(null);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  /** Branch view only: the selected year has no imported branch-year yet. */
  protected readonly notImported = signal(false);
  protected readonly periods = signal<EvaluationPeriodOption[]>([]);
  private readonly kpis = signal<KpiDefinition[]>([]);
  private readonly departments = signal<DepartmentSummary[]>([]);
  private readonly rows = signal<KpiQuarterRow[]>([]);

  protected readonly year = signal<number | null>(null);
  protected readonly viewMode = signal<ViewMode>('BRANCH');
  protected readonly selectedDepartmentId = signal('');
  /** Filters the KPI rows by name or code. */
  protected readonly kpiSearch = signal('');
  protected readonly groupFilter = signal('');
  protected readonly splitFilter = signal<SplitFilter>('');
  protected readonly showImportModal = signal(false);
  /** KPI whose quarter split is open in SCR-STRAT-03.1-M1. */
  protected readonly quarterKpiId = signal<string | null>(null);
  /** G19: what "Thiết lập mục tiêu năm" does for the selected year (null = not loaded or no access). */
  protected readonly setup = signal<TargetSetup | null>(null);
  protected readonly handovers = signal<DepartmentTargetHandovers | null>(null);
  protected readonly handoverError = signal(false);
  protected readonly decidingHandover = signal(false);
  protected readonly decisionError = signal(false);
  protected readonly showingReturnForm = signal(false);
  protected readonly returnReason = signal('');
  protected readonly canAllocateEmployees = computed(() => {
    const handovers = this.handovers();
    return handovers !== null && (!handovers.current || handovers.current.status === 'CONFIRMED');
  });

  /** W1/W2 "Theo KPI" / "Theo phòng (heatmap)" toggle; the heatmap only applies to the branch scope. */
  protected readonly overviewTab = signal<OverviewTab>('KPI');
  protected readonly heatmapLoading = signal(false);
  protected readonly heatmapFailed = signal(false);
  protected readonly heatmap = signal<HeatmapData | null>(null);
  /** W8: department whose read-only drawer is open, or null when closed. */
  protected readonly drawerDepartmentId = signal<string | null>(null);
  protected readonly reminderState = signal<ReminderState>('IDLE');
  protected readonly reminderError = signal<string | null>(null);
  /** See `TargetBmOverviewText`: pending i18n keys, read only by the heatmap/drawer templates. */
  protected readonly bmText = computed(
    () => (this.localization as unknown as { targetBm: TargetBmOverviewText }).targetBm,
  );

  protected readonly branchId = computed(
    () => this.departments().find((d) => d.levelType === 'BRANCH')?.id ?? null,
  );
  protected readonly branchName = computed(
    () => this.departments().find((d) => d.levelType === 'BRANCH')?.name ?? '',
  );
  /** Title name: the manager's department in department mode, otherwise the branch. */
  protected readonly heading = computed(() =>
    this.departmentScope() ? (this.ownDepartment()?.name ?? '') : this.branchName(),
  );
  protected readonly canManageTargets = computed(() => {
    if (this.departmentScope()) {
      return false;
    }
    const permissions = this.authApi.currentUser()?.permissions ?? [];
    return permissions.some((p) => {
      const code = normalizePermission(p);
      return code === TARGET_MANAGE_PERMISSION || code === FULL_ACCESS_PERMISSION;
    });
  });

  protected readonly years = computed(() => availableYears(this.periods()));
  protected readonly departmentOptions = computed(() => {
    const branch = this.branchId();
    return this.departments().filter((d) => branch && d.parentDepartmentId === branch);
  });
  protected readonly selectedDepartmentName = computed(
    () =>
      (this.departmentScope() ? this.ownDepartment()?.name : null) ??
      this.departmentOptions().find((d) => d.id === this.selectedDepartmentId())?.name ??
      '',
  );
  protected readonly quarterKpi = computed(
    () => this.kpis().find((k) => k.id === this.quarterKpiId()) ?? null,
  );
  protected readonly groupOptions = computed(() => [
    ...new Set(this.rows().map((row) => row.groupName)),
  ]);
  protected readonly filteredRows = computed(() => {
    const query = this.kpiSearch().trim().toLowerCase();
    const group = this.groupFilter();
    const split = this.splitFilter();
    return this.rows().filter((row) => {
      const matchesSplit =
        !split ||
        (split === 'MISMATCH'
          ? row.state === 'SHORT' || row.state === 'OVER'
          : row.state === split);
      return (
        (!query || includesText(row.kpiName, query) || includesText(row.kpiCode, query)) &&
        (!group || row.groupName === group) &&
        matchesSplit
      );
    });
  });
  protected readonly groups = computed(() => groupKpiRows(this.filteredRows()));
  /** W8 drawer content: the open department's row from the current heatmap, or null. */
  protected readonly drawerDepartment = computed(() => {
    const id = this.drawerDepartmentId();
    if (!id) {
      return null;
    }
    return this.heatmap()?.rows.find((row) => row.departmentId === id) ?? null;
  });
  protected readonly heatmapColumns = computed(() => this.heatmap()?.columns ?? []);
  protected readonly heatmapRows = computed(() => this.heatmap()?.rows ?? []);
  protected readonly heatmapBelowThresholdTotal = computed(() =>
    this.heatmapRows().reduce((sum, row) => sum + row.mismatchCount, 0),
  );
  /** Counts from the current scope's rows, before the search / group / split filters. */
  protected readonly summary = computed(() => {
    const rows = this.rows();
    return {
      total: rows.length,
      matched: rows.filter((r) => r.state === 'MATCHED').length,
      mismatch: rows.filter((r) => r.state === 'SHORT' || r.state === 'OVER').length,
      notSplit: rows.filter((r) => r.state === 'NOT_SPLIT').length,
      fixed: rows.filter((r) => r.state === 'FIXED').length,
    };
  });
  protected readonly subtitle = computed(() => {
    const text = this.localization.targetOverview;
    const scope =
      this.viewMode() === 'BRANCH' ? text.summaryScopeBranch : this.selectedDepartmentName();
    const s = this.summary();
    return text.summaryLine
      .replace('{scope}', scope)
      .replace('{year}', `${this.year() ?? ''}`)
      .replace('{count}', `${s.total}`)
      .replace('{matched}', `${s.matched}`)
      .replace('{mismatch}', `${s.mismatch}`)
      .replace('{notSplit}', `${s.notSplit}`)
      .replace('{fixed}', `${s.fixed}`);
  });

  ngOnInit(): void {
    this.route?.queryParamMap?.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      if (this.periods().length > 0 && this.applyRequestedScope(params)) {
        this.reload();
      }
    });
    this.load();
  }

  protected load(): void {
    this.loading.set(true);
    this.failed.set(false);
    forkJoin({
      periods: this.evaluationApi.periods(),
      kpis: fetchAllPages((page, pageSize) => this.kpiApi.list({ page, pageSize })),
      departments: fetchAllPages((page, pageSize) => this.departmentApi.list({ page, pageSize })),
      own: this.departmentScope() ? this.employeeApi.me() : of(null),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ periods, kpis, departments, own }) => {
          if (own) {
            this.ownDepartment.set({ id: own.departmentId, name: own.departmentName });
            this.viewMode.set('DEPARTMENT');
            this.selectedDepartmentId.set(own.departmentId);
          }
          this.periods.set(periods);
          this.kpis.set(kpis);
          this.departments.set(departments);
          // Open on the current year when it has periods; a year only just created (next year) is not the default.
          const current = new Date().getFullYear();
          this.year.set(
            this.year() ?? (this.years().includes(current) ? current : (this.years()[0] ?? null)),
          );
          this.applyRequestedScope(this.route?.snapshot?.queryParamMap);
          this.reload();
        },
        error: () => {
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  /** G19: nothing imported yet -> import modal; a draft -> continue in the wizard; published -> no button. */
  protected openSetup(): void {
    const year = this.year();
    if (!this.canManageTargets() || !this.branchId() || year === null) {
      return;
    }
    if (this.setup()?.status === 'DRAFT') {
      void this.router.navigate(['/target-setup', year]);
      return;
    }
    this.showImportModal.set(true);
  }

  /** Always-visible "Nhập chỉ tiêu từ Excel": same modal, available until the year is published. */
  protected openImport(): void {
    if (this.canManageTargets() && this.branchId() && this.year() !== null) {
      this.showImportModal.set(true);
    }
  }

  protected closeImportModal(): void {
    this.showImportModal.set(false);
  }

  protected onImportCommitted(): void {
    this.showImportModal.set(false);
    const year = this.year();
    if (year !== null) {
      void this.router.navigate(['/target-setup', year]);
    }
  }

  /** "✦ Gợi ý chia quý": only for a target manager while the year's setup is still DRAFT. */
  protected goToQuarterSuggestion(): void {
    const year = this.year();
    if (this.canManageTargets() && year !== null) {
      void this.router.navigate(['/target-setup', year], {
        queryParams: { step: 2, suggest: 1 },
      });
    }
  }

  protected readonly creatingYear = signal(false);
  protected readonly periodMessage = signal<{ kind: 'success' | 'error'; text: string } | null>(
    null,
  );

  /** The year after the latest one that has periods: the only year that can be added from here. */
  protected readonly nextYear = computed(() => (this.years()[0] ?? new Date().getFullYear()) + 1);

  /** Creates the next year's periods (year, half-years, quarters) so its targets can be imported from Excel. */
  protected createNextYear(): void {
    const year = this.nextYear();
    if (this.creatingYear() || !this.canManageTargets()) {
      return;
    }
    this.creatingYear.set(true);
    this.periodMessage.set(null);
    this.evaluationApi
      .createYearPeriods(year)
      .pipe(
        switchMap(() => this.evaluationApi.periods()),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (periods) => {
          this.creatingYear.set(false);
          this.periods.set(periods);
          this.periodMessage.set({
            kind: 'success',
            text: this.i18n.translate('targetOverview.createYearDone', { year }),
          });
          this.selectYear(year);
        },
        error: (error: HttpErrorResponse) => {
          this.creatingYear.set(false);
          const key = error.status === 409 ? 'createYearExists' : 'createYearFailed';
          this.periodMessage.set({
            kind: 'error',
            text: this.i18n.translate(`targetOverview.${key}`, { year }),
          });
        },
      });
  }

  /** Department mode: continue to the employee allocation screen for the selected year. */
  protected goToEmployeeAllocation(): void {
    if (!this.canAllocateEmployees()) {
      return;
    }
    void this.router.navigate(['/target-allocation'], { queryParams: { year: this.year() } });
  }

  protected selectYear(year: number): void {
    this.year.set(year);
    if (this.route) {
      void this.router.navigate([], {
        relativeTo: this.route,
        queryParams: { year },
        queryParamsHandling: 'merge',
        replaceUrl: true,
      });
    }
    this.reload();
  }

  private applyRequestedScope(params: ParamMap | undefined): boolean {
    const year = Number(params?.get('year'));
    const departmentId = params?.get('departmentId');
    let changed = false;
    if (this.years().includes(year) && year !== this.year()) {
      this.year.set(year);
      changed = true;
    }
    if (
      !this.departmentScope() &&
      departmentId &&
      departmentId !== this.selectedDepartmentId() &&
      this.departmentOptions().some((department) => department.id === departmentId)
    ) {
      this.selectedDepartmentId.set(departmentId);
      this.viewMode.set('DEPARTMENT');
      changed = true;
    }
    return changed;
  }

  protected decideHandover(decision: DepartmentTargetDecisionRequest['decision']): void {
    const current = this.handovers()?.current;
    const reason = decision === 'RETURNED' ? this.returnReason().trim() : null;
    if (
      !this.departmentScope() ||
      !current ||
      current.status !== 'PENDING' ||
      this.decidingHandover() ||
      (decision === 'RETURNED' && !reason)
    ) {
      return;
    }
    this.decidingHandover.set(true);
    this.decisionError.set(false);
    this.targetApi
      .decideDepartmentHandover(current.departmentId, {
        year: current.year,
        handoverId: current.id,
        decision,
        reason,
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.decidingHandover.set(false);
          if (this.handovers()?.current?.id === current.id) {
            this.handovers.set({ current: result, history: this.handovers()?.history ?? [] });
            this.showingReturnForm.set(false);
            this.returnReason.set('');
          }
        },
        error: (error: HttpErrorResponse) => {
          this.decidingHandover.set(false);
          if (
            this.year() === current.year &&
            this.selectedDepartmentId() === current.departmentId
          ) {
            if (error.status === 409) {
              this.loadHandovers(current.departmentId, current.year);
            }
            this.decisionError.set(true);
          }
        },
      });
  }

  protected handoverStatus(row: DepartmentTargetHandover): string {
    const text = this.localization.targetOverview.handover;
    switch (row.status) {
      case 'PENDING':
        return text.pending;
      case 'RETURNED':
        return text.returned;
      case 'CONFIRMED':
        return text.confirmed;
    }
  }

  protected selectViewMode(mode: ViewMode): void {
    if (this.viewMode() === mode) {
      return;
    }
    this.viewMode.set(mode);
    this.loading.set(true);
    this.failed.set(false);
    if (mode === 'DEPARTMENT') {
      this.notImported.set(false);
      if (!this.selectedDepartmentId()) {
        this.selectedDepartmentId.set(this.departmentOptions()[0]?.id ?? '');
      }
      this.loadDepartmentTable();
    } else {
      this.loadBranchSetupAndTable();
    }
  }

  protected selectDepartment(id: string): void {
    this.selectedDepartmentId.set(id);
    this.loading.set(true);
    this.failed.set(false);
    this.loadDepartmentTable();
  }

  /** W1/W2 tab: loads the heatmap data once, the first time "Theo phòng (heatmap)" is opened for this year. */
  protected selectOverviewTab(tab: OverviewTab): void {
    if (this.overviewTab() === tab) {
      return;
    }
    this.overviewTab.set(tab);
    if (tab === 'HEATMAP' && !this.heatmap() && !this.heatmapLoading()) {
      this.loadHeatmap();
    }
  }

  private loadHeatmap(): void {
    const branchYearId = this.setup()?.branchYearId;
    if (!branchYearId) {
      this.heatmap.set({ columns: [], rows: [] });
      return;
    }
    this.heatmapLoading.set(true);
    this.heatmapFailed.set(false);
    this.targetApi
      .getAllAllocations(branchYearId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (allocations) => {
          this.heatmap.set(
            buildAllocationHeatmap(allocations, this.rows(), this.departmentOptions()),
          );
          this.heatmapLoading.set(false);
        },
        error: () => {
          this.heatmapFailed.set(true);
          this.heatmapLoading.set(false);
        },
      });
  }

  /** W8: opens the read-only department drawer from a heatmap row. */
  protected openDepartmentDrawer(departmentId: string): void {
    this.drawerDepartmentId.set(departmentId);
    this.reminderState.set('IDLE');
    this.reminderError.set(null);
  }

  protected closeDepartmentDrawer(): void {
    this.drawerDepartmentId.set(null);
  }

  /** W8 "Xem hiệu suất phòng": switches to the department view for the drawer's department. */
  protected viewDepartmentPerformance(): void {
    const departmentId = this.drawerDepartmentId();
    if (!departmentId) {
      return;
    }
    this.closeDepartmentDrawer();
    this.selectedDepartmentId.set(departmentId);
    this.selectViewMode('DEPARTMENT');
  }

  /**
   * W8 "Nhắc Trưởng phòng". The endpoint is not in `TARGET_ALLOCATION_CONTRACT.md` yet (see
   * `TargetOverviewService`); shows the real success/error response, never a fabricated success.
   */
  protected remindDepartmentManager(): void {
    const departmentId = this.drawerDepartmentId();
    const branchYearId = this.setup()?.branchYearId;
    if (!departmentId || !branchYearId || this.reminderState() === 'SENDING') {
      return;
    }
    this.reminderState.set('SENDING');
    this.reminderError.set(null);
    this.overviewApi
      .remindDepartmentManager(branchYearId, departmentId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.reminderState.set('SENT'),
        error: (error: HttpErrorResponse) => {
          this.reminderState.set('ERROR');
          const body = error.error as ApiResponse<unknown> | undefined;
          const traceId = body?.traceId ? ` (TraceID: ${body.traceId})` : '';
          this.reminderError.set(
            (body?.message || this.localization.targetOverview.loadFailed) + traceId,
          );
        },
      });
  }

  /** The row's own unit + divisor, from its year, quarter and last-year values. */
  protected rowFormat(row: KpiQuarterRow): ColumnFormat {
    const labels = {
      billionVnd: this.localization.targetOverview.unitBillionVnd,
      millionVnd: this.localization.targetOverview.unitMillionVnd,
    };
    return columnFormat(row.unit, [row.year, ...row.quarters, row.previousYear ?? 'NONE'], labels);
  }

  /** `row.diff` shown in the row's own display unit (tỷ/triệu VND, % ...). */
  protected diffAmount(row: KpiQuarterRow, format: ColumnFormat): number {
    return Math.round((row.diff / format.divisor) * 100) / 100;
  }

  /** A percentage rounded to 1 decimal. */
  protected pct(value: number): number {
    return Math.round(value * 10) / 10;
  }

  private reload(): void {
    this.loading.set(true);
    this.failed.set(false);
    if (this.viewMode() === 'DEPARTMENT') {
      this.loadDepartmentTable();
    } else {
      this.loadBranchSetupAndTable();
    }
  }

  /** Reuses the one `getSetup` call for both the header state and, in the branch view, the table rows. */
  private loadBranchSetupAndTable(): void {
    const branchId = this.branchId();
    const year = this.year();
    this.setup.set(null);
    this.notImported.set(false);
    if (!branchId || year === null) {
      this.rows.set([]);
      this.loading.set(false);
      return;
    }
    this.targetApi
      .getSetup(branchId, year)
      .pipe(
        switchMap((setup) => {
          if (this.year() !== year) {
            return of(null);
          }
          this.setup.set(setup);
          if (!setup.branchYearId) {
            this.notImported.set(true);
            return of(null);
          }
          return this.targetApi.getQuarterSplit(setup.branchYearId);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (split) => {
          this.rows.set(split ? buildBranchQuarterRows(split.rows) : []);
          this.loading.set(false);
        },
        error: () => {
          this.setup.set(null);
          this.failed.set(true);
          this.rows.set([]);
          this.loading.set(false);
        },
      });
  }

  private loadDepartmentTable(): void {
    const year = this.year();
    const departmentId = this.selectedDepartmentId();
    this.loadHeaderSetup();
    if (year === null || !departmentId) {
      this.rows.set([]);
      this.loading.set(false);
      return;
    }
    this.showingReturnForm.set(false);
    this.returnReason.set('');
    this.decisionError.set(false);
    this.loadHandovers(departmentId, year);
    const yearPeriod = findYearPeriod(this.periods(), year);
    const quarterPeriods = QUARTERS.map((q) => findQuarterPeriod(this.periods(), year, q));
    const previousYearPeriod = findYearPeriod(this.periods(), year - 1);
    const list = (period: EvaluationPeriodOption | undefined) =>
      period
        ? this.targetApi.list({ departmentId, evaluationPeriodId: period.id })
        : of([] as TargetAssignment[]);

    forkJoin({
      yearRows: list(yearPeriod),
      quarterRows: forkJoin(quarterPeriods.map((p) => list(p))),
      previousYearRows: list(previousYearPeriod),
    })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: ({ yearRows, quarterRows, previousYearRows }) => {
          if (
            this.year() !== year ||
            this.selectedDepartmentId() !== departmentId ||
            this.viewMode() !== 'DEPARTMENT'
          )
            return;
          this.rows.set(
            buildDepartmentQuarterRows(
              this.kpis(),
              departmentId,
              yearRows,
              quarterRows,
              previousYearRows,
            ),
          );
          this.loading.set(false);
        },
        error: () => {
          if (
            this.year() !== year ||
            this.selectedDepartmentId() !== departmentId ||
            this.viewMode() !== 'DEPARTMENT'
          )
            return;
          this.failed.set(true);
          this.rows.set([]);
          this.loading.set(false);
        },
      });
  }

  protected loadHandovers(departmentId: string, year: number): void {
    this.handovers.set(null);
    this.handoverError.set(false);
    const department = this.departments().find((item) => item.id === departmentId);
    if (department?.levelType !== 'DEPARTMENT') {
      return;
    }
    this.targetApi
      .getDepartmentHandovers(departmentId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (handovers) => {
          if (this.year() === year && this.selectedDepartmentId() === departmentId) {
            this.handovers.set(handovers);
          }
        },
        error: () => {
          if (this.year() === year && this.selectedDepartmentId() === departmentId) {
            this.handoverError.set(true);
          }
        },
      });
  }

  /** Department view: `setup` is only needed for the "Gợi ý chia quý" / setup header actions. */
  private loadHeaderSetup(): void {
    const branchId = this.branchId();
    const year = this.year();
    this.setup.set(null);
    if (!this.canManageTargets() || !branchId || year === null) {
      return;
    }
    this.targetApi
      .getSetup(branchId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (setup) => {
          if (this.year() === year) {
            this.setup.set(setup);
          }
        },
        error: () => this.setup.set(null),
      });
  }
}
