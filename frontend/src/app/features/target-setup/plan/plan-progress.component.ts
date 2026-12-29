import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subscription } from 'rxjs';
import { BusinessDateService } from '../../../core/business-date.service';
import { PlanEmployee, YearPlan } from '../../../core/target-plan.models';
import { TargetPlanService } from '../../../core/target-plan.service';
import { ActionIconComponent } from '../../../shared/ui';
import { isSplit } from './plan-engine';
import { clockOf, isOver, rowsOf, Scope, SCOPES } from './progress/plan-forecast';
import { ProgressBoardComponent } from './progress/progress-board.component';
import { ProgressDetailComponent } from './progress/progress-detail.component';
import { ProgressImpactComponent } from './progress/progress-impact.component';
import { peopleOf, secondaryOf, sharesOf } from './progress/progress-people';
import { ProgressQuoteComponent } from './progress/progress-quote.component';
import { ProgressSecondaryComponent } from './progress/progress-secondary.component';
import { ProgressSharesComponent } from './progress/progress-shares.component';
import { ProgressText } from './progress/progress-text';
import { ProgressUnit, ProgressUnitsComponent } from './progress/progress-units.component';

/** Below this width the detail of a KPI stands over the list it is picked from. */
const STACKED = '(max-width: 1700px)';

/**
 * BM progress of a published year plan over the year or a quarter: where every KPI will end up against its target, how
 * fast it goes and who brings how much. The branch shows all its KPIs with the primary and the secondary targets in
 * tables of their own; a department, or one KPI of the branch, shows the KPIs beside the months of the picked one.
 * The rules are in `progress/plan-forecast.ts` and `progress/progress-people.ts`.
 */
@Component({
  selector: 'app-plan-progress',
  imports: [
    ActionIconComponent,
    ProgressBoardComponent,
    ProgressDetailComponent,
    ProgressImpactComponent,
    ProgressQuoteComponent,
    ProgressSecondaryComponent,
    ProgressSharesComponent,
    ProgressUnitsComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-progress.component.html',
  styleUrls: ['./plan-segments.scss', './plan-progress.component.scss'],
})
export class PlanProgressComponent extends ProgressText {
  private readonly api = inject(TargetPlanService);
  private readonly destroyRef = inject(DestroyRef);

  readonly plan = input.required<YearPlan>();
  readonly today = input<Date>(inject(BusinessDateService).today());

  protected readonly scopes = SCOPES;
  protected readonly scope = signal<Scope>(0);
  /** null = the branch. */
  private readonly unitId = signal<string | null>(null);
  protected readonly picked = signal<string | null>(null);
  /** The picked KPI of the branch is shown in full. */
  protected readonly opened = signal(false);
  private readonly detail = viewChild<ElementRef<HTMLElement>>('detail');

  /** Null while loading. */
  private readonly employees = signal<readonly PlanEmployee[] | null>(null);
  protected readonly failed = signal(false);
  private loadedYear: string | null = null;
  private request?: Subscription;

  protected readonly clock = computed(() => clockOf(this.plan().year, this.today()));

  private readonly people = computed(() => {
    const employees = this.employees();
    return employees && peopleOf(this.plan(), employees, this.scope(), this.clock());
  });
  private readonly secondary = computed(() => {
    const people = this.people();
    return people && secondaryOf(this.plan(), people);
  });

  protected readonly units = computed((): ProgressUnit[] => {
    const plan = this.plan();
    const lines = this.secondary();
    const rows = (id: string | null) => rowsOf(plan, id, this.scope(), this.clock());
    return [
      { id: null, name: this.text.branch, rows: rows(null), secondary: lines },
      ...plan.departments
        .map((d) => ({
          id: d.id,
          name: d.name,
          rows: rows(d.id),
          secondary: lines && lines.filter((l) => l.departmentId === d.id),
        }))
        .filter((d) => d.rows.length > 0),
    ];
  });

  protected readonly unit = computed(
    () => this.units().find((u) => u.id === this.unitId()) ?? this.units()[0],
  );

  /** The picked KPI, or the one that is worst off. */
  protected readonly row = computed(() => {
    const { rows } = this.unit();
    return rows.find((r) => r.kpi.kpiId === this.picked()) ?? rows[0] ?? null;
  });
  protected readonly hasForecast = computed(() =>
    this.unit().rows.some((r) => r.forecast.value !== null),
  );
  protected readonly over = computed(() => isOver(this.row()?.forecast));

  protected readonly departmentShares = computed(() => {
    const id = this.row()?.kpi.kpiId;
    return sharesOf(
      this.units().flatMap((u) => {
        const forecast = u.rows.find((r) => r.kpi.kpiId === id)?.forecast;
        return u.id !== null && forecast ? [{ id: u.id, name: u.name, forecast }] : [];
      }),
    );
  });

  /** The employees of the department for the picked KPI, once any of them has a result. */
  protected readonly employeeShares = computed(() => {
    const row = this.row();
    if (!row || !isSplit(row.kpi)) {
      return [];
    }
    const own = (this.people() ?? []).filter(
      (p) => p.kpiId === row.kpi.kpiId && p.departmentId === this.unit().id,
    );
    const measured = this.employees()?.some(
      (e) =>
        e.kpiId === row.kpi.kpiId &&
        e.departmentId === this.unit().id &&
        e.actualMonths.some((v) => v !== null),
    );
    return measured ? sharesOf(own) : [];
  });

  protected readonly dataTo = computed(() => {
    const today = this.today();
    const end = new Date(this.plan().year, 11, 31);
    return this.text.dataTo.replace('{date}', this.i18n.formatDate(today < end ? today : end));
  });

  constructor() {
    super();
    effect(() => {
      this.plan();
      untracked(() => this.load());
    });
  }

  protected load(): void {
    const { branchId, year } = this.plan();
    this.failed.set(false);
    // a plan that is only refreshed keeps its numbers until the new ones are here
    if (this.loadedYear !== `${branchId}/${year}`) {
      this.employees.set(null);
      this.loadedYear = `${branchId}/${year}`;
    }
    this.request?.unsubscribe();
    this.request = this.api
      .employees(branchId, year)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (rows) => this.employees.set(rows),
        error: () => this.failed.set(true),
      });
  }

  /** The branch (null) or a department, on a KPI when one was picked with it. */
  protected open(unitId: string | null, kpiId: string | null = null): void {
    this.unitId.set(unitId);
    this.opened.set(false);
    if (kpiId) {
      this.picked.set(kpiId);
    }
  }

  /** A KPI picked in the list beside its detail. */
  protected show(kpiId: string | null): void {
    this.picked.set(kpiId);
    if (matchMedia(STACKED).matches) {
      this.detail()?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
  }
}
