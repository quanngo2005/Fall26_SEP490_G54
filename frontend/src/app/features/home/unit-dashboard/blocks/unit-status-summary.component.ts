import { Component, computed, output } from '@angular/core';
import { SalesKpiStatus } from '../../../../core/sales-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** How many KPIs stand in each status; a count filters the progress table. */
@Component({
  selector: 'app-unit-status-summary',
  imports: [StatusBadgeComponent],
  templateUrl: './unit-status-summary.component.html',
  styleUrl: './unit-status-summary.component.scss',
})
export class UnitStatusSummaryComponent extends UnitDashboardDisplay {
  readonly picked = output<SalesKpiStatus>();

  protected readonly rows = computed(() => {
    const data = this.state.data();
    if (!data) return [];
    const { overview, period } = data;
    const rows: { status: SalesKpiStatus; count: number; rare?: boolean }[] = [
      { status: 'AT_RISK', count: period.isEnded ? 0 : overview.atRiskKpiCount },
      { status: 'NOT_MET', count: period.isEnded ? overview.atRiskKpiCount : 0, rare: true },
      { status: 'SLOW', count: overview.slowKpiCount },
      { status: 'ON_TRACK', count: overview.onTrackKpiCount },
      { status: 'MET', count: overview.metKpiCount },
      { status: 'NO_DATA', count: overview.noDataKpiCount },
      { status: 'NO_TARGET', count: overview.noTargetKpiCount },
      { status: 'NOT_STARTED', count: overview.notStartedKpiCount, rare: true },
      { status: 'UNCLASSIFIED', count: overview.unclassifiedKpiCount, rare: true },
    ];
    return rows.filter((row) => row.count > 0 || !row.rare);
  });
}
