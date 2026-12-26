import { Component, computed, signal } from '@angular/core';
import { UnitDashboard, UnitKpi } from '../../../../core/unit-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { isVolumeKpi } from '../../sales-dashboard/sales-dashboard-display';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

const TOP = 5;

/** The unit's five KPIs that need attention first, in the API's order. */
@Component({
  selector: 'app-unit-priority',
  imports: [StatusBadgeComponent],
  templateUrl: './unit-priority.component.html',
  styleUrl: './unit-priority.component.scss',
})
export class UnitPriorityComponent extends UnitDashboardDisplay {
  protected readonly top = TOP;
  protected readonly showAll = signal(false);
  protected readonly shown = computed(() =>
    this.showAll() ? this.state.priorityKpis() : this.state.priorityKpis().slice(0, TOP),
  );
  protected readonly missingParts = computed(() =>
    [...new Set(this.state.priorityKpis().flatMap((kpi) => kpi.priorityMissing))]
      .map((part) => this.localization.unitDashboard.priorityPart[part])
      .join(', '),
  );

  protected action(data: UnitDashboard, kpi: UnitKpi): string {
    if (!kpi.gap || data.period.isEnded) return this.gapText(kpi);
    const value = this.gapValue(kpi.gap, kpi.unit);
    if (!this.isPlanKpi(kpi)) {
      return kpi.direction === 'LOWER_BETTER'
        ? this.message('needLess', { value })
        : this.gapText(kpi);
    }
    const needed = this.message('needMore', { value });
    // A pace below one unit a day ("0,11 KH/ngày") is not a usable step for counts.
    const pace = isVolumeKpi(kpi) ? kpi.requiredDailyPace : null;
    return pace !== null && (kpi.unit === 'VND' || pace >= 1)
      ? `${needed} · ${this.message('paceAction', { value: this.amount(pace, kpi.unit) })}`
      : needed;
  }

  protected figure(data: UnitDashboard, kpi: UnitKpi): string {
    const figure =
      kpi.adherenceRate !== null && !data.period.isEnded
        ? this.mainFigure(kpi, kpi)
        : `${this.amount(kpi.actual, kpi.unit)} / ${this.targetText(kpi, kpi.target)}`;
    return kpi.priorityScore === null
      ? figure
      : `${figure} · ${this.unitMessage('points', { score: this.decimal(kpi.priorityScore) })}`;
  }
}
