import { A11yModule } from '@angular/cdk/a11y';
import { Component, HostListener, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { BulkSubmitCandidate } from '../../core/batch-submit.models';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { periodShort } from './kpi-definitions.utils';

@Component({
  selector: 'app-kpi-reactivate-batch-modal',
  standalone: true,
  imports: [A11yModule, FormsModule],
  templateUrl: './kpi-reactivate-batch-modal.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/dialog.scss',
    './kpi-dialog.scss',
    './kpi-dialog.part2.scss',
  ],
})
export class KpiReactivateBatchModalComponent extends LocalizedComponent {
  readonly items = input.required<readonly BulkSubmitCandidate[]>();
  readonly quarterLabel = input.required<string>();
  readonly endPeriods = input.required<readonly EvaluationPeriodOption[]>();
  readonly busy = input(false);
  readonly closed = output<void>();
  readonly confirmed = output<string | null>();

  protected effectiveToPeriodId = '';

  protected periodLabel(period: EvaluationPeriodOption): string {
    return periodShort({ code: period.code });
  }

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.busy()) this.closed.emit();
  }

  protected submit(): void {
    if (this.busy()) return;
    this.confirmed.emit(this.effectiveToPeriodId || null);
  }
}
