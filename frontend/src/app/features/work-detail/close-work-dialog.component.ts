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
import { SubmissionDetail } from '../../core/result-submission.models';
import { WorkDetail, WorkOutcome } from '../../core/work.models';
import { WorkService } from '../../core/work.service';
import { failureText, isReturned, liveCodes, waitingCodes, workLabel } from './work-panel.utils';

const FINISHED: readonly WorkOutcome[] = ['SUCCESS', 'REFUSED'];
const STOPPED: readonly WorkOutcome[] = [
  'UNREACHABLE',
  'NOT_ELIGIBLE',
  'DISCONTINUED',
  'CREATED_BY_MISTAKE',
];
const MAX_REASON_LENGTH = 500;

/** M4: the assignee says how the work ended (`PATCH /works/{id}/status` with an outcome). */
@Component({
  selector: 'app-close-work-dialog',
  imports: [A11yModule, FormsModule],
  templateUrl: './close-work-dialog.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/dialog.scss',
    './work-dialog.scss',
  ],
})
export class CloseWorkDialogComponent extends LocalizedComponent {
  private readonly works = inject(WorkService);
  private readonly destroyRef = inject(DestroyRef);

  readonly work = input.required<WorkDetail>();
  readonly latest = input<SubmissionDetail | null>(null);
  readonly closed = output<void>();
  readonly saved = output<WorkDetail>();
  readonly submitFirst = output<void>();
  readonly withdraw = output<void>();

  protected readonly maxReason = MAX_REASON_LENGTH;
  protected readonly label = workLabel;
  protected readonly outcome = signal<WorkOutcome | null>(null);
  protected readonly reason = signal('');
  protected readonly mistaken = signal(false);
  protected readonly attempted = signal(false);
  protected readonly saving = signal(false);
  protected readonly errorText = signal<string | null>(null);

  protected readonly pending = computed(() => this.latest()?.status === 'SUBMITTED');
  protected readonly returned = computed(() => isReturned(this.work(), this.latest()));
  protected readonly isStop = computed(() => STOPPED.includes(this.outcome() ?? 'SUCCESS'));
  /** A campaign customer who agreed can only be closed as a success. */
  protected readonly groups = computed(() => {
    const text = this.localization.workClose;
    return this.work().businessCampaignId
      ? [{ name: '', options: FINISHED.slice(0, 1) }]
      : [
          { name: text.finished, options: FINISHED },
          { name: text.stop, options: STOPPED },
        ];
  });
  protected readonly title = computed(() =>
    this.isStop() ? this.localization.workClose.stopTitle : this.localization.workClose.title,
  );
  protected readonly needsCode = computed(
    () =>
      this.outcome() === 'SUCCESS' &&
      !!this.work().relatedKpis?.length &&
      liveCodes(this.work()).length === 0,
  );
  /** The only code of a refused work may simply have been typed wrong. */
  protected readonly suspect = computed(() => {
    const codes = liveCodes(this.work());
    return this.outcome() === 'REFUSED' && codes.length === 1 && codes[0].status !== 'MATCHED'
      ? codes[0]
      : null;
  });
  protected readonly isMistake = computed(() => this.mistaken() && !!this.suspect());
  protected readonly waiting = computed(() => {
    const codes = waitingCodes(this.work());
    const outcome = this.outcome();
    return outcome && outcome !== 'SUCCESS' && codes.length > 0 && !this.isMistake()
      ? this.i18n.translate('workClose.waiting', {
          codes: codes.map((code) => code.transactionCode).join(', '),
        })
      : '';
  });
  protected readonly canRemoveCode = computed(() => liveCodes(this.work()).length > 1);
  protected readonly needsReason = computed(() => this.isStop() || this.isMistake());

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.saving()) this.closed.emit();
  }

  protected hint(outcome: WorkOutcome): string {
    const hints = this.localization.workClose.hint;
    if (outcome === 'REFUSED') return hints.REFUSED;
    if (outcome !== 'SUCCESS') return '';
    return this.work().relatedKpis?.length ? hints.SUCCESS : hints.noKpi;
  }

  protected submit(): void {
    this.attempted.set(true);
    const outcome = this.outcome();
    if (this.saving() || !outcome || (this.needsReason() && !this.reason().trim())) return;
    const mistake = this.isMistake() ? this.suspect() : null;
    this.saving.set(true);
    this.errorText.set(null);
    this.works
      .changeStatus(this.work().id, {
        status: this.isStop() ? 'CANCELLED' : 'DONE',
        outcome,
        ...(this.needsReason() ? { reason: this.reason().trim() } : {}),
        ...(mistake ? { mistakenTransactionIds: [mistake.id] } : {}),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (work) => this.saved.emit(work),
        error: (error: unknown) => {
          this.saving.set(false);
          this.errorText.set(failureText(error, this.localization.workPanel.failed));
        },
      });
  }
}
