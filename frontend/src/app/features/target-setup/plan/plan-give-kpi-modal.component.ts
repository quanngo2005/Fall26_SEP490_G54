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
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanKpi } from '../../../core/target-plan.models';
import { TargetPlanStore } from './target-plan.store';

/**
 * Gives KPIs of the branch to a department, and to other departments in the same go. A KPI no one in the department
 * works on cannot be picked; a department that already has a KPI, or cannot work on it, is left as it is.
 */
@Component({
  selector: 'app-plan-give-kpi-modal',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-give-kpi-modal.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/modal.scss',
    './plan-give-kpi-modal.component.scss',
    '../plan-buttons.scss',
  ],
})
export class PlanGiveKpiModalComponent extends LocalizedComponent implements OnInit {
  protected readonly store = inject(TargetPlanStore);

  /** The department whose card was clicked. */
  readonly departmentId = input.required<string>();
  readonly closed = output<void>();

  protected readonly search = signal('');
  protected readonly group = signal('');
  protected readonly picked = signal<ReadonlySet<string>>(new Set());
  protected readonly targets = signal<ReadonlySet<string>>(new Set());

  /** KPIs given per department: the branch-wide ones are not listed. */
  protected readonly kpis = computed(() =>
    this.store.kpis().filter((k) => k.aggregationType !== 'NO_AGGREGATION'),
  );
  protected readonly groupNames = computed(() => [...new Set(this.kpis().map((k) => k.groupName))]);
  protected readonly groups = computed(() => {
    const query = this.search().trim().toLowerCase();
    return this.groupNames()
      .filter((name) => !this.group() || name === this.group())
      .map((name) => ({
        name,
        kpis: this.kpis().filter(
          (k) =>
            k.groupName === name && (!query || `${k.code} ${k.name}`.toLowerCase().includes(query)),
        ),
      }))
      .filter((g) => g.kpis.length);
  });
  private readonly shown = computed(() =>
    this.groups().flatMap((g) => g.kpis.filter((k) => this.state(k) === 'open')),
  );
  protected readonly allShown = computed(
    () => this.shown().length > 0 && this.shown().every((k) => this.picked().has(k.kpiId)),
  );
  protected readonly allTargets = computed(
    () => this.targets().size === this.store.departments().length,
  );
  /** What is really new: pairs a department can take and does not have yet. */
  private readonly pairs = computed(() =>
    this.kpis()
      .filter((k) => this.picked().has(k.kpiId))
      .flatMap((k) =>
        k.departments
          .filter((d) => this.targets().has(d.departmentId) && d.eligible && d.deptYearId === null)
          .map((d) => ({ kpiId: k.kpiId, departmentId: d.departmentId })),
      ),
  );
  protected readonly submitLabel = computed(() =>
    this.localization.targetPlan.giveKpi.submit
      .replace('{n}', `${new Set(this.pairs().map((p) => p.kpiId)).size}`)
      .replace('{m}', `${new Set(this.pairs().map((p) => p.departmentId)).size}`),
  );
  protected readonly canSubmit = computed(() => this.pairs().length > 0 && !this.store.saving());

  ngOnInit(): void {
    this.targets.set(new Set([this.departmentId()]));
  }

  /** 'none': nobody in the department works on it; 'given': every ticked department has it already. */
  protected state(kpi: PlanKpi): 'open' | 'given' | 'none' {
    const cell = kpi.departments.find((d) => d.departmentId === this.departmentId());
    if (!cell) {
      return 'none';
    }
    const free = kpi.departments.some(
      (d) => this.targets().has(d.departmentId) && d.eligible && d.deptYearId === null,
    );
    return free ? 'open' : cell.deptYearId !== null ? 'given' : 'none';
  }

  protected lastYear(kpi: PlanKpi): string {
    const target = this.store
      .historyOf(kpi, this.departmentId())
      .find((h) => h.year === this.store.prevYear())?.target;
    return target == null ? '—' : this.store.format(target, kpi.unit);
  }

  protected toggleKpi(id: string): void {
    this.picked.update((set) => toggled(set, id));
  }

  protected toggleShown(): void {
    const ids = this.shown().map((k) => k.kpiId);
    const all = this.allShown();
    this.picked.update(
      (set) => new Set(all ? [...set].filter((id) => !ids.includes(id)) : [...set, ...ids]),
    );
  }

  protected toggleTarget(id: string): void {
    this.targets.update((set) => toggled(set, id));
  }

  protected toggleAllTargets(): void {
    this.targets.set(
      new Set(
        this.allTargets() ? [this.departmentId()] : this.store.departments().map((d) => d.id),
      ),
    );
  }

  protected submit(): void {
    if (this.canSubmit()) {
      this.store.setDepartments(this.pairs());
      this.closed.emit();
    }
  }
}

function toggled(set: ReadonlySet<string>, id: string): ReadonlySet<string> {
  const next = new Set(set);
  if (!next.delete(id)) {
    next.add(id);
  }
  return next;
}
