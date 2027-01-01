import { Component, computed, input } from '@angular/core';
import { CampaignStatus } from '../../core/campaign.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { LayoutIconComponent } from '../../shared/layout/layout-icon.component';
import { statusBadgeClass } from './campaign.utils';

export const CAMPAIGN_STATUS_ICON: Record<CampaignStatus, string> = {
  PLANNED: 'clock',
  RUNNING: 'play',
  PAUSED: 'clock',
  COMPLETED: 'done',
  CANCELLED: 'close',
};

/** The campaign's status: an icon and its name. */
@Component({
  selector: 'app-campaign-status-badge',
  imports: [LayoutIconComponent],
  template: `
    <span class="status-badge" [class]="tone()"> <app-layout-icon [name]="icon()" />{{label()}}</span>
  `,
  styleUrl: '../../shared/ui/workspace-page.scss',
  styles: `
    :host {
      display: inline-flex;
    }
    .status-badge::before {
      content: none;
    }
    app-layout-icon {
      width: 13px;
      height: 13px;
    }
  `,
})
export class CampaignStatusBadgeComponent extends LocalizedComponent {
  readonly status = input.required<CampaignStatus>();
  protected readonly tone = computed(() => statusBadgeClass(this.status()));
  protected readonly icon = computed(() => CAMPAIGN_STATUS_ICON[this.status()]);

  protected label(): string {
    return this.localization.campaign.status[this.status()] ?? this.status();
  }
}
