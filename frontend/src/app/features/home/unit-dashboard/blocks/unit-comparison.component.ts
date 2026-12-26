import { Component, computed } from '@angular/core';
import { UnitCell, UnitDashboard, UnitKpi } from '../../../../core/unit-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { cellOf } from '../unit-dashboard-state';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** Departments of the branch on the chosen KPI, with the branch's own figure as the last row. */
@Component({
  selector: 'app-unit-comparison',
  imports: [StatusBadgeComponent],
  templateUrl: './unit-comparison.component.html',
  styleUrl: './unit-comparison.component.scss',
})
export class UnitComparisonComponent extends UnitDashboardDisplay {
  protected readonly rows = computed(() => {
    const kpi = this.state.selectedKpi();
    return (this.state.data()?.children ?? []).flatMap((child) => {
      const cell = kpi && cellOf(child, kpi.kpiId);
      return cell ? [{ child, cell }] : [];
    });
  });
  /** Units whose late source makes the branch figure provisional. */
  protected readonly lateUnits = computed(() =>
    this.rows()
      .filter(
        ({ cell }) => cell.statusReason === 'SOURCE_LATE' || cell.statusReason === 'SOURCE_UNKNOWN',
      )
      .map(({ child }) => child.name)
      .join(', '),
  );

  protected progress(data: UnitDashboard, kpi: UnitKpi, measure: UnitKpi | UnitCell): string {
    if (measure.adherenceRate !== null && !data.period.isEnded) {
      return this.percent(measure.adherenceRate);
    }
    return this.isPlanKpi(kpi) ? this.percent(measure.achievementRate) : '—';
  }
}
