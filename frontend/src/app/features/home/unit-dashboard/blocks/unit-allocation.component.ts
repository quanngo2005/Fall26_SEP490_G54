import { Component, computed } from '@angular/core';
import { RouterLink } from '@angular/router';
import { UnitKpi, UnitPeriod } from '../../../../core/unit-dashboard.models';
import { isVolumeKpi } from '../../sales-dashboard/sales-dashboard-display';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** Volume KPIs whose target differs from what the people or departments below were given. */
@Component({
  selector: 'app-unit-allocation',
  imports: [RouterLink],
  templateUrl: './unit-allocation.component.html',
  styles: `
    @use '../unit-table';

    p {
      margin: 8px 0 0;
    }
  `,
})
export class UnitAllocationComponent extends UnitDashboardDisplay {
  private readonly allocated = computed(() =>
    (this.state.data()?.kpis ?? []).filter(
      (kpi) => isVolumeKpi(kpi) && kpi.target !== null && kpi.allocatedTarget !== null,
    ),
  );
  protected readonly rows = computed(() =>
    this.allocated()
      .filter((kpi) => kpi.unallocatedTarget !== 0)
      .sort((a, b) => ratio(b) - ratio(a)),
  );
  protected readonly completeCount = computed(() => this.allocated().length - this.rows().length);

  protected difference(kpi: UnitKpi): string {
    const rest = kpi.unallocatedTarget ?? 0;
    return this.unitMessage(rest > 0 ? 'unallocated' : 'overAllocated', {
      value: this.amount(Math.abs(rest), kpi.unit),
    });
  }

  /** The allocation page has a tab per month, per quarter and for the year; a half year opens the year. */
  protected link(period: UnitPeriod): string[] {
    const year = period.startDate.slice(0, 4);
    if (this.state.isBranch()) return ['/target-setup', year];
    const month = Number(period.startDate.slice(5, 7));
    const tab = {
      MONTH: `M${month}`,
      QUARTER: `Q${Math.ceil(month / 3)}`,
      HALF_YEAR: 'YEAR',
      YEAR: 'YEAR',
    };
    return ['/target-allocation', year, tab[period.type]];
  }
}

function ratio(kpi: UnitKpi): number {
  return Math.abs((kpi.unallocatedTarget ?? 0) / (kpi.target || 1));
}
