import { Component, computed, input } from '@angular/core';
import { UnitDashboard } from '../../../../core/unit-dashboard.models';
import { loadBlock } from '../block-load';
import { UnitBlockStatusComponent } from '../unit-block-status.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** How the business rate of the last month of the trend is made: weight share, rate and contribution per KPI. */
@Component({
  selector: 'app-unit-drawer-formula',
  imports: [UnitBlockStatusComponent],
  templateUrl: './unit-drawer-formula.component.html',
  styleUrl: './_unit-drawer.scss',
})
export class UnitDrawerFormulaComponent extends UnitDashboardDisplay {
  readonly data = input.required<UnitDashboard>();

  protected readonly block = loadBlock(this.data, (data) =>
    this.state.trend(data.unit.id, data.period.code),
  );
  protected readonly trend = computed(() => {
    const load = this.block.load();
    return load.kind === 'ready' ? load.data : null;
  });
  protected readonly month = computed(() => this.trend()?.points.at(-1) ?? null);
  protected readonly counted = computed(() =>
    (this.trend()?.parts ?? [])
      .filter((part) => part.excludedReason === null)
      .sort((a, b) => (b.contribution ?? 0) - (a.contribution ?? 0)),
  );
  protected readonly excluded = computed(() =>
    (this.trend()?.parts ?? []).flatMap(({ kpiId, name, excludedReason }) =>
      excludedReason === null ? [] : [{ kpiId, name, reason: excludedReason }],
    ),
  );
}
