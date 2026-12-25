import { Component, computed } from '@angular/core';
import { SalesKpiStatus } from '../../../../core/sales-dashboard.models';
import { UnitDashboard, UnitKpi } from '../../../../core/unit-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** Progress of the unit's KPIs: the ones that need attention first, every KPI, or one status. */
@Component({
  selector: 'app-unit-kpi-table',
  imports: [StatusBadgeComponent],
  templateUrl: './unit-kpi-table.component.html',
  styleUrl: './unit-kpi-table.component.scss',
})
export class UnitKpiTableComponent extends UnitDashboardDisplay {
  protected readonly status = computed<SalesKpiStatus | null>(() => {
    const filter = this.state.view().filter;
    return filter === 'ATTENTION' || filter === 'ALL' ? null : filter;
  });
  protected readonly rows = computed(() => {
    const kpis = this.state.data()?.kpis ?? [];
    const filter = this.state.view().filter;
    const priority = this.state.priorityKpis();
    if (filter === 'ATTENTION') return priority;
    const ordered = [...priority, ...kpis.filter((kpi) => !priority.includes(kpi))];
    return filter === 'ALL' ? ordered : ordered.filter((kpi) => kpi.status === filter);
  });

  /** Actual and expected as a share of the target, for the bar of a volume KPI. */
  protected bar(kpi: UnitKpi): { actual: number; expected: number } | null {
    if (!this.isVolumeKpi(kpi) || !kpi.target || kpi.expected === null) return null;
    return {
      actual: ((kpi.closedActual ?? 0) / kpi.target) * 100,
      expected: (kpi.expected / kpi.target) * 100,
    };
  }

  protected clamp(value: number): number {
    return Math.max(0, Math.min(100, value));
  }

  protected progress(data: UnitDashboard, kpi: UnitKpi): string {
    if (kpi.adherenceRate !== null) return this.mainFigure(kpi, kpi);
    return this.isPlanKpi(kpi) && data.period.isEnded ? this.percent(kpi.achievementRate) : '—';
  }

  protected through(kpi: UnitKpi): string {
    if (kpi.source === 'INTERNAL' || kpi.source === 'UNPROVEN') return '';
    return ` · ${
      kpi.sourceCompleteThrough
        ? this.unitMessage('completeThrough', { date: this.date(kpi.sourceCompleteThrough) })
        : this.localization.unitDashboard.notConfirmed
    }`;
  }
}
