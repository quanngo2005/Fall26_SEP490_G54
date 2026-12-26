import { Component, computed, input } from '@angular/core';
import {
  UnitCell,
  UnitChild,
  UnitDashboard,
  UnitKpi,
} from '../../../../core/unit-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { needsAttention } from '../../sales-dashboard/sales-dashboard-display';
import { pickKpis } from '../unit-dashboard-state';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

interface Line {
  kpi: UnitKpi;
  measure: UnitKpi | UnitCell;
}

/** Drawer of a unit or of one person: the KPIs that need attention, then the people who need help. */
@Component({
  selector: 'app-unit-drawer-list',
  imports: [StatusBadgeComponent],
  templateUrl: './unit-drawer-list.component.html',
  styleUrl: './unit-drawer-list.component.scss',
})
export class UnitDrawerListComponent extends UnitDashboardDisplay {
  readonly data = input.required<UnitDashboard>();
  readonly person = input<UnitChild | null>(null);
  readonly unitId = input<string | null>(null);

  protected readonly counts = computed(() => {
    const person = this.person();
    const { overview } = this.data();
    return person
      ? { risk: person.atRiskKpiCount, slow: person.slowKpiCount, total: person.evaluatedKpiCount }
      : {
          risk: overview.atRiskKpiCount,
          slow: overview.slowKpiCount,
          total: overview.evaluatedKpiCount,
        };
  });
  protected readonly lines = computed<Line[]>(() => {
    const person = this.person();
    const { kpis } = this.data();
    if (!person) return pickKpis(this.data()).map((kpi) => ({ kpi, measure: kpi }));
    return person.cells
      .filter((cell) => needsAttention(cell.status))
      .flatMap((measure) => {
        const kpi = kpis.find((item) => item.kpiId === measure.kpiId);
        return kpi ? [{ kpi, measure }] : [];
      })
      .sort(
        (a, b) =>
          Number(a.measure.status === 'SLOW') - Number(b.measure.status === 'SLOW') ||
          (b.measure.gapRatio ?? 0) - (a.measure.gapRatio ?? 0),
      );
  });
  protected readonly people = computed(() =>
    this.person()
      ? []
      : this.data().children.filter((child) => child.atRiskKpiCount + child.slowKpiCount > 0),
  );

  protected detail({ kpi, measure }: Line): string {
    return `${this.mainFigure(kpi, measure)} · ${this.gapText({ ...kpi, gap: measure.gap })}`;
  }
}
