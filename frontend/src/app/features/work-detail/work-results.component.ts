import { Component, computed, input, output } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { SubmissionDetail } from '../../core/result-submission.models';
import { WorkDetail, WorkDetailTransaction } from '../../core/work.models';
import { SubmissionVersionsComponent } from './submission-versions.component';
import { WorkCodesComponent } from './work-codes.component';
import { isOpen, liveCodes } from './work-panel.utils';

/** Transaction codes and every submitted version of one work. */
@Component({
  selector: 'app-work-results',
  imports: [SubmissionVersionsComponent, WorkCodesComponent],
  templateUrl: './work-results.component.html',
  styleUrl: './work-panel.scss',
})
export class WorkResultsComponent extends LocalizedComponent {
  readonly work = input.required<WorkDetail>();
  /** Null when they could not be loaded. */
  readonly submissions = input.required<readonly SubmissionDetail[] | null>();
  readonly isAssignee = input.required<boolean>();
  readonly busy = input(false);
  readonly remove = output<WorkDetailTransaction>();

  protected readonly versions = computed(() =>
    [...(this.submissions() ?? [])].sort((a, b) => b.submissionNo - a.submissionNo),
  );
  protected readonly canEdit = computed(() => this.isAssignee() && isOpen(this.work()));
  /** Removing the only code would take the submitted work apart, so it can only be replaced. */
  protected readonly isLast = computed(() => liveCodes(this.work()).length === 1);
  protected readonly lastIsFixed = computed(
    () => this.isLast() && liveCodes(this.work())[0].status !== 'MATCHED',
  );
  protected readonly removable = computed(() =>
    this.canEdit() && !this.isLast()
      ? liveCodes(this.work()).filter((code) => code.status !== 'MATCHED')
      : [],
  );
  protected readonly kpiHint = computed(() => {
    const kpis = this.work().relatedKpis ?? [];
    return kpis.length > 0
      ? this.i18n.translate('workPanel.results.kpiHint', {
          kpi: kpis.map((kpi) => kpi.name).join(', '),
        })
      : this.localization.workPanel.results.noKpi;
  });
}
