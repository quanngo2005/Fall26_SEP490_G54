import { Component, computed, input, output } from '@angular/core';
import { CustomerAssigneeSummary } from '../../core/campaign-customer.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { percentOf } from './campaign.utils';

/** Reach and conversion of each employee, with the counts behind them in a table. */
@Component({
  selector: 'app-campaign-staff-chart',
  templateUrl: './campaign-staff-chart.component.html',
  styleUrls: [
    '../../shared/ui/workspace-page.scss',
    '../../shared/ui/workspace-page.part2.scss',
    './campaign-staff-chart.component.scss',
  ],
})
export class CampaignStaffChartComponent extends LocalizedComponent {
  readonly rows = input.required<CustomerAssigneeSummary[]>();
  /** The employee whose customers to show. */
  readonly opened = output<string>();

  /** The employee who reached the smallest share of their customers comes first. */
  protected readonly staff = computed(() =>
    this.rows()
      .map((row) => ({
        ...row,
        reach: percentOf(row.reached, row.assigned),
        conversion: percentOf(row.confirmed, row.assigned),
      }))
      .sort((a, b) => a.reached / a.assigned - b.reached / b.assigned),
  );

  protected get text() {
    return this.localization.campaignOverview;
  }
}
