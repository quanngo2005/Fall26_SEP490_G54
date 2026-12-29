import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  inject,
  Injector,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { switchMap, throwError } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { DepartmentSummary } from '../../../core/department.models';
import { DepartmentService } from '../../../core/department.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { TargetSetup } from '../../../core/target-assignment.models';
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import { PlanVersionDetail } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { NotificationService } from '../../../core/notification.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { ActionIconComponent } from '../../../shared/ui';
import { FilterSegment, PlanFiltersComponent } from './plan-filters.component';
import { PlanCreateDialogComponent } from '../list/plan-create-dialog.component';
import { fetchAllPages } from '../../../core/period.utils';
import { PublishStepComponent } from '../publish-step/publish-step.component';
import {
  BRANCH_METHODS,
  BranchMethod,
  DEPT_METHODS,
  DeptMethod,
  MONTH_METHODS,
  MonthMethod,
  QUARTER_METHODS,
  QuarterMethod,
} from './plan-engine';
import { MONEY_UNITS, MoneyUnit, ROUND_STEPS } from './plan-number';
import { GridNotice } from './plan-grid.component';
import { PlanMonthComponent } from './plan-month.component';
import { PlanQuarterComponent } from './plan-quarter.component';
import { PlanAddKpiModalComponent } from './plan-add-kpi-modal.component';
import { PlanProgressComponent } from './plan-progress.component';
import { PlanVersionReviewComponent } from './plan-version-review.component';
import { PlanFilter, PlanView } from './plan-step';
import { PlanYearComponent } from './plan-year.component';
import { TargetPlanStore } from './target-plan.store';

type PlanStep = 'year' | 'quarter' | 'month' | 'publish';
type Menu = 'excel' | 'suggest' | 'display' | 'save' | null;

const NO_BRANCH = 'NO_BRANCH';

/**
 * SCR-STRAT-04 (year plan, D1): the BM sets the year of the branch and of every department, then the quarters, then
 * publishes. Cards per KPI or per department, red dots for
 * what is still empty, Excel-like grids, suggestions from the plan engine. Plans are created, listed and their saved
 * versions managed on the plan list (`/target-setup`); `?version=<id>` opens a saved version after loading.
 */
@Component({
  selector: 'app-target-plan-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    PlanAddKpiModalComponent,
    PlanProgressComponent,
    PlanVersionReviewComponent,
    PlanYearComponent,
    PlanQuarterComponent,
    PlanMonthComponent,
    PublishStepComponent,
    PlanCreateDialogComponent,
    PlanFiltersComponent,
    ActionIconComponent,
  ],
  providers: [TargetPlanStore],
  templateUrl: './target-plan-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../../shared/target/target-page.scss',
    './target-plan-page.component.scss',
    './target-plan-page.component.part2.scss',
    './target-plan-page.component.part3.scss',
    './plan-segments.scss',
    '../plan-buttons.scss',
  ],
})
export class TargetPlanPageComponent extends LocalizedComponent implements OnInit {
  protected readonly store = inject(TargetPlanStore);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly departmentApi = inject(DepartmentService);
  private readonly targetApi = inject(TargetAssignmentService);
  private readonly planApi = inject(TargetPlanService);
  private readonly notifications = inject(NotificationService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  private readonly yearCards = viewChild(PlanYearComponent);
  private readonly quarterCards = viewChild(PlanQuarterComponent);
  private readonly monthCards = viewChild(PlanMonthComponent);
  /** Last step of a version: the button that sends it stands in the heading. */
  protected readonly review = viewChild(PlanVersionReviewComponent);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly yearParam = signal<number | null>(null);
  protected readonly departments = signal<readonly DepartmentSummary[]>([]);
  protected readonly step = signal<PlanStep>('year');
  protected readonly view = signal<PlanView>('kpi');
  protected readonly filter = signal<PlanFilter>('all');
  protected readonly query = signal('');
  protected readonly group = signal('');
  protected readonly unit = signal('');
  protected readonly menu = signal<Menu>(null);
  protected readonly showImport = signal(false);
  protected readonly setup = signal<TargetSetup | null>(null);
  protected readonly confirmingPublish = signal(false);
  protected readonly publishing = signal(false);
  protected readonly publishError = signal<string | null>(null);
  protected readonly showAddKpi = signal(false);
  /** A published plan opens on its progress (target vs actual); "Plan" shows the published numbers by step. */
  protected readonly mode = signal<'progress' | 'plan'>('progress');
  protected readonly modes = ['progress', 'plan'] as const;
  /** Saved version to open once the plan is loaded (`?version=` from the plan list). */
  private pendingVersion: string | null = null;

  protected readonly views = ['kpi', 'dept'] as const;
  /** Quarter whose months are on screen (0-3). */
  protected readonly quarter = signal(0);

  protected readonly stepIds: readonly PlanStep[] = ['year', 'quarter', 'month', 'publish'];
  protected readonly branchMethods = BRANCH_METHODS;
  protected readonly deptMethods = DEPT_METHODS;
  protected readonly quarterMethods = QUARTER_METHODS;
  protected readonly monthMethods = MONTH_METHODS;
  protected readonly moneyUnits = MONEY_UNITS;
  protected readonly roundSteps = ROUND_STEPS;

  protected readonly title = computed(() =>
    this.localization.targetPlan.title.replace('{year}', `${this.yearParam() ?? ''}`),
  );
  protected readonly hasPlan = computed(() => (this.store.plan()?.status ?? 'NONE') !== 'NONE');
  /** The steps are on screen: not the progress of a published plan. */
  protected readonly showsSteps = computed(
    () => !this.store.isPublished() || this.mode() === 'plan' || this.store.isVersion(),
  );
  /** A department has KPIs: suggestions share the branch numbers out. */
  protected readonly sharesOut = computed(() =>
    this.store.kpis().some((k) => this.store.deptCells(k).length > 0),
  );
  protected readonly counts = this.store.counts;
  protected readonly yearDone = computed(
    () => this.counts().kpis > 0 && this.counts().yearDone === this.counts().kpis,
  );
  /** Progress shown on a step: done / total of its own rows (null when the step has none). */
  protected stepProgress(s: PlanStep): string | null {
    const c = this.counts();
    if (s === 'year') return `${c.yearDone}/${c.kpis}`;
    if (s === 'quarter') return `${c.quarterRows - c.quarterOpen}/${c.quarterRows}`;
    if (s === 'month') return `${c.monthEntered}/${c.monthRows}`;
    return null;
  }

  protected readonly quarterDone = computed(
    () => this.yearDone() && this.counts().quarterOpen === 0,
  );

  protected readonly monthDone = computed(
    () => this.quarterDone() && this.counts().monthEntered === this.counts().monthRows,
  );

  /** Toggle dots: KPIs / departments that still have something empty in the current step. */
  protected readonly dots = computed(() => {
    this.store.version();
    const kpis = this.store.kpis();
    if (this.step() === 'month') {
      const scopes = new Set(kpis.flatMap((k) => this.store.unenteredMonthScopes(k)));
      return {
        kpi: kpis.filter((k) => this.store.unenteredMonthScopes(k).length).length,
        dept: scopes.size,
      };
    }
    if (this.step() === 'quarter') {
      const scopes = new Set(kpis.flatMap((k) => this.store.openQuarterScopes(k)));
      return {
        kpi: kpis.filter((k) => this.store.openQuarterScopes(k).length).length,
        dept: scopes.size,
      };
    }
    return {
      kpi: kpis.filter((k) => !this.store.yearDone(k)).length,
      dept: [null, ...this.store.departments().map((d) => d.id)].filter((scope) =>
        kpis.some((k) =>
          scope === null ? k.year.value === null : this.store.missingDepts(k).includes(scope),
        ),
      ).length,
    };
  });

  protected readonly quarterTabs = computed(() => {
    this.store.version();
    const rows = this.store
      .kpis()
      .flatMap((kpi) => this.store.quarterScopes(kpi).map((scope) => ({ kpi, scope })));
    return [0, 1, 2, 3].map((q) => ({
      q,
      missing: new Set(
        rows.filter((r) => !this.store.monthQuarterEntered(r.kpi, r.scope, q)).map((r) => r.kpi),
      ).size,
      locked:
        this.store.isQuarterLocked(q + 1) ||
        [1, 2, 3].every((m) => this.store.isMonthLocked(q * 3 + m)),
    }));
  });

  private readonly facets = computed(
    () => this.activeStepCards()?.facets() ?? { total: 0, all: 0, open: 0, sug: 0, shown: 0 },
  );
  /** Statuses of the step with the KPIs each leaves; months carry no suggestion. */
  protected readonly segments = computed<FilterSegment[]>(() => {
    const t = this.localization.targetPlan.filter;
    const n = this.facets();
    return [
      { id: 'all', label: t.all, n: n.all },
      { id: 'open', label: t.open, n: n.open },
      ...(this.step() === 'month' ? [] : [{ id: 'sug', label: t.suggested, n: n.sug }]),
    ];
  });
  protected readonly filtered = computed(() => ({
    n: this.facets().shown,
    total: this.facets().total,
    label: this.localization.targetPlan.filters.shown,
  }));
  protected readonly groups = computed(() => [
    ...new Set(this.store.kpis().map((k) => k.groupName)),
  ]);
  protected readonly units = computed(() =>
    this.store.departments().map((d) => ({ value: d.id, label: d.name })),
  );

  protected readonly suggestedCount = computed(() => {
    this.store.version();
    const s = this.step();
    return s === 'quarter'
      ? this.store.suggestedQuarterCount()
      : s === 'month'
        ? this.store.monthClearCount()
        : this.counts().suggested;
  });

  protected readonly activeVersionName = computed(
    () => this.store.drafts().find((d) => d.id === this.store.activeDraftId())?.name ?? null,
  );

  ngOnInit(): void {
    this.pendingVersion = this.route.snapshot.queryParamMap.get('version');
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const year = Number(params.get('year'));
      this.yearParam.set(Number.isInteger(year) && year > 0 ? year : null);
      this.load();
    });
    this.notifications.targetChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.refreshPublished());
  }

  // ---------------------------------------------------------------- versions of the published plan

  /** The name of the version about to be made. */
  protected readonly versionName = signal('');
  protected readonly appliedVersion = computed(() =>
    this.store.plan()?.versions?.find((v) => v.status === 'APPLIED'),
  );
  /** The version still being made or waiting for the managers: opened instead of making another one. */
  protected readonly unfinishedVersion = computed(() =>
    this.store.plan()?.versions?.find((v) => v.status === 'DRAFT' || v.status === 'PENDING_DM'),
  );

  protected createVersion(name: string): void {
    this.planApi.createVersion(this.store.branchId()!, this.store.year(), name).subscribe({
      next: (version) => this.showVersion(version),
      error: (error: HttpErrorResponse) => this.versionFailed(error),
    });
  }

  protected openVersion(id: string): void {
    this.planApi.getVersion(id).subscribe({
      next: (version) => this.showVersion(version),
      error: (error: HttpErrorResponse) => this.versionFailed(error),
    });
  }

  /** A version opens in the same steps as a new year: a draft on the year, one waiting for managers on step 4. */
  private showVersion(version: PlanVersionDetail): void {
    this.versionName.set('');
    this.store.openPlanVersion(version);
    this.filter.set('all');
    this.goTo(version.status === 'DRAFT' ? 'year' : 'publish');
  }

  private versionFailed(error: HttpErrorResponse): void {
    const body = error.error as ApiResponse<unknown> | null;
    this.store.notify('error', body?.message || this.localization.targetPlan.loadFailed);
  }

  /** A version that was sent stays on screen with who has to confirm; one already in effect gives way to the plan. */
  protected onVersionSent(version: PlanVersionDetail): void {
    if (version.status === 'PENDING_DM') {
      this.store.openPlanVersion(version);
    } else {
      this.closeVersion();
    }
  }

  /** Back to the progress view, reloading the plan (its numbers and versions may have changed). */
  protected closeVersion(): void {
    this.store.closePlanVersion();
    this.mode.set('progress');
    this.load();
  }

  /** A department answered: a waiting version shows who is left, or gives way to the plan once it is in effect. */
  private refreshPublished(): void {
    const version = this.store.versionDetail();
    if (version?.status === 'PENDING_DM') {
      this.planApi
        .getVersion(version.id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (fresh) =>
            fresh.status === 'PENDING_DM' ? this.store.openPlanVersion(fresh) : this.closeVersion(),
          error: () => this.closeVersion(),
        });
    } else if (!version && this.store.isPublished()) {
      this.store
        .load(this.store.branchId()!, this.store.year())
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({ next: (plan) => this.store.setPlan(plan), error: () => undefined });
    }
  }

  /** Deletes a draft version, or cancels one waiting for the managers (nothing of it was written yet). */
  protected discardVersion(): void {
    const version = this.store.versionDetail();
    if (!version) {
      return;
    }
    const t = this.localization.targetPlan.version;
    const question =
      version.status === 'DRAFT'
        ? t.discardConfirm
        : t.cancelConfirm.replace('{n}', `${version.number}`);
    if (!window.confirm(question)) {
      return;
    }
    this.planApi.deleteVersion(version.id).subscribe({
      next: () => this.closeVersion(),
      error: (error: HttpErrorResponse) => this.versionFailed(error),
    });
  }

  protected load(): void {
    const year = this.yearParam();
    if (year === null) {
      this.failed.set(true);
      this.loading.set(false);
      return;
    }
    this.loading.set(true);
    this.failed.set(false);
    this.noAccess.set(false);
    fetchAllPages((page, pageSize) => this.departmentApi.list({ page, pageSize }))
      .pipe(
        switchMap((departments) => {
          this.departments.set(departments);
          const branchId = departments.find((d) => d.levelType === 'BRANCH')?.id ?? null;
          return branchId
            ? this.store.load(branchId, year)
            : throwError(() => new Error(NO_BRANCH));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (plan) => {
          this.store.setPlan(plan);
          this.store.loadDrafts();
          this.loading.set(false);
          this.openPendingVersion();
          this.openNewYearByDepartment();
          this.step.set(
            this.yearDone()
              ? this.quarterDone()
                ? this.monthDone()
                  ? 'publish'
                  : 'month'
                : 'quarter'
              : 'year',
          );
          if (this.step() === 'publish') {
            this.loadSetup();
          }
          this.openFirstPending();
        },
        error: (error: unknown) => {
          this.noAccess.set(
            (error instanceof Error && error.message === NO_BRANCH) ||
              (error instanceof HttpErrorResponse &&
                (error.status === 403 || error.status === 404)),
          );
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  /** A draft with KPIs no department has yet opens on the department view, where they are given out. */
  private openNewYearByDepartment(): void {
    const plan = this.store.plan();
    if (plan?.status === 'DRAFT' && (!plan.kpis.length || this.store.unassignedKpis().length)) {
      this.view.set('dept');
    }
  }

  private openPendingVersion(): void {
    const draftId = this.pendingVersion;
    this.pendingVersion = null;
    if (!draftId) {
      return;
    }
    // cleared from the URL so a reload does not apply the version again
    void this.router.navigate([], { relativeTo: this.route, queryParams: {}, replaceUrl: true });
    if (this.store.isDraft()) {
      this.store.openVersion(draftId);
    }
  }

  protected backToList(): void {
    void this.router.navigate(['/target-setup']);
  }

  protected onAddCatalog(kpiIds: string[]): void {
    this.store.updateKpis(kpiIds, []);
    this.showAddKpi.set(false);
  }

  // ---------------------------------------------------------------- saved versions

  protected saveNewVersion(): void {
    this.menu.set(null);
    this.store.saveVersion(null, false);
  }

  protected saveOpenVersion(): void {
    this.menu.set(null);
    this.store.saveVersion(null, true);
  }

  // ---------------------------------------------------------------- steps and views

  protected goTo(step: PlanStep): void {
    if ((step === 'quarter' || step === 'month') && !this.hasPlan()) {
      return;
    }
    this.step.set(step);
    this.store.notify('clear', this.refused);
    this.filter.set('all');
    this.menu.set(null);
    if (step === 'publish') {
      if (!this.store.isVersion()) {
        this.loadSetup();
      }
    } else {
      this.openFirstPending();
    }
  }

  protected setView(view: PlanView): void {
    this.view.set(view);
    this.openFirstPending();
  }

  private activeStepCards() {
    const s = this.step();
    return s === 'month'
      ? this.monthCards()
      : s === 'quarter'
        ? this.quarterCards()
        : this.yearCards();
  }

  private openFirstPending(): void {
    afterNextRender(() => this.activeStepCards()?.openFirstPending(), { injector: this.injector });
  }

  protected setFilter(status: string): void {
    this.filter.set(status as PlanFilter);
  }

  protected expandAll(): void {
    this.menu.set(null);
    this.activeStepCards()?.expandAll();
  }

  protected collapseAll(): void {
    this.menu.set(null);
    this.activeStepCards()?.collapseAll();
  }

  protected toggleMenu(menu: Menu): void {
    this.menu.update((m) => (m === menu ? null : menu));
  }

  // ---------------------------------------------------------------- toolbar actions

  protected fillEmpty(): void {
    const s = this.step();
    const n =
      s === 'month'
        ? this.store.fillEmptyMonths()
        : s === 'quarter'
          ? this.store.fillEmptyQuarters()
          : this.store.fillEmptyYear();
    this.menu.set(null);
    this.store.notify(
      'ok',
      n
        ? this.localization.targetPlan.filled.replace('{n}', `${n}`)
        : this.localization.targetPlan.nothingToFill,
    );
  }

  protected clearSuggested(): void {
    const t = this.localization.targetPlan;
    const n = this.suggestedCount();
    if (this.step() === 'month') {
      this.store.clearMonths();
    } else if (this.step() === 'quarter') {
      this.store.clearSuggestedQuarters();
    } else {
      this.store.clearSuggestedYear();
    }
    this.store.notify(
      'ok',
      (this.step() === 'month' ? t.monthStep.cleared : t.cleared).replace('{n}', `${n}`),
    );
  }

  protected setBranchMethod(value: string): void {
    this.store.setPrefs({ branchMethod: value as BranchMethod });
  }

  protected setDeptMethod(value: string): void {
    this.store.setPrefs({ deptMethod: value as DeptMethod });
  }

  protected setQuarterMethod(value: string): void {
    this.store.setPrefs({ quarterMethod: value as QuarterMethod });
  }

  protected setMonthMethod(value: string): void {
    this.store.setPrefs({ monthMethod: value as MonthMethod });
  }

  protected setPct(value: string): void {
    const n = Number(value.replace(',', '.'));
    if (Number.isFinite(n)) {
      this.store.setPrefs({ pct: n });
    }
  }

  protected setMoney(value: string): void {
    this.store.setPrefs({ money: value as MoneyUnit });
  }

  protected setStep(value: string): void {
    this.store.setPrefs({ moneyStep: Number(value) });
  }

  protected downloadTemplate(): void {
    const branchId = this.store.branchId();
    const year = this.store.year();
    this.menu.set(null);
    if (!branchId) {
      return;
    }
    this.planApi
      .downloadTemplate(branchId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (blob) => {
          const url = URL.createObjectURL(blob);
          const link = document.createElement('a');
          link.href = url;
          link.download = `Mau-nhap-chi-tieu-${year}.xlsx`;
          link.click();
          URL.revokeObjectURL(url);
        },
        error: () => this.store.notify('error', this.localization.targetPlan.templateFailed),
      });
  }

  protected openImport(): void {
    this.menu.set(null);
    this.showImport.set(true);
  }

  protected onImported(): void {
    this.showImport.set(false);
    this.store.forgetUndo();
    this.load();
  }

  // ---------------------------------------------------------------- publish

  private loadSetup(): void {
    const branchId = this.store.branchId();
    if (!branchId) {
      return;
    }
    this.targetApi
      .getSetup(branchId, this.store.year())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (setup) => this.setup.set(setup), error: () => this.setup.set(null) });
  }

  protected askPublish(): void {
    if (this.setup()?.canPublish) {
      this.publishError.set(null);
      this.confirmingPublish.set(true);
    }
  }

  protected cancelPublish(): void {
    this.confirmingPublish.set(false);
  }

  protected confirmPublish(): void {
    const branchYearId = this.setup()?.branchYearId;
    if (!branchYearId || this.publishing()) {
      return;
    }
    this.publishing.set(true);
    this.targetApi
      .publish(branchYearId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.publishing.set(false);
          this.confirmingPublish.set(false);
          // the published plan opens on its progress view
          this.load();
        },
        error: (error: HttpErrorResponse) => {
          this.publishing.set(false);
          this.confirmingPublish.set(false);
          const code = (error.error as ApiResponse<unknown> | undefined)?.errorCode;
          const t = this.localization.targetSetup;
          this.publishError.set(
            code === 'TARGET_PUBLISH_BLOCKED'
              ? t.publishBlocked
              : code === 'TARGET_INVALID_STATE'
                ? t.publishInvalidState
                : t.publishFailed,
          );
          this.loadSetup();
        },
      });
  }

  /** "10 triệu", "1 tỷ"… for a rounding step in VND. */
  protected roundLabel(step: number): string {
    const money = this.localization.targetPlan.money;
    return step >= 1e9 ? `${step / 1e9} ${money.ty}` : `${step / 1e6} ${money.trieu}`;
  }

  /** What the grid of this step refused, taken away when the step changes. */
  private refused = '';

  protected onNotify(notice: GridNotice): void {
    this.refused = notice.refused ? notice.text : '';
    this.store.notify(notice.kind, notice.text);
  }
}
