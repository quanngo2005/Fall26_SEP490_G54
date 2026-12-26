import { Component, computed, ElementRef, input, output, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  SalesDashboard,
  SalesKpi,
  SalesScope,
  SalesWorkTiming,
} from '../../../core/sales-dashboard.models';
import { StatusBadgeComponent } from '../../../shared/ui/status-badge.component';
import { SalesDashboardDisplay } from './sales-dashboard-display';

@Component({
  selector: 'app-sales-activity',
  imports: [RouterLink, StatusBadgeComponent],
  templateUrl: './sales-activity.component.html',
  styleUrl: './sales-activity.component.scss',
})
export class SalesActivityComponent extends SalesDashboardDisplay {
  readonly dashboard = input.required<SalesDashboard>();
  readonly month = input<SalesScope>();
  readonly timing = input<SalesWorkTiming | null>(null);
  readonly filterCleared = output<void>();
  private readonly requests = viewChild.required<ElementRef<HTMLElement>>('requests');

  protected readonly monthKpis = computed(
    () => new Map(this.month()?.kpis.map((kpi) => [kpi.kpiId, kpi])),
  );
  protected readonly works = computed(() => {
    const timing = this.timing();
    const works = this.dashboard().todayWorks;
    return (timing ? works.filter((work) => work.timing === timing) : works).slice(0, 5);
  });
  protected readonly workCount = computed(() => {
    const overview = this.dashboard().overview;
    return overview.overdueWorkCount + overview.dueTodayWorkCount;
  });

  requestsSection(): HTMLElement {
    return this.requests().nativeElement;
  }

  protected workKpi(kpiId: string | null): SalesKpi | undefined {
    return kpiId ? this.monthKpis().get(kpiId) : undefined;
  }
}
