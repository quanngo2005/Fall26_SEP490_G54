import { Component, computed } from '@angular/core';
import { UnitTrendPoint } from '../../../../core/unit-dashboard.models';
import { loadBlock } from '../block-load';
import { UnitBlockStatusComponent } from '../unit-block-status.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** Business rate of the last six months; "Cách tính" opens the parts of the last one. */
@Component({
  selector: 'app-unit-trend',
  imports: [UnitBlockStatusComponent],
  templateUrl: './unit-trend.component.html',
  styleUrl: './unit-trend.component.scss',
})
export class UnitTrendComponent extends UnitDashboardDisplay {
  protected readonly trend = loadBlock(this.state.data, (data) =>
    this.state.trend(data.unit.id, data.period.code),
  );
  protected readonly data = computed(() => {
    const load = this.trend.load();
    return load.kind === 'ready' ? load.data : null;
  });
  protected readonly last = computed(() => this.data()?.points.at(-1) ?? null);
  private readonly range = computed(() => {
    const rates = (this.data()?.points ?? []).flatMap((point) => point.businessRate ?? []);
    return { min: Math.min(0, ...rates), max: Math.max(110, ...rates) };
  });
  protected readonly ticks = computed(() =>
    [0, 50, 100, 150, 200].filter((tick) => tick <= this.range().max),
  );

  protected position(rate: number): number {
    const { min, max } = this.range();
    return ((rate - min) / (max - min)) * 100;
  }

  protected shortMonth(point: UnitTrendPoint): string {
    return `${point.startDate.slice(5, 7)}/${point.startDate.slice(2, 4)}`;
  }

  protected rateText(point: UnitTrendPoint): string {
    return point.businessRate === null
      ? this.localization.salesDashboard.unavailable
      : this.percent(point.businessRate);
  }

  protected summary(points: UnitTrendPoint[]): string {
    return points.map((point) => `${this.shortMonth(point)}: ${this.rateText(point)}`).join('; ');
  }
}
