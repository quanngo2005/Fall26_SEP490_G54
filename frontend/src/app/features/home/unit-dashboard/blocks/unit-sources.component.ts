import { Component, computed } from '@angular/core';
import { RouterLink } from '@angular/router';
import { UnitImportSource, UnitSource } from '../../../../core/unit-dashboard.models';
import { StatusBadgeComponent } from '../../../../shared/ui/status-badge.component';
import { UnitDashboardDisplay } from '../unit-dashboard-display';

/** DM: the last Core Banking file of the department. BM: how far each department's sources are complete. */
@Component({
  selector: 'app-unit-sources',
  imports: [RouterLink, StatusBadgeComponent],
  templateUrl: './unit-sources.component.html',
  styleUrl: './unit-sources.component.scss',
})
export class UnitSourcesComponent extends UnitDashboardDisplay {
  protected readonly units = computed(() => {
    const data = this.state.data();
    if (!data) return [];
    return data.children
      .filter((child) => child.type === 'UNIT')
      .map((child) => ({
        id: child.id,
        name: child.name,
        dates: data.sources.map((source) => {
          const late = source.lateUnits.find((unit) => unit.unitId === child.id);
          return {
            source: source.source,
            isLate: late !== undefined,
            date: late ? late.completeThrough : this.provenThrough(source),
          };
        }),
      }));
  });

  /** A unit that is not late covers the required day and is never behind the slowest unit. */
  private provenThrough(source: UnitSource): string | null {
    const { completeThrough, requiredThrough } = source;
    return this.state.data()?.closedThrough && (requiredThrough ?? '') > (completeThrough ?? '')
      ? requiredThrough
      : completeThrough;
  }

  protected sourceName(source: UnitImportSource): string {
    return this.unitMessage('sourceThrough', {
      source: this.localization.salesDashboard.source[source],
    });
  }
}
