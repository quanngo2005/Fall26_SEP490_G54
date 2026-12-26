import { A11yModule } from '@angular/cdk/a11y';
import { Component, HostListener, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { BulkSubmitCandidate } from '../../core/batch-submit.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';

const MAX_REASON_LENGTH = 500;

@Component({
  selector: 'app-kpi-deactivate-batch-modal',
  standalone: true,
  imports: [A11yModule, FormsModule],
  templateUrl: './kpi-deactivate-batch-modal.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/dialog.scss',
    './kpi-dialog.scss',
    './kpi-dialog.part2.scss',
  ],
})
export class KpiDeactivateBatchModalComponent extends LocalizedComponent {
  readonly items = input.required<readonly BulkSubmitCandidate[]>();
  readonly quarterLabel = input.required<string>();
  readonly busy = input(false);
  readonly closed = output<void>();
  readonly confirmed = output<string>();

  protected readonly maxReason = MAX_REASON_LENGTH;
  protected reason = '';
  protected readonly submitted = signal(false);

  protected get reasonMissing(): boolean {
    return this.reason.trim().length === 0;
  }

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.busy()) this.closed.emit();
  }

  protected submit(): void {
    this.submitted.set(true);
    if (this.reasonMissing || this.busy()) return;
    this.confirmed.emit(this.reason.trim());
  }
}
