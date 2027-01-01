import { Component, DestroyRef, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { MySubmissionService } from '../../core/my-submission.service';
import { SubmissionDetail, SubmissionMetricItem } from '../../core/result-submission.models';
import { LayoutIconComponent } from '../../shared/layout';
import { submissionText } from '../../shared/ui/display';
import { openBlob } from '../appeals/appeal-display';

/** What the employee declared in one version: values, note and evidence files. */
@Component({
  selector: 'app-submission-content',
  imports: [LayoutIconComponent],
  templateUrl: './submission-content.component.html',
  styleUrls: ['./work-panel.scss', './submission-content.component.scss'],
})
export class SubmissionContentComponent extends LocalizedComponent {
  private readonly files = inject(MySubmissionService);
  private readonly destroyRef = inject(DestroyRef);

  readonly item = input.required<SubmissionDetail>();
  /** Says so when there is no note or no file, instead of leaving them out. */
  readonly nameMissing = input(false);

  protected readonly fileFailed = signal(false);
  protected readonly noteOf = submissionText;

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
