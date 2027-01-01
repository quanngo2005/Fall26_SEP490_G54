import { A11yModule } from '@angular/cdk/a11y';
import {
  Component,
  computed,
  DestroyRef,
  HostListener,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkDetail, WorkReopenReason } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { failureText, workLabel } from './work-panel.utils';

const MAX_REASON_LENGTH = 500;

/**
 * M4, after a work has ended: the assignee reopens it, or a manager takes a stopped work out of the on-time rate.
 * Both show how it ended and ask for a reason.
 */
@Component({
  selector: 'app-reopen-work-dialog',
  imports: [A11yModule, FormsModule],
  templateUrl: './reopen-work-dialog.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/dialog.scss',
    './work-dialog.scss',
  ],
})
export class ReopenWorkDialogComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);
  private readonly destroyRef = inject(DestroyRef);

  readonly work = input.required<WorkDetail>();
  readonly mode = input.required<'reopen' | 'exclude'>();
  readonly closed = output<void>();
  readonly saved = output<WorkDetail>();

  protected readonly maxReason = MAX_REASON_LENGTH;
  protected readonly label = workLabel;
  protected readonly reasons: readonly WorkReopenReason[] = [
    'NOTE_ONLY',
    'CLOSED_BY_MISTAKE',
    'MORE_WORK',
  ];
  protected readonly code = signal<WorkReopenReason | null>(null);
  protected readonly reason = signal('');
  protected readonly attempted = signal(false);
  protected readonly saving = signal(false);
  protected readonly errorText = signal<string | null>(null);

  protected readonly isReopen = computed(() => this.mode() === 'reopen');
  protected readonly needsReason = computed(() => !this.isReopen() || this.code() === 'NOTE_ONLY');
  protected readonly reasonLabel = computed(() => {
    const { reopen, exclude } = this.localization.workClose;
    if (!this.isReopen()) return exclude.why;
    return this.code() === 'NOTE_ONLY' ? reopen.note : reopen.details;
  });
  protected readonly outcome = computed(() => {
    const { outcome, status } = this.work();
    if (outcome) return this.localization.myWork.outcome[outcome];
    return status === 'CANCELLED'
      ? this.localization.myWork.state.stopped
      : this.localization.myWork.outcome.SUCCESS;
  });
  protected readonly endedOn = computed(() => {
    const at = this.work().closing?.at ?? this.work().completedAt;
    return at ? this.i18n.formatDate(at, 'DD/MM/YYYY HH:mm') : this.localization.workPanel.none;
  });

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.saving()) this.closed.emit();
  }

  protected submit(): void {
    this.attempted.set(true);
    const { id } = this.work();
    const code = this.code();
    const reason = this.reason().trim();
    if (this.saving() || (this.isReopen() && !code) || (this.needsReason() && !reason)) return;
    this.saving.set(true);
    this.errorText.set(null);
    const request = code
      ? this.works.changeStatus(id, {
          status: 'IN_PROGRESS',
          reasonCode: code,
          ...(reason ? { reason } : {}),
        })
      : this.works.excludeFromOnTimeRate(id, reason);
    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (work) => this.saved.emit(work),
      error: (error: unknown) => {
        this.saving.set(false);
        this.errorText.set(failureText(error, this.localization.workPanel.failed));
      },
    });
  }
}
