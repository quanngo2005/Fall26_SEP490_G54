import { Component, computed, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { MySubmissionService } from '../../core/my-submission.service';
import { SubmissionDetail, SubmissionMetricItem } from '../../core/result-submission.models';
import { WorkDetail, WorkDetailTransaction } from '../../core/work.models';
import { LayoutIconComponent } from '../../shared/layout';
import { StatusBadgeComponent, StatusBadgeTone } from '../../shared/ui';
import { submissionText } from '../../shared/ui/display';
import { openBlob } from '../appeals/appeal-display';
import { dateOnly } from '../work-board/work-board.utils';
import { isMistake, isOpen, liveCodes, SUBMISSION_TONE } from './work-panel.utils';

/** Transaction codes and every submitted version of one work. */
@Component({
  selector: 'app-work-results',
  imports: [LayoutIconComponent, StatusBadgeComponent],
  templateUrl: './work-results.component.html',
  styleUrls: ['./work-panel.scss', './work-results.component.scss'],
})
export class WorkResultsComponent extends LocalizedComponent {
  private readonly files = inject(MySubmissionService);
  private readonly destroyRef = inject(DestroyRef);

  readonly work = input.required<WorkDetail>();
  /** Null when they could not be loaded. */
  readonly submissions = input.required<readonly SubmissionDetail[] | null>();
  readonly isAssignee = input.required<boolean>();
  readonly busy = input(false);
  readonly remove = output<WorkDetailTransaction>();

  protected readonly fileFailed = signal(false);
  protected readonly noteOf = submissionText;
  protected readonly versions = computed(() =>
    [...(this.submissions() ?? [])].sort((a, b) => b.submissionNo - a.submissionNo),
  );
  protected readonly canEdit = computed(() => this.isAssignee() && isOpen(this.work()));
  /** Removing the only code would take the submitted work apart, so it can only be replaced. */
  protected readonly isLast = computed(() => liveCodes(this.work()).length === 1);
  protected readonly lastIsFixed = computed(
    () => this.isLast() && liveCodes(this.work())[0].status !== 'MATCHED',
  );
  protected readonly kpiHint = computed(() => {
    const kpis = this.work().relatedKpis ?? [];
    return kpis.length > 0
      ? this.i18n.translate('workPanel.results.kpiHint', {
          kpi: kpis.map((kpi) => kpi.name).join(', '),
        })
      : this.localization.workPanel.results.noKpi;
  });

  protected canRemove(code: WorkDetailTransaction): boolean {
    return this.canEdit() && !this.isLast() && code.status !== 'MATCHED' && !isMistake(code);
  }

  protected badge(code: WorkDetailTransaction): { tone: StatusBadgeTone; label: string } {
    const names = this.localization.workPanel.codes.status;
    if (isMistake(code)) return { tone: 'neutral', label: names.MISTAKE };
    if (code.status === 'MATCHED') return { tone: 'success', label: names.MATCHED };
    if (code.status === 'NOT_MATCHED') return { tone: 'danger', label: names.NOT_MATCHED };
    return { tone: 'warning', label: code.reason ? names.CHECK : names.IN_REVIEW };
  }

  protected note(code: WorkDetailTransaction): string {
    const text = this.localization.workPanel.codes;
    if (code.status === 'MATCHED') {
      return [
        code.transactionDate ? this.i18n.formatDate(dateOnly(code.transactionDate)) : '',
        code.amount ? this.i18n.formatCurrency(code.amount) : '',
      ]
        .filter(Boolean)
        .join(' · ');
    }
    if (isMistake(code)) return text.mistake;
    if (code.reason === 'REVIEW_DISMISSED') return text.dismissed;
    if (code.reason === 'NO_IMPORT_TIMEOUT') return text.late;
    const reasons: Readonly<Record<string, string>> = this.localization.myWork.codeReason;
    return code.reason ? (reasons[code.reason] ?? reasons['OTHER']) : text.waiting;
  }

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

  protected value(metric: SubmissionMetricItem): string {
    const amount =
      metric.unit === 'VND'
        ? this.i18n.formatCurrency(metric.value)
        : `${this.i18n.formatNumber(metric.value)} ${metric.unit}`;
    return metric.denominator
      ? `${amount} / ${this.i18n.formatNumber(metric.denominator)}`
      : amount;
  }

  protected open(evidenceId: string): void {
    this.fileFailed.set(false);
    this.files
      .evidence(evidenceId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: openBlob, error: () => this.fileFailed.set(true) });
  }
}
