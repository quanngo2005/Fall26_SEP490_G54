import { Component, computed, input, signal } from '@angular/core';
import { CampaignApprovalIssue, CampaignIssueCode } from '../../core/campaign.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { fillTemplate, issueCount } from './campaign.utils';

const MAX_PEOPLE = 4;
const SHOWN_PEOPLE = 3;

/** "Kiểm tra trước khi duyệt": what a plan still needs before approval, one row per kind of issue. */
@Component({
  selector: 'app-campaign-check-panel',
  templateUrl: './campaign-check-panel.component.html',
  styleUrls: ['../../shared/ui/workspace-page.scss', './campaign-check-panel.component.scss'],
})
export class CampaignCheckPanelComponent extends LocalizedComponent {
  readonly issues = input.required<CampaignApprovalIssue[]>();
  /** Tells the plan's department that the Branch Manager has to wait. */
  readonly showWaiting = input(false);

  protected readonly expanded = signal<CampaignIssueCode | null>(null);
  protected readonly blocking = computed(() => issueCount(this.issues(), true));
  protected readonly warnings = computed(() => issueCount(this.issues(), false));
  protected readonly rows = computed(() =>
    [...new Set(this.issues().map(({ code }) => code))].map((code) => {
      const issues = this.issues().filter((issue) => issue.code === code);
      const people = issues
        .filter(({ employeeId }) => employeeId)
        .map((p) => p.employeeName + (p.jobPositionTitle ? ` (${p.jobPositionTitle})` : ''));
      const all = people.length <= MAX_PEOPLE || this.expanded() === code;
      return {
        code,
        isBlocking: issues[0].isBlocking,
        count: people.length,
        names: (all ? people : people.slice(0, SHOWN_PEOPLE)).join(', '),
        hidden: all ? 0 : people.length - SHOWN_PEOPLE,
      };
    }),
  );
  protected readonly fill = fillTemplate;
}
