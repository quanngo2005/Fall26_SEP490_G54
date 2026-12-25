import { Component, computed, input, output } from '@angular/core';
import { SelectOption, UiSelectComponent } from '../../../../shared/ui/ui-select.component';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { UnitDashboard, UnitKpi } from '../../../../core/unit-dashboard.models';
import { BlockLoad } from '../block-load';
import { UnitDashboardDisplay } from '../unit-dashboard-display';
import { UnitQueues } from '../unit-queues.service';

export type UnitJump = 'RISK' | 'CHILDREN' | 'QUEUES';

/** The four cards: the chosen KPI, KPIs at risk, who needs help, what waits for the manager. */
@Component({
  selector: 'app-unit-overview',
  imports: [StatusBadgeComponent, UiSelectComponent],
  templateUrl: './unit-overview.component.html',
  styleUrl: './unit-overview.component.scss',
})
export class UnitOverviewComponent extends UnitDashboardDisplay {
  readonly queues = input.required<BlockLoad<UnitQueues>>();
  readonly jumped = output<UnitJump>();

  protected readonly kpiOptions = computed<SelectOption[]>(() =>
    (this.state.data()?.kpis ?? []).map((kpi) => ({ value: kpi.kpiId, label: kpi.name })),
  );
  protected readonly waitingCount = computed(() => {
    const load = this.queues();
    return load.kind === 'ready'
      ? load.data.waiting.reduce((total, queue) => total + queue.count, 0)
      : null;
  });
  protected readonly overdueCount = computed(() => {
    const load = this.queues();
    return load.kind === 'ready'
      ? (load.data.watched.find((queue) => queue.key === 'overdue')?.count ?? 0)
      : 0;
  });

  protected headline(kpi: UnitKpi): string {
    return this.isPlanKpi(kpi) && kpi.achievementRate !== null
      ? this.percent(kpi.achievementRate)
      : this.amount(kpi.actual, kpi.unit);
  }

  protected pace(data: UnitDashboard, kpi: UnitKpi): string {
    return kpi.adherenceRate === null || data.period.isEnded
      ? this.gapText(kpi)
      : this.unitMessage('paceTo', {
          date: this.date(kpi.sourceCompleteThrough ?? data.closedThrough),
          rate: this.percent(kpi.adherenceRate),
        });
  }
}
