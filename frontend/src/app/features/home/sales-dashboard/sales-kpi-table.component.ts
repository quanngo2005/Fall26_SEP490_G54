import { Component, computed, input, output } from '@angular/core';
import {
  SalesDashboard,
  SalesKpi,
  SalesKpiFilter,
  SalesScope,
  SalesScopeName,
} from '../../../core/sales-dashboard.models';
import { StatusBadgeComponent } from '../../../shared/ui/status-badge.component';
import { needsAttention, SalesDashboardDisplay } from './sales-dashboard-display';

@Component({
  selector: 'app-sales-kpi-table',
  imports: [StatusBadgeComponent],
  templateUrl: './sales-kpi-table.component.html',
  styleUrl: './sales-kpi-table.component.scss',
})
export class SalesKpiTableComponent extends SalesDashboardDisplay {
  readonly dashboard = input.required<SalesDashboard>();
  readonly view = input.required<SalesScope>();
  readonly scopeChanged = output<SalesScopeName>();
  readonly kpiOpened = output<{ kpiId: string; opener: HTMLButtonElement }>();

  protected readonly scopes: SalesScopeName[] = ['DAY', 'WEEK', 'MONTH'];
  /** Owned by the dashboard so the status summary can set it (UX-03, UX-04). */
  readonly filter = input<SalesKpiFilter>('ATTENTION');
  readonly filterChanged = output<SalesKpiFilter>();
  protected readonly statusFilter = computed(() => {
    const filter = this.filter();
    return filter === 'ALL' || filter === 'ATTENTION' ? null : filter;
  });
  protected readonly rows = computed(() => {
    const kpis = this.view().kpis;
    const filter = this.filter();
    const shown =
      filter === 'ALL'
        ? [...kpis]
        : kpis.filter((kpi) =>
            filter === 'ATTENTION' ? needsAttention(kpi.status) : kpi.status === filter,
          );
    const locale = this.i18n.currentLanguage();
    return shown.sort(
      (left, right) =>
        (right.weight ?? -1) - (left.weight ?? -1) || left.name.localeCompare(right.name, locale),
    );
  });

  /** The closed Actual and the expected value read as a share of the target. */
  protected shareOfTarget(value: number | null, kpi: SalesKpi): number | null {
    return value === null || kpi.target <= 0 ? null : (value / kpi.target) * 100;
  }

  protected barPosition(value: number | null): number {
    return Math.max(0, Math.min(100, value ?? 0));
  }
}
