import { A11yModule } from '@angular/cdk/a11y';
import { Component, HostListener, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkTransactions } from '../../core/result-submission.models';
import { ResultSubmissionService } from '../../core/result-submission.service';
import { WorkDetail } from '../../core/work.models';
import { apiErrorCode } from '../campaigns/campaign.utils';

/** Same limits as the server. */
const MAX_CIF_LENGTH = 50;
const MAX_REASON_LENGTH = 500;

/**
 * The assignee corrects a mistyped customer CIF before the work is confirmed (`PATCH /works/{id}/customer-cif`).
 * `locked` tells the drawer that the server refused because the work or its codes changed meanwhile.
 */
@Component({
  selector: 'app-correct-cif-dialog',
  standalone: true,
  imports: [A11yModule, FormsModule],
  templateUrl: './correct-cif-dialog.component.html',
  styleUrls: ['../../shared/ui/ui-controls.scss', '../../shared/ui/dialog.scss'],
})
export class CorrectCifDialogComponent extends LocalizedComponent {
  private readonly api = inject(ResultSubmissionService);

  readonly work = input.required<WorkDetail>();
  readonly closed = output<void>();
  readonly saved = output<WorkTransactions>();
  readonly locked = output<void>();

  protected readonly maxCif = MAX_CIF_LENGTH;
  protected readonly maxReason = MAX_REASON_LENGTH;
  protected readonly submitted = signal(false);
  protected readonly saving = signal(false);
  /** The CIF the server refused because another customer of the campaign has it. */
  protected readonly takenCif = signal<string | null>(null);
  protected readonly errorText = signal<string | null>(null);

  protected cif = '';
  protected reason = '';

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.saving()) this.closed.emit();
  }

  protected cifError(): string | null {
    const text = this.localization.work.detail.cif;
    const cif = this.normalizedCif();
    if (cif && cif === this.takenCif()) return text.errorTaken;
    if (!this.submitted()) return null;
    if (!cif) return text.cifRequired;
    return cif === this.work().customerCif?.trim().toUpperCase() ? text.cifSame : null;
  }

  protected reasonError(): string | null {
    return this.submitted() && !this.reason.trim()
      ? this.localization.work.detail.cif.reasonRequired
      : null;
  }

  protected submit(): void {
    this.submitted.set(true);
    if (this.saving() || this.cifError() || this.reasonError()) return;

    const cif = this.normalizedCif();
    this.saving.set(true);
    this.errorText.set(null);
    this.api.correctCustomerCif(this.work().id, cif, this.reason.trim()).subscribe({
      next: (result) => {
        this.saving.set(false);
        this.saved.emit(result);
      },
      error: (error: unknown) => {
        this.saving.set(false);
        const code = apiErrorCode(error);
        if (code === 'CAMPAIGN_CUSTOMER_CIF_TAKEN') this.takenCif.set(cif);
        else if (code === 'WORK_CUSTOMER_CIF_LOCKED') this.locked.emit();
        else this.errorText.set(this.localization.work.detail.cif.errorGeneric);
      },
    });
  }

  private normalizedCif(): string {
    return this.cif.trim().toUpperCase();
  }
}
