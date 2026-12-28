import { Component, computed, input, output, signal } from '@angular/core';
import { SalesKpi, SalesScope } from '../../../core/sales-dashboard.models';
import { StatusBadgeComponent } from '../../../shared/ui/status-badge.component';
import { isVolumeKpi, SalesDashboardDisplay } from './sales-dashboard-display';

/** "KPI cần ưu tiên": the API's priority order, top 3 first, each with its quantified target (BR-07, BR-08). */
@Component({
  selector: 'app-sales-priority',
  imports: [StatusBadgeComponent],
  templateUrl: './sales-priority.component.html',
  styleUrl: './sales-priority.component.scss',
})
export class SalesPriorityComponent extends SalesDashboardDisplay {
  readonly month = input<SalesScope>();
  readonly priorityIds = input<string[]>([]);
  readonly kpiOpened = output<{ kpiId: string; opener: HTMLButtonElement }>();

  protected readonly showAll = signal(false);
  protected readonly kpis = computed(() => {
    const kpis = this.month()?.kpis ?? [];
    return this.priorityIds().flatMap((id) => kpis.find((kpi) => kpi.kpiId === id) ?? []);
  });
  protected readonly shown = computed(() =>
    this.showAll() ? this.kpis() : this.kpis().slice(0, 3),
  );

  /** Why the API could not score some of the listed KPIs; empty when every KPI has its parts. */
  protected readonly missingParts = computed(() =>
    [...new Set(this.kpis().flatMap((kpi) => kpi.priorityMissing))]
      .map((part) => this.localization.salesDashboard.priorityPart[part])
      .join(', '),
  );

  /** Only what is left to reach the threshold, plus the daily pace when it is a usable step. */
  protected action(kpi: SalesKpi): string {
    if (kpi.gap === null) return '—';
    const value = this.gapValue(kpi.gap, kpi.unit);
    if (!isVolumeKpi(kpi)) {
      const key =
        kpi.direction === 'LOWER_BETTER'
          ? 'needLess'
          : kpi.direction === 'ON_TARGET'
            ? 'gapOff'
            : 'gapShort';
      return this.message(key, { value });
    }
    const needed = this.message('needMore', { value });
    // A pace below one unit a day ("0,11 KH/ngày") is not a usable step for counts.
    const pace = kpi.requiredDailyPace;
    const money = ['VND', 'VNĐ'].includes(kpi.unit.trim().toUpperCase());
    return pace !== null && (money || pace >= 1)
      ? `${needed} · ${this.message('paceAction', { value: this.amount(pace, kpi.unit) })}`
      : needed;
  }
}
