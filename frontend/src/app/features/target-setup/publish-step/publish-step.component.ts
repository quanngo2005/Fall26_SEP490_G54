import { Component, computed, EventEmitter, Input, Output, signal } from '@angular/core';
import { DepartmentSummary } from '../../../core/department.models';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { TargetSetup } from '../../../core/target-assignment.models';
import { PlanDepartmentCell, PlanKpi } from '../../../core/target-plan.models';

interface PublishDepartmentRow {
  departmentId: string;
  departmentName: string;
  managerName: string | null;
  kpiCount: number;
  /** Mean % change against last year's target over KPIs that had one; null without any history. */
  changePercent: number | null;
}

/**
 * W7 (design/v3/w07-publish.png): last step of the year plan. Summary cards, one row per department receiving targets
 * (its manager, the KPIs it receives and the average change against last year) and "Phát hành cho N phòng", all read
 * from the plan on screen.
 */
@Component({
  selector: 'app-publish-step',
  templateUrl: './publish-step.component.html',
  styleUrls: ['../../../shared/ui/ui-controls.scss', './publish-step.component.scss'],
})
export class PublishStepComponent extends LocalizedComponent {
  @Input({ required: true }) year!: number;
  @Input({ required: true }) set kpis(value: readonly PlanKpi[]) {
    this.planKpis.set(value);
  }
  @Input({ required: true }) set setup(value: TargetSetup) {
    this.setupState.set(value);
  }
  @Input() set departments(value: readonly DepartmentSummary[]) {
    this.units.set(value);
  }
  @Input() publishing = false;
  @Input() error: string | null = null;
  @Output() readonly back = new EventEmitter<void>();
  @Output() readonly publish = new EventEmitter<void>();

  protected readonly setupState = signal<TargetSetup | null>(null);
  private readonly planKpis = signal<readonly PlanKpi[]>([]);
  private readonly units = signal<readonly DepartmentSummary[]>([]);

  protected readonly rows = computed<PublishDepartmentRow[]>(() =>
    this.units()
      .map((unit) => {
        const received = this.planKpis().flatMap((kpi) =>
          kpi.departments
            .filter((d) => d.departmentId === unit.id && receives(kpi, d))
            .map((d) => ({ kpi, value: d.year.value!, previous: this.lastYear(d) })),
        );
        // averages and ratios are levels, not amounts: only the shared-out KPIs grow
        const changes = received
          .filter((r) => r.kpi.aggregationType === 'SUM' && r.previous)
          .map((r) => ((r.value - r.previous!) / r.previous!) * 100);
        return {
          departmentId: unit.id,
          departmentName: unit.name,
          managerName: unit.managerName,
          kpiCount: received.length,
          changePercent: changes.length
            ? changes.reduce((sum, value) => sum + value, 0) / changes.length
            : null,
        };
      })
      .filter((row) => row.kpiCount > 0),
  );

  protected readonly published = computed(() => this.setupState()?.step === 'PUBLISHED');

  private lastYear(cell: PlanDepartmentCell): number | null {
    return cell.history.find((h) => h.year === this.year - 1)?.target ?? null;
  }

  /** "20 · 19 giao phòng · 1 áp dụng chung": every KPI, those departments receive and the branch-wide ones. */
  protected kpiSummary(): string {
    const total = this.planKpis().length;
    const given = this.planKpis().filter((k) => k.departments.some((d) => receives(k, d))).length;
    return this.localization.publishStep.kpiSummary
      .replace('{total}', `${total}`)
      .replace('{allocated}', `${given}`)
      .replace('{inherited}', `${total - given}`);
  }

  protected changeHeader(): string {
    return this.localization.publishStep.columnChange.replace('{year}', `${this.year - 1}`);
  }

  protected noHistoryNote(): string {
    return this.localization.publishStep.noHistory.replace('{year}', `${this.year - 1}`);
  }

  protected changeText(percent: number | null): string {
    if (percent === null) {
      return '—';
    }
    const formatted = new Intl.NumberFormat(
      this.i18n.currentLanguage() === 'vi' ? 'vi-VN' : 'en-US',
      {
        minimumFractionDigits: 1,
        maximumFractionDigits: 1,
        signDisplay: 'always',
      },
    ).format(percent);
    return `${formatted}%`;
  }

  protected publishLabel(): string {
    return this.localization.publishStep.publishButton.replace('{count}', `${this.rows().length}`);
  }
}

/** The department gets a target: a number, and not 0 on a KPI that adds up (0 is a real target when lower is better). */
function receives(kpi: PlanKpi, cell: PlanDepartmentCell): boolean {
  const value = cell.year.value;
  return (
    cell.deptYearId !== null &&
    value !== null &&
    (value !== 0 || kpi.aggregationType !== 'SUM' || kpi.direction !== 'HIGHER_BETTER')
  );
}
