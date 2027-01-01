import { Component, input } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { SubmissionDetail } from '../../core/result-submission.models';
import { StatusBadgeComponent, StatusBadgeTone } from '../../shared/ui';
import { SubmissionContentComponent } from './submission-content.component';
import { SUBMISSION_TONE } from './work-panel.utils';

/** Submitted versions with who decided them, in the order given. */
@Component({
  selector: 'app-submission-versions',
  imports: [StatusBadgeComponent, SubmissionContentComponent],
  templateUrl: './submission-versions.component.html',
  styleUrls: ['./work-panel.scss', './submission-versions.component.scss'],
})
export class SubmissionVersionsComponent extends LocalizedComponent {
  readonly items = input.required<readonly SubmissionDetail[]>();

  protected status(item: SubmissionDetail): { tone: StatusBadgeTone; label: string } {
    const names: Readonly<Record<string, string>> = this.localization.workPanel.submission;
    return {
      tone: SUBMISSION_TONE[item.status] ?? 'neutral',
      label: names[item.status] ?? item.status,
    };
  }

  protected decidedBy(item: SubmissionDetail): string {
    if (item.returnReason) {
      return this.i18n.translate('workPanel.results.returnedBy', {
        name: item.reviewedByName ?? '',
        reason: item.returnReason,
      });
    }
    if (item.approvedBy === 'CORE') return this.localization.workPanel.results.byCore;
    return item.approvedBy === 'MANAGER' && item.reviewedByName
      ? this.i18n.translate('workPanel.results.byManager', { name: item.reviewedByName })
      : '';
  }
}
