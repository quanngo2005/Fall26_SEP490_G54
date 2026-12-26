import { Component, computed, inject, input } from '@angular/core';
import { SalesForecastReason } from '../../../../core/sales-dashboard.models';
import {
  UnitCell,
  UnitChild,
  UnitDashboard,
  UnitKpi,
} from '../../../../core/unit-dashboard.models';
import { UnitDashboardService } from '../../../../core/unit-dashboard.service';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { loadBlock } from '../block-load';
import { UnitBlockStatusComponent } from '../unit-block-status.component';
import { cellOf } from '../unit-dashboard-state';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

const LEDGER_ROWS = 10;

/** Drawer of one KPI, for a unit (forecast, contributions) or for one person (transactions). */
@Component({
  selector: 'app-unit-drawer-kpi',
  imports: [StatusBadgeComponent, UnitBlockStatusComponent],
  templateUrl: './unit-drawer-kpi.component.html',
  styleUrl: './unit-drawer-kpi.component.scss',
})
export class UnitDrawerKpiComponent extends UnitDashboardDisplay {
  private readonly api = inject(UnitDashboardService);
  readonly data = input.required<UnitDashboard>();
  readonly kpi = input.required<UnitKpi>();
  readonly person = input<UnitChild | null>(null);
  readonly unitId = input<string | null>(null);

  protected readonly measure = computed<UnitKpi | UnitCell>(() => {
    const person = this.person();
    return (person && cellOf(person, this.kpi().kpiId)) ?? this.kpi();
  });

  protected readonly stats = computed(() => {
    const text = this.localization.salesDashboard;
    const kpi = this.kpi();
    const measure = this.measure();
    const amount = (value: number | null) => this.amount(value, kpi.unit);
    const rows: [string, string][] = [
      [text.recorded, amount(measure.actual)],
      [text.targetThreshold, this.targetText(kpi, measure.target)],
    ];
    if (this.isPlanKpi(kpi)) rows.push([text.achievement, this.percent(measure.achievementRate)]);
    rows.push([text.gap, this.gapText({ ...kpi, gap: measure.gap })]);
    if (!this.person() && kpi.sampleCount !== null) {
      rows.push([this.localization.unitDashboard.samples, this.number(kpi.sampleCount)]);
    }
    if (measure.expected !== null) {
      rows.push(
        [text.closedActual, amount(measure.closedActual)],
        [text.expectedValue, amount(measure.expected)],
        [text.adherence, this.percent(measure.adherenceRate)],
        [text.paceGap, amount((measure.closedActual ?? 0) - measure.expected)],
      );
    }
    if (!this.person() && kpi.requiredDailyPace !== null) {
      rows.push([text.dailyPace, amount(kpi.requiredDailyPace)]);
      rows.push([text.currentPace, amount(kpi.currentDailyPace)]);
    }
    return rows.map(([label, value]) => ({ label, value }));
  });

  protected readonly contributions = computed(() => {
    if (this.person()) return [];
    const cells = this.data().children.flatMap((child) => {
      const cell = cellOf(child, this.kpi().kpiId);
      return cell ? [{ child, cell }] : [];
    });
    const total = cells.reduce((sum, { cell }) => sum + (cell.target ?? 0), 0);
    return cells
      .map(({ child, cell }) => ({
        child,
        cell,
        share: cell.target !== null && total > 0 ? (cell.target / total) * 100 : null,
      }))
      .sort((a, b) => (a.cell.adherenceRate ?? Infinity) - (b.cell.adherenceRate ?? Infinity));
  });

  /** The ledger is stored per period, and a half year is not one. */
  protected readonly hasLedger = computed(() => this.data().period.periodId !== null);
  protected readonly ledger = loadBlock(
    computed(() => {
      const person = this.person();
      const { periodId } = this.data().period;
      return person && periodId ? `${person.id}|${periodId}|${this.kpi().kpiId}` : null;
    }),
    (key) => {
      const [employeeId, periodId, kpiId] = key.split('|');
      return this.api.ledger(employeeId, periodId, kpiId, LEDGER_ROWS);
    },
  );
  protected readonly entries = computed(() => {
    const load = this.ledger.load();
    return load.kind === 'ready' ? load.data.entries : null;
  });

  protected forecastReason(reason: SalesForecastReason): string {
    return reason === 'PERIOD_NOT_RUNNING'
      ? this.localization.unitDashboard.periodNotRunning
      : this.localization.salesDashboard.forecastReason[reason];
  }

  protected openChild(child: UnitChild, opener: HTMLElement): void {
    const kpiId = this.kpi().kpiId;
    this.state.open(
      child.type === 'UNIT'
        ? { kind: 'KPI', unitId: child.id, kpiId }
        : { kind: 'KPI', unitId: this.unitId(), personId: child.id, kpiId },
      opener,
    );
  }
}
