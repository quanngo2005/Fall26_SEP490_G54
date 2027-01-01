import { Component, computed, input, output } from '@angular/core';
import { CampaignDetail } from '../../core/campaign.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { LayoutIconComponent } from '../../shared/layout/layout-icon.component';
import { AppDatePipe } from '../../shared/pipes';
import { daysBetween, fillTemplate, kpiFigures } from './campaign.utils';

/** "Thông tin kế hoạch": the figures to decide by on top, the rest of the plan below. */
@Component({
  selector: 'app-campaign-plan-info',
  imports: [AppDatePipe, LayoutIconComponent],
  templateUrl: './campaign-plan-info.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    './campaign-plan-info.component.scss',
  ],
})
export class CampaignPlanInfoComponent extends LocalizedComponent {
  readonly campaign = input.required<CampaignDetail>();
  readonly showCustomers = output<void>();

  /** Days the campaign runs, both ends included. */
  protected readonly days = computed(
    () => daysBetween(this.campaign().startDate, this.campaign().endDate) + 1,
  );

  protected target(): { value: string; unit: string } | null {
    const { targetUnit, targetValue } = this.campaign();
    return targetValue === null ? null : kpiFigures(this.i18n, targetUnit, targetValue);
  }

  /** "Mở tài khoản · bình quân 10 tài khoản/người" */
  protected product(): string {
    const { workTypes, participants, targetUnit, targetValue } = this.campaign();
    const names = workTypes.map(({ name }) => name).join(', ');
    if (targetValue === null || !participants.length) return names;
    const { value, unit } = kpiFigures(this.i18n, targetUnit, targetValue / participants.length);
    const each = fillTemplate(this.localization.campaign.averageTarget, { value, unit });
    return `${names} · ${each}`;
  }

  /** " · bắt đầu sau 8 ngày", by the server's day; empty once the start day has come. */
  protected startsIn(): string {
    const toStart = this.campaign().metrics.daysLeft - this.days() + 1;
    return toStart > 0
      ? ` · ${fillTemplate(this.localization.campaign.daysToStart, { days: toStart })}`
      : '';
  }

  protected customersEach(): string {
    const { metrics, participants } = this.campaign();
    if (!metrics.customerTotal || !participants.length) return '';
    return fillTemplate(this.localization.campaign.averageCustomers, {
      count: this.i18n.formatNumber(
        Math.round((metrics.customerTotal / participants.length) * 10) / 10,
      ),
    });
  }
}
