import { Component, computed, DestroyRef, inject, OnInit, signal, viewChild } from '@angular/core';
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
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { ImportBranchTargetModalComponent } from '../../target-overview/import-branch-target-modal/import-branch-target-modal.component';
import { fetchAllPages } from '../../target-overview/target-overview.utils';
import { PublishStepComponent } from '../publish-step/publish-step.component';
import {
  BRANCH_METHODS,
  BranchMethod,
  DEPT_METHODS,
  DeptMethod,
  QUARTER_METHODS,
  QuarterMethod,
} from './plan-engine';
import { MONEY_UNITS, MoneyUnit, ROUND_STEPS } from './plan-number';
import { GridNotice } from './plan-grid.component';
import { PlanQuarterComponent } from './plan-quarter.component';
import { PlanAddKpiModalComponent } from './plan-add-kpi-modal.component';
import { PlanMonthsModalComponent } from './plan-months-modal.component';
import { PlanProgressComponent } from './plan-progress.component';
import { PlanVersionEditorComponent } from './plan-version-editor.component';
import { PlanSetupWizardComponent } from './plan-setup-wizard.component';
import { PlanFilter, PlanView, PlanYearComponent } from './plan-year.component';
import { TargetPlanStore } from './target-plan.store';

type PlanStep = 'year' | 'quarter' | 'publish';
type Menu = 'excel' | 'suggest' | 'display' | 'save' | null;

const NO_BRANCH = 'NO_BRANCH';

/**
 * SCR-STRAT-04 (year plan, D1): the BM sets the year of the branch and of every department, then the quarters, then
 * publishes. Replaces the import → quarter split → allocation wizard. Cards per KPI or per department, red dots for
 * what is still empty, Excel-like grids, suggestions from the plan engine. Plans are created, listed and their saved
 * versions managed on the plan list (`/target-setup`); `?version=<id>` opens a saved version after loading.
 */
@Component({
  selector: 'app-target-plan-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    PlanAddKpiModalComponent,
    PlanMonthsModalComponent,
    PlanProgressComponent,
    PlanVersionEditorComponent,
    PlanSetupWizardComponent,
    PlanYearComponent,
    PlanQuarterComponent,
    PublishStepComponent,
    ImportBranchTargetModalComponent,
  ],
  providers: [TargetPlanStore],
  templateUrl: './target-plan-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../../shared/target/target-page.scss',
    './target-plan-page.component.scss',
    './target-plan-page.component.part2.scss',
  ],
})
export class TargetPlanPageComponent extends LocalizedComponent implements OnInit {
  protected readonly store = inject(TargetPlanStore);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly departmentApi = inject(DepartmentService);
  private readonly targetApi = inject(TargetAssignmentService);
  private readonly planApi = inject(TargetPlanService);
  private readonly destroyRef = inject(DestroyRef);

  private readonly yearCards = viewChild(PlanYearComponent);
  private readonly quarterCards = viewChild(PlanQuarterComponent);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly yearParam = signal<number | null>(null);
  protected readonly departments = signal<readonly DepartmentSummary[]>([]);
  protected readonly step = signal<PlanStep>('year');
  protected readonly view = signal<PlanView>('kpi');
  protected readonly filter = signal<PlanFilter>('all');
  protected readonly query = signal('');
  protected readonly menu = signal<Menu>(null);
  protected readonly showImport = signal(false);
  protected readonly setup = signal<TargetSetup | null>(null);
  protected readonly confirmingPublish = signal(false);
  protected readonly publishing = signal(false);
  protected readonly publishError = signal<string | null>(null);
  protected readonly showAddKpi = signal(false);
  protected readonly showMonths = signal(false);
  /** A published plan opens on its progress (target vs actual); "Plan" shows the published numbers by step. */
  protected readonly mode = signal<'progress' | 'plan'>('progress');
  protected readonly modes = ['progress', 'plan'] as const;
  /** The version being edited (or waiting for managers) in place of the progress view. */
  protected readonly editingVersion = signal<string | null>(null);
  /** Saved version to open once the plan is loaded (`?version=` from the plan list). */
  private pendingVersion: string | null = null;
  /** Opened once after a new year is created from the list (`?wizard=1`) or from the toolbar. */
  protected readonly showWizard = signal(false);

  protected readonly stepIds: readonly PlanStep[] = ['year', 'quarter', 'publish'];
  protected readonly branchMethods = BRANCH_METHODS;
  protected readonly deptMethods = DEPT_METHODS;
  protected readonly quarterMethods = QUARTER_METHODS;
  protected readonly moneyUnits = MONEY_UNITS;
  protected readonly roundSteps = ROUND_STEPS;

  protected readonly title = computed(() =>
    this.localization.targetPlan.title.replace('{year}', `${this.yearParam() ?? ''}`),
  );
  protected readonly hasPlan = computed(() => (this.store.plan()?.status ?? 'NONE') !== 'NONE');
  protected readonly counts = this.store.counts;
  protected readonly yearDone = computed(
    () => this.counts().kpis > 0 && this.counts().yearDone === this.counts().kpis,
  );
  /** Progress shown on a step: done / total of its own rows (null when the step has none). */
  protected stepProgress(s: PlanStep): string | null {
    const c = this.counts();
    if (s === 'year') return `${c.yearDone}/${c.kpis}`;
    if (s === 'quarter') return `${c.quarterRows - c.quarterOpen}/${c.quarterRows}`;
    return null;
  }

  protected readonly quarterDone = computed(
    () => this.yearDone() && this.counts().quarterOpen === 0,
  );

  /** Toggle dots: KPIs / departments that still have something empty in the current step. */
  protected readonly dots = computed(() => {
    this.store.version();
    const kpis = this.store.kpis();
    if (this.step() === 'quarter') {
      const scopes = new Set(kpis.flatMap((k) => this.store.openQuarterScopes(k)));
      return {
        kpi: kpis.filter((k) => this.store.openQuarterScopes(k).length).length,
        dept: scopes.size,
      };
    }
    const branchEmpty = kpis.some((k) => k.year.value === null);
    return {
      kpi: kpis.filter((k) => !this.store.yearDone(k)).length,
      dept: branchEmpty ? 1 : 0,
    };
  });

  protected readonly segments = computed(() => {
    const t = this.localization.targetPlan.filter;
    const c = this.counts();
    const quarter = this.step() === 'quarter';
    return [
      { id: 'all' as PlanFilter, label: t.all, n: quarter ? c.quarterRows : c.kpis },
      { id: 'open' as PlanFilter, label: t.open, n: quarter ? c.quarterOpen : c.kpis - c.yearDone },
      {
        id: 'sug' as PlanFilter,
        label: t.suggested,
        n: quarter ? this.store.suggestedQuarterCount() : c.suggested,
      },
    ];
  });

  protected readonly suggestedCount = computed(() => {
    this.store.version();
    return this.step() === 'quarter' ? this.store.suggestedQuarterCount() : this.counts().suggested;
  });

  protected readonly activeVersionName = computed(
    () => this.store.drafts().find((d) => d.id === this.store.activeDraftId())?.name ?? null,
  );

  ngOnInit(): void {
    this.pendingVersion = this.route.snapshot.queryParamMap.get('version');
    this.showWizard.set(this.route.snapshot.queryParamMap.get('wizard') === '1');
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const year = Number(params.get('year'));
      this.yearParam.set(Number.isInteger(year) && year > 0 ? year : null);
      this.load();
    });
  }

  protected createVersion(name: string): void {
    this.planApi.createVersion(this.store.branchId()!, this.store.year(), name).subscribe({
      next: (version) => this.editingVersion.set(version.id),
      error: (error: HttpErrorResponse) => {
        const body = error.error as ApiResponse<unknown> | null;
        this.store.message.set({
          kind: 'error',
          text: body?.message || this.localization.targetPlan.loadFailed,
        });
      },
    });
  }

  /** Back to the progress view, reloading the plan (its numbers and versions may have changed). */
  protected closeVersion(): void {
    this.editingVersion.set(null);
    this.load();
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
          this.showWizard.update((open) => open && plan.status === 'DRAFT' && plan.kpis.length > 0);
          this.openEmptyYearByDepartment();
          this.step.set(this.yearDone() ? (this.quarterDone() ? 'publish' : 'quarter') : 'year');
          if (this.step() === 'publish') {
            this.loadSetup();
          }
          queueMicrotask(() => this.openFirstPending());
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

  /** A year started with no KPI has nothing to pick per KPI: it opens on the department view. */
  private openEmptyYearByDepartment(): void {
    const plan = this.store.plan();
    if (plan?.status === 'DRAFT' && plan.kpis.length === 0) {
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
    if (step === 'quarter' && !this.hasPlan()) {
      return;
    }
    this.step.set(step);
    this.filter.set('all');
    if (step === 'publish') {
      this.loadSetup();
    } else {
      queueMicrotask(() => this.openFirstPending());
    }
  }

  protected toggleView(): void {
    this.view.update((v) => (v === 'kpi' ? 'dept' : 'kpi'));
    queueMicrotask(() => this.openFirstPending());
  }

  private openFirstPending(): void {
    (this.step() === 'quarter' ? this.quarterCards() : this.yearCards())?.openFirstPending();
  }

  protected expandAll(): void {
    (this.step() === 'quarter' ? this.quarterCards() : this.yearCards())?.expandAll();
  }

  protected collapseAll(): void {
    (this.step() === 'quarter' ? this.quarterCards() : this.yearCards())?.collapseAll();
  }

  protected toggleMenu(menu: Menu): void {
    this.menu.update((m) => (m === menu ? null : menu));
  }

  // ---------------------------------------------------------------- toolbar actions

  protected fillEmpty(): void {
    const n =
      this.step() === 'quarter' ? this.store.fillEmptyQuarters() : this.store.fillEmptyYear();
    this.menu.set(null);
    this.store.notify(
      'ok',
      n
        ? this.localization.targetPlan.filled.replace('{n}', `${n}`)
        : this.localization.targetPlan.nothingToFill,
    );
  }

  protected clearSuggested(): void {
    const n =
      this.step() === 'quarter'
        ? this.store.clearSuggestedQuarters()
        : this.store.clearSuggestedYear();
    this.store.notify(
      'ok',
      n
        ? this.localization.targetPlan.cleared.replace('{n}', `${n}`)
        : this.localization.targetPlan.nothingToClear,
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
          link.download = `KPI-Nam-Quy-${year}-mau.xlsx`;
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
          void this.router.navigate(['/target-overview']);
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

  protected onNotify(notice: GridNotice): void {
    this.store.notify(notice.kind, notice.text);
  }
}
