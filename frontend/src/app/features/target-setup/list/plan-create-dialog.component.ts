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
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import { YearPlanSummary } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { CheckedPlanFile, PlanFileComponent } from './plan-file.component';

/** A year offered by the create dialog; a year with a status already has a plan and cannot be picked. */
export interface YearOption {
  year: number;
  status: YearPlanSummary['status'] | null;
}

/**
 * "Create plan" dialog of the plan list: the year (years with a plan are shown but disabled) and, when there is one, the
 * Excel file with the assigned targets. Creates the year periods when the year has none, then the DRAFT plan: with the
 * KPIs and branch numbers of the file, or with last year's KPIs and no number. With `importYear` it only imports the
 * file into that draft year.
 */
@Component({
  selector: 'app-plan-create-dialog',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [PlanFileComponent],
  templateUrl: './plan-create-dialog.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/modal.scss',
    './plan-create-dialog.component.scss',
    '../plan-buttons.scss',
  ],
})
export class PlanCreateDialogComponent extends LocalizedComponent implements OnInit {
  readonly branchId = input.required<string>();
  readonly years = input<readonly YearOption[]>([]);
  readonly initialYear = input(0);
  /** The draft year to import into; null to create a plan. */
  readonly importYear = input<number | null>(null);
  readonly created = output<number>();
  readonly closed = output<void>();

  private readonly api = inject(TargetPlanService);
  private readonly targetApi = inject(TargetAssignmentService);
  private readonly evaluationApi = inject(EvaluationService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly year = signal(0);
  protected readonly file = signal<CheckedPlanFile | null>(null);
  protected readonly fileBlocked = signal(false);
  private readonly hasYearPeriod = signal(true);
  /** The year has been read, so the plan can be created. */
  protected readonly ready = signal(false);
  /** Without a file the plan starts with the KPIs that had a target the year before. */
  private readonly lastYearKpis = signal<string[]>([]);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly submitLabel = computed(() => {
    const text = this.localization.targetPlan.create;
    const file = this.file();
    const importing = this.importYear() !== null;
    const kept = this.lastYearKpis().length;
    if (!file && !importing) {
      return kept && !this.fileBlocked()
        ? text.submitWithFile.replace('{n}', `${kept}`)
        : text.submit;
    }
    const label = file?.invalid
      ? text.submitValidOnly
      : importing
        ? text.importSubmit
        : text.submitWithFile;
    return label.replace('{n}', `${file?.valid ?? 0}`);
  });

  ngOnInit(): void {
    const importYear = this.importYear();
    if (importYear === null) {
      this.pickYear(this.initialYear());
    } else {
      this.year.set(importYear);
      this.ready.set(true);
    }
  }

  protected pickYear(year: number): void {
    this.year.set(year);
    this.ready.set(false);
    this.lastYearKpis.set([]);
    this.error.set(null);
    this.api
      .get(this.branchId(), year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (plan) => {
          if (this.year() === year) {
            this.hasYearPeriod.set(plan.hasYearPeriod);
            this.lastYearKpis.set(
              plan.catalog.filter((k) => k.hadPreviousYearTarget).map((k) => k.kpiId),
            );
            this.ready.set(true);
          }
        },
        error: () => this.error.set(this.localization.targetPlan.create.loadFailed),
      });
  }

  protected yearLabel(option: YearOption): string {
    return option.status
      ? this.localization.targetPlan.create.taken
          .replace('{year}', `${option.year}`)
          .replace('{status}', this.localization.targetPlan.list.status[option.status])
      : `${option.year}`;
  }

  protected submit(): void {
    if (!this.ready() || this.saving()) {
      return;
    }
    const year = this.year();
    const checked = this.file();
    const periods: Observable<unknown> = this.hasYearPeriod()
      ? of(null)
      : this.evaluationApi.createYearPeriods(year);
    this.saving.set(true);
    this.error.set(null);
    periods
      .pipe(
        switchMap((): Observable<unknown> => {
          this.hasYearPeriod.set(true);
          return checked
            ? this.targetApi.importCommit(this.branchId(), year, checked.file, checked.removeOthers)
            : this.api.create(this.branchId(), year, this.lastYearKpis());
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.saving.set(false);
          this.created.emit(year);
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.error.set(
            (error.error as ApiResponse<unknown> | undefined)?.message ??
              this.localization.targetPlan.saveFailed,
          );
        },
      });
  }
}
