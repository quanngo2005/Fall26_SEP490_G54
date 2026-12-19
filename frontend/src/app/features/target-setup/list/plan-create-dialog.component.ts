import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, of, switchMap } from 'rxjs';
import { ApiResponse } from '../../../core/api-response.model';
import { EvaluationService } from '../../../core/evaluation.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanCatalogKpi, YearPlanSummary } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';

/** A year offered by the create dialog; a year with a status already has a plan and cannot be picked. */
export interface YearOption {
  year: number;
  status: YearPlanSummary['status'] | null;
}

type KpiSet = 'previous' | 'previousPlus' | 'empty';

/**
 * "Create plan" dialog of the plan list: the year (years with a plan are shown but disabled) and the KPI set, counted
 * from the catalogue of that year. Creates the year periods when the year has none, then the DRAFT plan.
 */
@Component({
  selector: 'app-plan-create-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-create-dialog.component.html',
  styleUrls: ['../../../shared/ui/ui-controls.scss', './plan-create-dialog.component.scss'],
})
export class PlanCreateDialogComponent extends LocalizedComponent implements OnInit {
  readonly branchId = input.required<string>();
  readonly years = input.required<readonly YearOption[]>();
  readonly initialYear = input.required<number>();
  readonly created = output<number>();
  readonly closed = output<void>();

  private readonly api = inject(TargetPlanService);
  private readonly evaluationApi = inject(EvaluationService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = signal(0);
  protected readonly set = signal<KpiSet>('previous');
  protected readonly catalog = signal<PlanCatalogKpi[] | null>(null);
  protected readonly hasYearPeriod = signal(true);
  protected readonly creating = signal(false);
  /** The KPIs that will be in the plan: the set's KPIs by default, then ticked one by one. */
  protected readonly picked = signal<string[]>([]);
  protected readonly previousKpis = computed(() =>
    (this.catalog() ?? []).filter((k) => k.hadPreviousYearTarget),
  );
  protected readonly newKpis = computed(() =>
    (this.catalog() ?? []).filter((k) => !k.hadPreviousYearTarget),
  );
  protected readonly error = signal<string | null>(null);

  protected readonly sets = computed(() => {
    const catalog = this.catalog() ?? [];
    return [
      {
        id: 'previous' as KpiSet,
        count: catalog.filter((k) => k.hadPreviousYearTarget).length,
        recommended: true,
      },
      { id: 'previousPlus' as KpiSet, count: catalog.length, recommended: false },
      { id: 'empty' as KpiSet, count: 0, recommended: false },
    ];
  });

  ngOnInit(): void {
    this.pickYear(this.initialYear());
  }

  protected pickYear(year: number): void {
    this.year.set(year);
    this.catalog.set(null);
    this.error.set(null);
    this.api
      .get(this.branchId(), year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (plan) => {
          if (this.year() === year) {
            this.catalog.set(plan.catalog);
            this.picked.set(this.defaults(this.set(), plan.catalog));
            this.hasYearPeriod.set(plan.hasYearPeriod);
          }
        },
        error: () => this.error.set(this.localization.targetPlan.create.loadFailed),
      });
  }

  protected pickSet(set: KpiSet): void {
    this.set.set(set);
    this.picked.set(this.defaults(set, this.catalog() ?? []));
  }

  protected toggleKpi(kpiId: string): void {
    this.picked.update((ids) =>
      ids.includes(kpiId) ? ids.filter((id) => id !== kpiId) : [...ids, kpiId],
    );
  }

  private defaults(set: KpiSet, catalog: readonly PlanCatalogKpi[]): string[] {
    return set === 'empty'
      ? []
      : catalog
          .filter((k) => set === 'previousPlus' || k.hadPreviousYearTarget)
          .map((k) => k.kpiId);
  }

  protected yearLabel(option: YearOption): string {
    return option.status
      ? this.localization.targetPlan.create.taken
          .replace('{year}', `${option.year}`)
          .replace('{status}', this.localization.targetPlan.list.status[option.status])
      : `${option.year}`;
  }

  protected submit(): void {
    const catalog = this.catalog();
    if (!catalog || this.creating()) {
      return;
    }
    const year = this.year();
    const ids = this.picked();
    const periods: Observable<unknown> = this.hasYearPeriod()
      ? of(null)
      : this.evaluationApi.createYearPeriods(year);
    this.creating.set(true);
    this.error.set(null);
    periods
      .pipe(
        switchMap(() => this.api.create(this.branchId(), year, ids)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.creating.set(false);
          this.created.emit(year);
        },
        error: (error: HttpErrorResponse) => {
          this.creating.set(false);
          this.error.set(
            (error.error as ApiResponse<unknown> | undefined)?.message ??
              this.localization.targetPlan.saveFailed,
          );
        },
      });
  }
}
