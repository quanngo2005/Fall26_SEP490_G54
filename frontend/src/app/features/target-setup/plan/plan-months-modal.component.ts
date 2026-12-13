import { ChangeDetectionStrategy, Component, computed, input, output, signal } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { PlanHistory, PlanMonthInput, PlanValue, YearPlan } from '../../../core/target-plan.models';

/** One editable row: a department of the KPI, or the branch when the KPI has no department. */
export interface MonthRow {
  departmentId: string | null;
  name: string;
  quarter: number | null;
  months: (number | null)[];
  lastYear: (number | null)[];
}

/**
 * BM enters the 3 months of a quarter by hand (contract "Year plan: months"): needed before publishing when a quarter
 * has no actuals in the same months last year. Picks a SUM KPI and a quarter, shows last year's actuals of each month
 * as a hint, and emits only the rows that changed. The branch months of a KPI with departments follow on the server.
 */
@Component({
  selector: 'app-plan-months-modal',
  templateUrl: './plan-months-modal.component.html',
  styleUrls: [
    '../../../shared/ui/ui-controls.scss',
    '../../../shared/ui/modal.scss',
    './plan-months-modal.component.scss',
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlanMonthsModalComponent extends LocalizedComponent {
  readonly plan = input.required<YearPlan>();
  readonly saved = output<PlanMonthInput[]>();
  readonly closed = output<void>();

  protected readonly kpis = computed(() =>
    this.plan().kpis.filter((k) => k.aggregationType === 'SUM'),
  );
  protected readonly kpiId = signal<string | null>(null);
  protected readonly quarter = signal(1);
  /** Typed values by row key (`departmentId` or `branch`), 3 per row. */
  protected readonly edits = signal<Record<string, (number | null)[]>>({});

  protected readonly kpi = computed(
    () => this.kpis().find((k) => k.kpiId === this.kpiId()) ?? this.kpis()[0] ?? null,
  );

  protected readonly rows = computed<MonthRow[]>(() => {
    const kpi = this.kpi();
    if (!kpi) {
      return [];
    }
    const q = this.quarter();
    const names = new Map(this.plan().departments.map((d) => [d.id, d.name]));
    const row = (
      departmentId: string | null,
      name: string,
      quarters: PlanValue[],
      months: PlanValue[] | undefined,
      history: PlanHistory[],
    ): MonthRow => {
      const last = [...history].sort((a, b) => b.year - a.year)[0];
      return {
        departmentId,
        name,
        quarter: quarters[q - 1]?.value ?? null,
        months: [0, 1, 2].map((i) => months?.[(q - 1) * 3 + i]?.value ?? null),
        lastYear: [0, 1, 2].map((i) => last?.actualMonths?.[(q - 1) * 3 + i] ?? null),
      };
    };
    const departments = kpi.departments.filter((d) => d.deptYearId !== null);
    return departments.length
      ? departments.map((d) =>
          row(
            d.departmentId,
            names.get(d.departmentId) ?? d.departmentId,
            d.quarters,
            d.months,
            d.history,
          ),
        )
      : [
          row(
            null,
            this.localization.targetPlan.months.branch,
            kpi.quarters,
            kpi.months,
            kpi.history,
          ),
        ];
  });

  protected valuesOf(row: MonthRow): (number | null)[] {
    return this.edits()[row.departmentId ?? 'branch'] ?? row.months;
  }

  protected totalOf(row: MonthRow): number {
    return this.valuesOf(row).reduce<number>((sum, v) => sum + (v ?? 0), 0);
  }

  protected pickKpi(id: string): void {
    this.kpiId.set(id);
    this.edits.set({});
  }

  protected pickQuarter(value: string): void {
    this.quarter.set(Number(value));
    this.edits.set({});
  }

  protected setMonth(row: MonthRow, index: number, text: string): void {
    const key = row.departmentId ?? 'branch';
    const value = text.trim() === '' ? null : Number(text.replace(/\./g, '').replace(',', '.'));
    const next = [...this.valuesOf(row)];
    next[index] = Number.isFinite(value) ? value : null;
    this.edits.update((all) => ({ ...all, [key]: next }));
  }

  protected save(): void {
    const kpi = this.kpi();
    if (!kpi) {
      return;
    }
    const rows = this.rows()
      .filter((r) => this.edits()[r.departmentId ?? 'branch'])
      .map((r) => ({
        kpiId: kpi.kpiId,
        departmentId: r.departmentId,
        quarter: this.quarter(),
        months: this.valuesOf(r),
      }));
    this.saved.emit(rows);
  }
}
