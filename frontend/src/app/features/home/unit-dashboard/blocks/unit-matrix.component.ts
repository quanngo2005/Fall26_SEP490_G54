import { Component, computed, signal } from '@angular/core';
import {
  UnitCell,
  UnitChild,
  UnitDashboard,
  UnitKpi,
} from '../../../../core/unit-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { cellOf, UnitDrawerLayer } from '../unit-dashboard-state';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** Every person (or department) against the KPIs, the unit itself on the first row. */
@Component({
  selector: 'app-unit-matrix',
  imports: [StatusBadgeComponent],
  templateUrl: './unit-matrix.component.html',
  styleUrl: './unit-matrix.component.scss',
})
export class UnitMatrixComponent extends UnitDashboardDisplay {
  protected readonly cellOf = cellOf;
  protected readonly showAll = signal(false);
  protected readonly kpis = computed(() =>
    this.showAll() ? (this.state.data()?.kpis ?? []) : this.state.priorityKpis(),
  );
  protected readonly rows = computed(() => {
    const children = this.state.data()?.children ?? [];
    return this.state.view().onlyAtRisk
      ? children.filter((child) => child.atRiskKpiCount > 0)
      : children;
  });

  protected figure(data: UnitDashboard, kpi: UnitKpi, measure: UnitKpi | UnitCell): string {
    if (measure.adherenceRate !== null && !data.period.isEnded) {
      return this.percent(measure.adherenceRate);
    }
    return this.isPlanKpi(kpi) && measure.achievementRate !== null
      ? this.percent(measure.achievementRate)
      : this.amount(measure.actual, kpi.unit);
  }

  protected childLayer(child: UnitChild): UnitDrawerLayer {
    return child.type === 'UNIT'
      ? { kind: 'UNIT', unitId: child.id }
      : { kind: 'PERSON', unitId: null, personId: child.id };
  }

  protected cellLayer(child: UnitChild, kpiId: string): UnitDrawerLayer {
    return child.type === 'UNIT'
      ? { kind: 'KPI', unitId: child.id, kpiId }
      : { kind: 'KPI', unitId: null, personId: child.id, kpiId };
  }
}
