import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  SalesDashboard,
  SalesKpiFilter,
  SalesKpiStatus,
  SalesTrendMonth,
} from '../../../core/sales-dashboard.models';
import { StatusBadgeComponent } from '../../../shared/ui/status-badge.component';
import { SalesDashboardDisplay } from './sales-dashboard-display';

@Component({
  selector: 'app-sales-insights',
  imports: [RouterLink, StatusBadgeComponent],
  templateUrl: './sales-insights.component.html',
  styleUrl: './sales-insights.component.scss',
})
export class SalesInsightsComponent extends SalesDashboardDisplay {
  readonly dashboard = input.required<SalesDashboard>();
  /** The table's current filter, to mark the picked status. */
  readonly activeStatus = input<SalesKpiFilter>('ATTENTION');
  readonly statusSelected = output<SalesKpiStatus>();
  private readonly chartRange = computed(() => {
    const rates = this.dashboard().trend.flatMap((month) => month.businessRate ?? []);
    return {
      min: Math.min(0, ...rates),
      max: Math.max(100, this.dashboard().overview.expectedRate ?? 0, ...rates),
    };
  });

  /** Y-axis labels every 50 points inside the drawn range. */
  protected readonly ticks = computed(() => {
    const { min, max } = this.chartRange();
    const ticks: number[] = [];
    for (let tick = Math.ceil(min / 50) * 50; tick <= max; tick += 50) ticks.push(tick);
    return ticks;
  });
  /** How many of the month's KPIs sit in each status, in the order the table reads them. */
  protected readonly statusCounts = computed(() => {
    const kpis = this.dashboard().scopes.find((scope) => scope.scope === 'MONTH')?.kpis ?? [];
    const statuses: SalesKpiStatus[] = [
      'AT_RISK',
      'SLOW',
      'ON_TRACK',
      'MET',
      'NO_DATA',
      'NO_TARGET',
    ];
    return statuses.map((status) => ({
      status,
      count: kpis.filter((kpi) => kpi.status === status).length,
    }));
  });

  /** Closed months compare with 100% of target; the running month with today's expectation. */
  protected monthTip(month: SalesTrendMonth): string {
    const reference = month.isCurrent ? this.dashboard().overview.expectedRate : 100;
    const difference =
      month.businessRate === null || reference === null ? null : month.businessRate - reference;
    return this.message('trendTip', {
      month: this.monthNumber(month.startDate),
      basis: month.isCurrent
        ? this.message('cumulativeTo', { date: this.date(this.dashboard().dataDate) })
        : this.localization.salesDashboard.fullMonth,
      closing: this.closingLabel(month.isClosed),
      rate: this.percent(month.businessRate),
      reference: this.percent(reference),
      difference:
        difference === null
          ? '—'
          : this.message('percentPoints', { value: this.decimal(difference) }),
    });
  }

  protected chartPosition(rate: number | null): number {
    const { min, max } = this.chartRange();
    return (((rate ?? 0) - min) / (max - min)) * 100;
  }
}
