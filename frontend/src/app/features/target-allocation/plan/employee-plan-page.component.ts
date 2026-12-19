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
import { switchMap } from 'rxjs';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeePlanKpi } from '../../../core/employee-plan.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { MONEY_UNITS, MoneyUnit, ROUND_STEPS } from '../../target-setup/plan/plan-number';
import { GridNotice } from '../../target-setup/plan/plan-grid.component';
import {
  EmployeePlanCardsComponent,
  EmployeePlanFilter,
  EmployeePlanView,
} from './employee-plan-cards.component';
import { EmployeePlanReviewComponent } from './employee-plan-review.component';
import { EmployeeSecondaryModalComponent } from './employee-secondary-modal.component';
import {
  EMPLOYEE_METHODS,
  EMPLOYEE_QUARTER_METHODS,
  EmployeeMethod,
  EmployeePlanStore,
  EmployeeQuarterMethod,
} from './employee-plan.store';

export type EmployeePlanPageStep = 'year' | 'quarter' | 'review';
const STEPS: readonly EmployeePlanPageStep[] = ['year', 'quarter', 'review'];

/**
 * SCR-STRAT-05 (`/target-allocation/:year`): the department manager splits the department numbers the BM published
 * over the employees: 1 year per employee, 2 quarters per employee, 3 review and publish. Drafts save while totals are
 * short or over; only publishing blocks. `?version=` opens a saved version, `?step=` a step.
 */
@Component({
  selector: 'app-employee-plan-page',
  imports: [
    HeaderComponent,
    SidebarComponent,
    EmployeePlanCardsComponent,
    EmployeePlanReviewComponent,
    EmployeeSecondaryModalComponent,
  ],
  providers: [EmployeePlanStore],
  templateUrl: './employee-plan-page.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/workspace-page.scss',
    '../../../shared/target/target-page.scss',
    '../../target-setup/plan/target-plan-page.component.scss',
    '../../target-setup/plan/target-plan-page.component.part2.scss',
    './employee-plan-page.component.scss',
  ],
})
export class EmployeePlanPageComponent extends LocalizedComponent implements OnInit {
  protected readonly store = inject(EmployeePlanStore);
  private readonly employeeApi = inject(EmployeeService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly cards = viewChild(EmployeePlanCardsComponent);

  protected readonly loading = signal(true);
  protected readonly failed = signal(false);
  protected readonly noAccess = signal(false);
  protected readonly year = signal<number | null>(null);
  protected readonly step = signal<EmployeePlanPageStep>('year');
  protected readonly view = signal<EmployeePlanView>('kpi');
  protected readonly query = signal('');
  protected readonly filter = signal<EmployeePlanFilter>('all');
  protected readonly menu = signal<'save' | 'suggest' | 'display' | null>(null);
  protected readonly secondaryOpen = signal(false);

  protected readonly stepIds = STEPS;
  protected readonly employeeMethods = EMPLOYEE_METHODS;
  protected readonly quarterMethods = EMPLOYEE_QUARTER_METHODS;
  protected readonly moneyUnits = MONEY_UNITS;
  protected readonly roundSteps = ROUND_STEPS;

  protected readonly counts = this.store.counts;
  protected readonly activeVersionName = computed(
    () => this.store.drafts().find((d) => d.id === this.store.activeDraftId())?.name ?? null,
  );
  protected readonly yearDone = computed(
    () => this.counts().kpis > 0 && this.counts().yearDone === this.counts().kpis,
  );
  protected readonly quarterDone = computed(
    () => this.counts().kpis > 0 && this.counts().quarterDone === this.counts().kpis,
  );
  protected readonly suggestedCount = computed(() =>
    this.step() === 'quarter' ? this.counts().suggestedQuarter : this.counts().suggestedYear,
  );

  /** Filter segments of the toolbar with their counts (KPIs or employees, done or not in this step). */
  protected readonly segments = computed(() => {
    this.store.version();
    const t = this.localization.employeePlan.filter;
    const step = this.step() === 'quarter' ? 'quarter' : 'year';
    const kpis = this.store.kpis().filter((k) => step === 'year' || this.store.isSum(k));
    const done = (k: EmployeePlanKpi) =>
      step === 'year' ? this.store.yearDone(k) : this.store.quarterDone(k);
    const total = this.view() === 'kpi' ? kpis.length : this.store.employees().length;
    const finished =
      this.view() === 'kpi'
        ? kpis.filter(done).length
        : this.store
            .employees()
            .filter((e) =>
              kpis
                .filter((k) => k.employees.some((c) => c.employeeId === e.id))
                .every((k) =>
                  step === 'year'
                    ? this.store.yearOf(k, e.id) !== null
                    : this.store.quarterRowDone(k, e.id),
                ),
            ).length;
    return [
      { id: 'all' as const, label: t.all, n: total },
      { id: 'open' as const, label: t.open, n: total - finished },
      { id: 'done' as const, label: t.done, n: finished },
    ];
  });

  ngOnInit(): void {
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      this.year.set(Number(params.get('year')) || null);
      const step = this.route.snapshot.queryParamMap.get('step') as EmployeePlanPageStep | null;
      this.step.set(step && STEPS.includes(step) ? step : 'year');
      this.load();
    });
  }

  protected load(): void {
    const year = this.year();
    this.loading.set(true);
    this.failed.set(false);
    this.noAccess.set(false);
    if (!year) {
      this.failed.set(true);
      this.loading.set(false);
      return;
    }
    this.employeeApi
      .me()
      .pipe(
        switchMap((me) => this.store.load(me.departmentId, year)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.loading.set(false);
          this.store.loadDrafts();
          // back from a transfer: its result is shown once
          const notice = (history.state as { notice?: unknown } | null)?.notice;
          if (typeof notice === 'string') {
            this.store.notify('ok', notice);
            history.replaceState({ ...(history.state as object), notice: undefined }, '');
          }
          const version = this.route.snapshot.queryParamMap.get('version');
          if (version && !this.store.isSent()) {
            this.store.openVersion(version);
          }
          this.openFirstPending();
        },
        error: (error: unknown) => {
          this.noAccess.set(
            error instanceof HttpErrorResponse && (error.status === 403 || error.status === 404),
          );
          this.failed.set(true);
          this.loading.set(false);
        },
      });
  }

  /** Opens the first card with something left once the cards of the step are on screen. */
  private openFirstPending(): void {
    afterNextRender(() => this.cards()?.openFirstPending(), { injector: this.injector });
  }

  protected backToList(): void {
    void this.router.navigate(['/target-allocation']);
  }

  /** Moves an employee's targets to colleagues (sent year), with that employee picked when given. */
  protected openTransfer(employeeId?: string): void {
    void this.router.navigate(['/target-allocation', this.year(), 'transfer'], {
      queryParams: employeeId ? { from: employeeId } : {},
    });
  }

  protected goTo(step: EmployeePlanPageStep): void {
    this.step.set(step);
    this.menu.set(null);
    void this.router.navigate([], {
      queryParams: { step },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
    this.openFirstPending();
  }

  protected toggleView(): void {
    this.view.update((v) => (v === 'kpi' ? 'emp' : 'kpi'));
    this.openFirstPending();
  }

  protected toggleMenu(menu: 'save' | 'suggest' | 'display'): void {
    this.menu.update((m) => (m === menu ? null : menu));
  }

  protected expandAll(): void {
    this.cards()?.expandAll();
  }

  protected collapseAll(): void {
    this.cards()?.collapseAll();
  }

  protected stepProgress(step: EmployeePlanPageStep): string {
    const c = this.counts();
    return step === 'year'
      ? `${c.yearDone}/${c.kpis}`
      : step === 'quarter'
        ? `${c.quarterDone}/${c.kpis}`
        : '';
  }

  // ---------------------------------------------------------------- toolbar

  protected fillEmpty(): void {
    const n =
      this.step() === 'quarter' ? this.store.fillEmptyQuarters() : this.store.fillEmptyYear();
    this.menu.set(null);
    const t = this.localization.targetPlan;
    this.store.notify('ok', n ? t.filled.replace('{n}', `${n}`) : t.nothingToFill);
  }

  protected clearSuggested(): void {
    const t = this.localization.targetPlan;
    const n =
      this.step() === 'quarter'
        ? this.store.clearQuarters(() => true, false, t.clearSuggested)
        : this.store.clearSuggestedYear();
    this.store.notify('ok', n ? t.cleared.replace('{n}', `${n}`) : t.nothingToClear);
  }

  protected setEmployeeMethod(value: string): void {
    this.store.setPrefs({ employeeMethod: value as EmployeeMethod });
  }

  protected setQuarterMethod(value: string): void {
    this.store.setPrefs({ quarterMethod: value as EmployeeQuarterMethod });
  }

  protected setStep(value: string): void {
    this.store.setPrefs({ moneyStep: Number(value) });
  }

  protected setMoney(value: string): void {
    this.store.setPrefs({ money: value as MoneyUnit });
  }

  protected roundLabel(step: number): string {
    return `${step / 1e6} ${this.localization.targetPlan.money.trieu}`;
  }

  protected saveNewVersion(): void {
    this.menu.set(null);
    this.store.saveVersion(false);
  }

  protected saveOpenVersion(): void {
    this.menu.set(null);
    this.store.saveVersion(true);
  }

  protected splitDifference(kpi: EmployeePlanKpi): void {
    const n = this.store.splitDifference(kpi);
    const t = this.localization.targetPlan;
    this.store.notify('ok', n ? t.filled.replace('{n}', `${n}`) : t.nothingToFill);
  }

  protected onNotify(notice: GridNotice): void {
    this.store.notify(notice.kind, notice.text);
  }
}
