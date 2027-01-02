import { Component, computed, input, output } from '@angular/core';
import {
  CampaignCustomerSummary,
  CUSTOMER_GROUPS,
  CustomerGroup,
  LostReason,
} from '../../core/campaign-customer.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { fillTemplate, percentOf } from './campaign.utils';

const CENTER = 100;
const RADIUS = 98;

/** Point at an angle (radians from twelve o'clock) of the 200×200 chart. */
function point(angle: number): string {
  const x = CENTER + RADIUS * Math.sin(angle);
  const y = CENTER - RADIUS * Math.cos(angle);
  return `${x.toFixed(2)} ${y.toFixed(2)}`;
}

/** The assigned customers by group, and why customers were lost. */
@Component({
  selector: 'app-campaign-groups-chart',
  templateUrl: './campaign-groups-chart.component.html',
  styleUrls: ['../../shared/ui/workspace-page.scss', './campaign-groups-chart.component.scss'],
})
export class CampaignGroupsChartComponent extends LocalizedComponent {
  readonly summary = input.required<CampaignCustomerSummary>();
  readonly opened = output<{ group: CustomerGroup } | { lostReason: LostReason }>();

  protected readonly fill = fillTemplate;
  protected readonly total = computed(() => this.summary().total - this.summary().unassigned);

  protected readonly groups = computed(() => {
    let end = 0;
    return CUSTOMER_GROUPS.map((group) => {
      const count = this.summary().byGroup.find((g) => g.status === group)?.count ?? 0;
      const start = end;
      end += (count / (this.total() || 1)) * 2 * Math.PI;
      const large = end - start > Math.PI ? 1 : 0;
      return {
        group,
        count,
        percent: percentOf(count, this.total()),
        // One group holding everyone is a full circle, which an arc cannot draw.
        full: count > 0 && count === this.total(),
        path: `M100 100L${point(start)}A${RADIUS} ${RADIUS} 0 ${large} 1 ${point(end)}Z`,
      };
    });
  });

  protected readonly lost = computed(() =>
    this.summary().byLostReason.reduce((sum, r) => sum + r.count, 0),
  );
  protected readonly reasons = computed(() => {
    const rows = [...this.summary().byLostReason].sort((a, b) => b.count - a.count);
    const max = rows[0]?.count || 1;
    return rows.map((row) => ({ ...row, width: (row.count * 100) / max }));
  });

  protected get text() {
    return this.localization.campaignOverview;
  }
}
