import { Component, HostListener, input, output, signal } from '@angular/core';
import { BulkSubmitCandidate } from '../../core/batch-submit.models';

/**
 * Contextual bulk action bar (inline above table on desktop, pinned bottom on mobile) paired with
 * a confirmation modal listing all selected items before submitting them in a single batch.
 */
@Component({
  selector: 'app-bulk-submit-bar',
  standalone: true,
  templateUrl: './bulk-submit-bar.component.html',
  styleUrls: ['./modal.scss', './bulk-submit-bar.component.scss'],
})
export class BulkSubmitBarComponent {
  readonly items = input.required<readonly BulkSubmitCandidate[]>();
  readonly busy = input(false);
  readonly ariaLabel = input.required<string>();
  readonly selectedCountText = input.required<string>();
  readonly helperText = input('');
  readonly clearLabel = input.required<string>();
  readonly secondaryLabel = input('');
  readonly secondaryDisabled = input(false);
  readonly secondaryTitle = input('');
  readonly submitLabel = input.required<string>();
  readonly submittingLabel = input.required<string>();
  readonly modalTitle = input.required<string>();
  readonly modalLead = input.required<string>();
  readonly cancelLabel = input.required<string>();
  readonly confirmLabel = input.required<string>();
  readonly closeAriaLabel = input('Close');

  readonly clearSelection = output<void>();
  readonly secondaryClicked = output<void>();
  readonly confirmed = output<void>();

  protected readonly confirmOpen = signal(false);

  protected openConfirm(): void {
    if (this.busy() || this.items().length === 0) return;
    this.confirmOpen.set(true);
  }

  protected closeConfirm(): void {
    if (this.busy()) return;
    this.confirmOpen.set(false);
  }

  protected onBackdropClick(event: MouseEvent): void {
    if (event.target === event.currentTarget) this.closeConfirm();
  }

  protected confirmSubmit(): void {
    if (this.busy() || this.items().length === 0) return;
    this.confirmOpen.set(false);
    this.confirmed.emit();
  }

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    if (this.confirmOpen() && !this.busy()) {
      this.confirmOpen.set(false);
    }
  }
}
