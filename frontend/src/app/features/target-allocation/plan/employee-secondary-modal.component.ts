import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  output,
  signal,
} from '@angular/core';
import { ActionIconComponent } from '../../../shared/ui';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { EmployeePlanSecondaryInput } from '../../../core/employee-plan.models';
import { isSplit } from '../../target-setup/plan/plan-engine';
import { percentText } from '../../target-setup/plan/plan-number';
import { EmployeePlanStore } from './employee-plan.store';

/**
 * DM secondary (stretch) targets (docs/plans/TARGET_LOCK_FLEX_PLAN.md, 3.1): the primary split must equal the BM's
 * number, so giving more is a secondary target on top. Picks a KPI that is shared out, shows each employee's primary year next to a
 * secondary year to type (or "+x% for everyone"), and the totals against the BM's number. Quarters follow the
 * primary ones on the server (evenly when there are none). Numbers use the page's money unit; 0 or empty removes the
 * target. Edits of several KPIs are kept while switching and saved together.
 */
@Component({
  selector: 'app-employee-secondary-modal',
  imports: [ActionIconComponent],
  templateUrl: './employee-secondary-modal.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/modal.scss',
    './employee-secondary-modal.component.scss',
    '../../target-setup/plan-buttons.scss',
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class EmployeeSecondaryModalComponent extends LocalizedComponent {
  protected readonly store = inject(EmployeePlanStore);
  protected readonly percent = percentText;
  readonly saved = output<EmployeePlanSecondaryInput[]>();
  readonly closed = output<void>();

  protected readonly kpis = computed(() =>
    (this.store.plan()?.kpis ?? []).filter((k) => isSplit(k) && k.direction === 'HIGHER_BETTER'),
  );
  protected readonly kpiId = signal<string | null>(null);
  /** Typed secondary years by KPI, then employee (null = remove); kept while switching KPI, all saved together. */
  protected readonly edits = signal<Record<string, Record<string, number | null>>>({});
  protected readonly pct = signal(10);
  protected readonly error = signal<string | null>(null);

  protected readonly kpi = computed(
    () => this.kpis().find((k) => k.kpiId === this.kpiId()) ?? this.kpis()[0] ?? null,
  );

  /** Every employee in charge of the KPI: a secondary target does not need a primary one. */
  protected readonly rows = computed(() => this.kpi()?.employees ?? []);

  protected readonly totals = computed(() => {
    const kpi = this.kpi();
    const primary = this.rows().reduce((s, e) => s + (e.year.value ?? 0), 0);
    const secondary = this.rows().reduce((s, e) => s + (this.secondaryOf(e.employeeId) ?? 0), 0);
    const bm = kpi?.department.year ?? 0;
    return {
      bm,
      primary,
      secondary,
      goal: primary + secondary,
      pct: bm > 0 ? Math.round(((primary + secondary) / bm) * 1000) / 10 : null,
    };
  });

  protected secondaryOf(employeeId: string): number | null {
    const kpi = this.kpi();
    const edits = (kpi && this.edits()[kpi.kpiId]) || {};
    if (employeeId in edits) {
      return edits[employeeId];
    }
    return kpi?.employees.find((e) => e.employeeId === employeeId)?.secondary?.year ?? null;
  }

  protected setValue(employeeId: string, input: HTMLInputElement): void {
    const kpi = this.kpi()!;
    const result = this.store.read(input.value, kpi, employeeId);
    if ('error' in result) {
      this.error.set(result.error);
      input.value = this.store.raw(this.secondaryOf(employeeId), kpi.unit);
      return;
    }
    this.error.set(null);
    this.setEdits(kpi.kpiId, { [employeeId]: result.value || null });
  }

  /** Everyone with a primary year gets x% of it as a secondary target; the others keep theirs. */
  protected addPct(): void {
    const kpi = this.kpi();
    if (!kpi) {
      return;
    }
    const pct = this.pct();
    this.setEdits(
      kpi.kpiId,
      Object.fromEntries(
        this.rows()
          .filter((e) => (e.year.value ?? 0) > 0)
          .map((e) => [e.employeeId, Math.round(((e.year.value ?? 0) * pct) / 100) || null]),
      ),
    );
  }

  protected save(): void {
    this.saved.emit(
      Object.entries(this.edits()).flatMap(([kpiId, byEmployee]) =>
        Object.entries(byEmployee).map(([employeeId, year]) => ({
          kpiId,
          employeeId,
          year,
          quarters: null,
        })),
      ),
    );
  }

  private setEdits(kpiId: string, values: Record<string, number | null>): void {
    this.edits.update((all) => ({ ...all, [kpiId]: { ...all[kpiId], ...values } }));
  }
}
