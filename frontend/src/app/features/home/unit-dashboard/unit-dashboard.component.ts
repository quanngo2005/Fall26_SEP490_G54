import { afterRenderEffect, Component, computed, inject, signal } from '@angular/core';
import { SalesKpiStatus } from '../../../core/sales-dashboard.models';
import { UnitDashboard } from '../../../core/unit-dashboard.models';
import { UnitDashboardService } from '../../../core/unit-dashboard.service';
import { StatusBadgeComponent } from '../../../shared/ui/status-badge.component';
import { SelectOption, UiSelectComponent } from '../../../shared/ui/ui-select.component';
import { saveFile } from '../../performance-dashboard/performance-page';
import { loadBlock } from './block-load';
import { UnitAllocationComponent } from './blocks/unit-allocation.component';
import { UnitBlockStatusComponent } from './unit-block-status.component';
import { UnitComparisonComponent } from './blocks/unit-comparison.component';
import { riskStatus, UnitDashboardState } from './unit-dashboard-state';
import { UnitDashboardDisplay } from './unit-dashboard-display';
import { UnitDrawerComponent } from './drawer/unit-drawer.component';
import { UnitKpiTableComponent } from './blocks/unit-kpi-table.component';
import { UnitMatrixComponent } from './blocks/unit-matrix.component';
import { UnitMilestonesComponent } from './blocks/unit-milestones.component';
import { UnitJump, UnitOverviewComponent } from './blocks/unit-overview.component';
import { UnitPriorityComponent } from './blocks/unit-priority.component';
import { UnitQueuesComponent } from './blocks/unit-queues.component';
import { UnitQueuesService } from './unit-queues.service';
import { UnitRankingComponent } from './blocks/unit-ranking.component';
import { UnitSourcesComponent } from './blocks/unit-sources.component';
import { UnitStatusSummaryComponent } from './blocks/unit-status-summary.component';
import { UnitSupportComponent } from './blocks/unit-support.component';
import { UnitTrendComponent } from './blocks/unit-trend.component';

/** Home page of a department manager (month first) and a branch manager (quarter first). */
@Component({
  selector: 'app-unit-dashboard',
  imports: [
    StatusBadgeComponent,
    UiSelectComponent,
    UnitAllocationComponent,
    UnitBlockStatusComponent,
    UnitComparisonComponent,
    UnitDrawerComponent,
    UnitKpiTableComponent,
    UnitMatrixComponent,
    UnitMilestonesComponent,
    UnitOverviewComponent,
    UnitPriorityComponent,
    UnitQueuesComponent,
    UnitRankingComponent,
    UnitSourcesComponent,
    UnitStatusSummaryComponent,
    UnitSupportComponent,
    UnitTrendComponent,
  ],
  providers: [UnitDashboardState],
  templateUrl: './unit-dashboard.component.html',
  styleUrl: './unit-dashboard.component.scss',
})
export class UnitDashboardComponent extends UnitDashboardDisplay {
  private readonly api = inject(UnitDashboardService);
  private readonly queueApi = inject(UnitQueuesService);

  /** The queues are about now: they load once per unit, not once per period. */
  protected readonly queues = loadBlock(
    computed(() => this.state.latest()?.unit.level ?? null),
    (level) => (level === 'BRANCH' ? this.queueApi.branch() : this.queueApi.department()),
  );
  protected readonly exporting = signal(false);
  protected readonly exportFailed = signal(false);

  protected readonly periodOptions = computed<SelectOption[]>(() =>
    (this.state.latest()?.availablePeriods ?? []).map((period) => ({
      value: period.code,
      label: this.periodName(period),
    })),
  );
  protected readonly periodCode = computed(
    () => this.state.view().period ?? this.state.latest()?.period.code,
  );

  constructor() {
    super();
    let restored = false;
    afterRenderEffect(() => {
      if (!this.state.data() || restored) return;
      restored = true;
      const { scrollY } = this.state.view();
      if (scrollY) window.scrollTo(0, scrollY);
    });
  }

  protected exportReport(data: UnitDashboard): void {
    this.exporting.set(true);
    this.exportFailed.set(false);
    this.api.export(data.unit.id, data.period.code).subscribe({
      next: (blob) => {
        saveFile(blob, `dashboard-${data.unit.code}-${data.period.code}.xlsx`.toLowerCase());
        this.exporting.set(false);
      },
      error: () => {
        this.exportFailed.set(true);
        this.exporting.set(false);
      },
    });
  }

  protected jump(to: UnitJump, targets: Record<UnitJump, HTMLElement>): void {
    const data = this.state.data();
    if (!data) return;
    if (to === 'RISK') {
      this.state.filterKpis(data.overview.atRiskKpiCount ? riskStatus(data) : 'ATTENTION');
    } else if (to === 'CHILDREN') {
      this.state.filterChildren(data.overview.childrenNeedingSupport > 0);
    }
    this.scrollTo(targets[to]);
  }

  protected showStatus(status: SalesKpiStatus, table: HTMLElement): void {
    this.state.filterKpis(status);
    this.scrollTo(table);
  }

  private scrollTo(target: HTMLElement): void {
    target.focus({ preventScroll: true });
    target.scrollIntoView({ block: 'start' });
  }
}
