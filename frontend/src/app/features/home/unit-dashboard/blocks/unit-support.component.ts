import { Component, computed, signal } from '@angular/core';
import { UnitCell, UnitChild, UnitKpi } from '../../../../core/unit-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { cellOf } from '../unit-dashboard-state';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

const TOP = 5;

interface SupportRow {
  child: UnitChild;
  kpi: UnitKpi;
  cell: UnitCell;
}

/** People of the department who need help: by the number of KPIs at risk, or everyone on the chosen KPI. */
@Component({
  selector: 'app-unit-support',
  imports: [StatusBadgeComponent],
  templateUrl: './unit-support.component.html',
  styleUrl: './unit-support.component.scss',
})
export class UnitSupportComponent extends UnitDashboardDisplay {
  protected readonly top = TOP;
  protected readonly showAll = signal(false);

  protected readonly rows = computed<SupportRow[]>(() => {
    const data = this.state.data();
    if (!data) return [];
    const row = (child: UnitChild, kpiId: string | null | undefined): SupportRow[] => {
      const kpi = data.kpis.find((item) => item.kpiId === kpiId);
      const cell = kpi && cellOf(child, kpi.kpiId);
      return kpi && cell ? [{ child, kpi, cell }] : [];
    };
    // The API already sorts the people by KPIs at risk, then slow.
    if (!this.state.supportByKpi()) {
      return data.children
        .filter((child) => child.atRiskKpiCount + child.slowKpiCount > 0)
        .flatMap((child) => row(child, child.topKpiId));
    }
    return data.children
      .flatMap((child) => row(child, this.state.selectedKpi()?.kpiId))
      .sort(
        (a, b) =>
          (a.cell.adherenceRate ?? Infinity) - (b.cell.adherenceRate ?? Infinity) ||
          (b.cell.gapRatio ?? 0) - (a.cell.gapRatio ?? 0),
      );
  });
  protected readonly shown = computed(() =>
    this.showAll() ? this.rows() : this.rows().slice(0, TOP),
  );

  protected worst({ kpi, cell }: SupportRow): string {
    const figure =
      cell.adherenceRate === null
        ? `${this.amount(cell.actual, kpi.unit)} / ${this.targetText(kpi, cell.target)}`
        : this.mainFigure(kpi, cell);
    return this.unitMessage('worst', { kpi: kpi.name, figure });
  }

  protected comparison({ kpi, cell }: SupportRow): string {
    if (cell.actual === null) {
      return cell.statusReason
        ? this.localization.salesDashboard.statusReason[cell.statusReason]
        : '—';
    }
    return cell.expected === null
      ? `${this.amount(cell.actual, kpi.unit)} / ${this.targetText(kpi, cell.target)}`
      : this.unitMessage('versusExpected', {
          actual: this.amount(cell.closedActual, kpi.unit),
          expected: this.amount(cell.expected, kpi.unit),
        });
  }
}
