import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { of, switchMap, tap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { YearPlan } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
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
import {
  defaultSelection,
  hasDepartments,
  matrixState,
  MatrixState,
  MissingMonths,
  monthRows,
  quarterRows,
  WizardMethods,
  yearCells,
} from './plan-wizard';

/** What the wizard wrote: cells, quarter rows, month rows, and the quarters left for the BM to type. */
export interface WizardResult {
  cells: number;
  quarters: number;
  months: number;
  missing: MissingMonths[];
}

/**
 * New-year setup (docs/plans/TARGET_LOCK_FLEX_PLAN.md, 8c): step 1 ticks which department gets which KPI (last
 * year's pairs ticked, staffed new pairs suggested, unstaffed ones locked); step 2 picks how the numbers are
 * suggested (year, departments, quarters, months); step 3 writes them and lists the quarters still needing months.
 */
@Component({
  selector: 'app-plan-setup-wizard',
  templateUrl: './plan-setup-wizard.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/modal.scss',
    './plan-setup-wizard.component.scss',
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanSetupWizardComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(TargetPlanService);

  readonly plan = input.required<YearPlan>();
  readonly moneyStep = input(1e7);
  /** The plan after the wizard wrote its numbers. */
  readonly applied = output<YearPlan>();
  readonly closed = output<void>();

  protected readonly branchMethods = BRANCH_METHODS.filter((m) => m !== 'MANUAL');
  protected readonly deptMethods = DEPT_METHODS;
  protected readonly quarterMethods = QUARTER_METHODS;
  protected readonly monthMethods = MONTH_METHODS;

  protected readonly step = signal<1 | 2 | 3>(1);
  protected readonly selection = signal<Record<string, string[]>>({});
  protected readonly methods = signal<Omit<WizardMethods, 'moneyStep'>>({
    branch: 'PCT_ACTUAL',
    pct: 10,
    dept: 'MOMENTUM_FLOOR',
    quarter: 'SEASON_PREV',
    month: 'MONTH_PREV',
  });
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly result = signal<WizardResult | null>(null);

  protected readonly kpis = computed(() => this.plan().kpis.filter(hasDepartments));
  protected readonly departmentNames = computed(
    () => new Map(this.plan().departments.map((d) => [d.id, d.name])),
  );

  ngOnInit(): void {
    this.selection.set(defaultSelection(this.plan()));
  }

  protected state(kpiId: string, departmentId: string): MatrixState {
    const kpi = this.plan().kpis.find((k) => k.kpiId === kpiId)!;
    return matrixState(kpi, departmentId, this.plan().year - 1);
  }

  protected ticked(kpiId: string, departmentId: string): boolean {
    return (this.selection()[kpiId] ?? []).includes(departmentId);
  }

  protected toggle(kpiId: string, departmentId: string): void {
    this.selection.update((all) => {
      const current = all[kpiId] ?? [];
      return {
        ...all,
        [kpiId]: current.includes(departmentId)
          ? current.filter((d) => d !== departmentId)
          : [...current, departmentId],
      };
    });
  }

  protected setMethod(key: 'branch' | 'dept' | 'quarter' | 'month', value: string): void {
    this.methods.update((m) => ({
      ...m,
      branch: key === 'branch' ? (value as BranchMethod) : m.branch,
      dept: key === 'dept' ? (value as DeptMethod) : m.dept,
      quarter: key === 'quarter' ? (value as QuarterMethod) : m.quarter,
      month: key === 'month' ? (value as MonthMethod) : m.month,
    }));
  }

  protected setPct(text: string): void {
    const pct = Number(text.replace(',', '.'));
    if (Number.isFinite(pct)) {
      this.methods.update((m) => ({ ...m, pct }));
    }
  }

  protected scopeName(scope: string | null): string {
    return scope === null
      ? this.localization.targetPlan.months.branch
      : (this.departmentNames().get(scope) ?? scope);
  }

  /** Writes the year numbers, then the quarters of the new numbers, then their months; each step reads the plan back. */
  protected run(): void {
    const m: WizardMethods = { ...this.methods(), moneyStep: this.moneyStep() };
    const plan = this.plan();
    const counts: WizardResult = { cells: 0, quarters: 0, months: 0, missing: [] };
    const cells = yearCells(plan, this.selection(), m);
    counts.cells = cells.length;
    this.busy.set(true);
    this.error.set(null);
    (cells.length ? this.api.saveCells(plan.branchId, plan.year, cells) : of(plan))
      .pipe(
        switchMap((p) => {
          const rows = quarterRows(p, m);
          counts.quarters = rows.length;
          return rows.length ? this.api.saveQuarters(p.branchId, p.year, rows) : of(p);
        }),
        switchMap((p) => {
          const { rows, missing } = monthRows(p, m);
          counts.months = rows.length;
          counts.missing = missing;
          return rows.length ? this.api.saveMonths(p.branchId, p.year, rows) : of(p);
        }),
        tap((p) => this.applied.emit(p)),
      )
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.result.set(counts);
          this.step.set(3);
        },
        error: (error: HttpErrorResponse) => {
          this.busy.set(false);
          const body = error.error as ApiResponse<unknown> | null;
          this.error.set(body?.message || this.localization.targetPlan.saveFailed);
        },
      });
  }
}
