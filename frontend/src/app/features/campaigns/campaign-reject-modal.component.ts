import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { CampaignDetail } from '../../core/campaign.models';
import { CampaignService } from '../../core/campaign.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { fillTemplate, serverMessage } from './campaign.utils';

/** Rejects a plan, which cancels it for good; the reason is required. */
@Component({
  selector: 'app-campaign-reject-modal',
  imports: [FormsModule],
  templateUrl: './campaign-reject-modal.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.part2.scss',
    '../../shared/ui/modal.scss',
  ],
  styles: `
    .field label {
      font-size: 13px;
      letter-spacing: 0;
      text-transform: none;
    }
    .required {
      color: #be123c;
    }
    .button-danger {
      background: #be123c;
      color: #fff;
    }
  `,
})
export class CampaignRejectModalComponent extends LocalizedComponent {
  private readonly api = inject(CampaignService);
  private readonly destroyRef = inject(DestroyRef);

  readonly campaign = input.required<CampaignDetail>();
  readonly closed = output<void>();
  readonly rejected = output<void>();

  protected readonly reason = signal('');
  protected readonly missing = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected warning(): string {
    const text = this.localization.campaign.approval;
    const count = this.campaign().metrics.customerTotal;
    return count > 0
      ? fillTemplate(text.rejectWarning, { count: this.i18n.formatNumber(count) })
      : text.rejectWarningEmpty;
  }

  protected close(): void {
    if (!this.saving()) this.closed.emit();
  }

  protected submit(): void {
    const note = this.reason().trim();
    this.missing.set(!note);
    if (!note || this.saving()) return;
    this.saving.set(true);
    this.error.set(null);
    this.api
      .decide(this.campaign().id, { decision: 'REJECT', note })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.rejected.emit(),
        error: (error: unknown) => {
          this.saving.set(false);
          this.error.set(serverMessage(error) ?? this.localization.campaign.genericError);
        },
      });
  }
}
