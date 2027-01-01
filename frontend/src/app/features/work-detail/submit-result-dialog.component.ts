import { A11yModule } from '@angular/cdk/a11y';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  HostListener,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { catchError, concat, last, map, Observable, of, switchMap } from 'rxjs';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import {
  SubmissionContext,
  SubmissionDetail,
  SubmissionKpiCriteria,
  SubmissionMetricInput,
} from '../../core/result-submission.models';
import { ResultSubmissionService } from '../../core/result-submission.service';
import { WorkDetail, WorkDetailTransaction } from '../../core/work.models';
import { apiErrorCode } from '../campaigns/campaign.utils';
import { isReturned, liveCodes, waitingCodes, workLabel, wrongCodes } from './work-panel.utils';

/** Same limits as the server. */
const MAX_CODES = 10;
const MAX_CODE_LENGTH = 100;
const MAX_CIF_LENGTH = 50;
const MAX_NOTE_LENGTH = 1000;
const BYTES_PER_MB = 1_048_576;

export type SubmitMode = 'submit' | 'resubmit' | 'fix';

export interface ResultSubmitted {
  mode: SubmitMode;
  /** The result is saved, but a code taken out of the list is still on the work. */
  oldCodeKept: boolean;
}

/** One KPI line; the values stay text until they are sent. */
interface MetricDraft {
  criteria: SubmissionKpiCriteria;
  value: string;
  denominator: string;
}

/** One transaction code per line, without repeats. */
export function parseTransactionCodes(raw: string): string[] {
  return [
    ...new Set(
      raw
        .split(/[\n,;]+/)
        .map((line) => line.trim().toUpperCase())
        .filter(Boolean),
    ),
  ];
}

export function fileExtension(name: string): string {
  const dot = name.lastIndexOf('.');
  return dot < 0 ? '' : name.slice(dot).toLowerCase();
}

/**
 * The assignee submits or resubmits a result, or replaces a code Core refused. A result and its new codes are saved together
 * (`POST /works/{id}/submissions`); a code taken out of the list is removed by a second call.
 */
@Component({
  selector: 'app-submit-result-dialog',
  imports: [A11yModule, FormsModule],
  templateUrl: './submit-result-dialog.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/dialog.scss',
    './work-dialog.scss',
    './submit-result-dialog.component.scss',
  ],
})
export class SubmitResultDialogComponent extends LocalizedComponent implements OnInit {
  private readonly api = inject(ResultSubmissionService);
  private readonly destroyRef = inject(DestroyRef);

  readonly work = input.required<WorkDetail>();
  readonly latest = input<SubmissionDetail | null>(null);
  readonly closed = output<void>();
  readonly submittedResult = output<ResultSubmitted>();

  protected readonly maxCodes = MAX_CODES;
  protected readonly maxCif = MAX_CIF_LENGTH;
  protected readonly maxNote = MAX_NOTE_LENGTH;
  protected readonly label = workLabel;

  protected readonly state = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly context = signal<SubmissionContext | null>(null);
  protected readonly metrics = signal<MetricDraft[]>([]);
  protected readonly codesText = signal('');
  protected readonly cif = signal('');
  protected readonly note = signal('');
  protected readonly files = signal<File[]>([]);
  protected readonly fileErrors = signal<string[]>([]);
  protected readonly attempted = signal(false);
  protected readonly saving = signal(false);
  protected readonly errorText = signal<string | null>(null);

  protected readonly mode = computed<SubmitMode>(() =>
    wrongCodes(this.work()).length > 0
      ? 'fix'
      : isReturned(this.work(), this.latest())
        ? 'resubmit'
        : 'submit',
  );
  protected readonly title = computed(() => {
    const text = this.localization.workSubmit;
    return { submit: text.title, resubmit: text.resubmitTitle, fix: text.fixTitle }[this.mode()];
  });
  protected readonly saveLabel = computed(() => this.localization.workSubmit[this.mode()]);
  /** Why the work came back, repeated here so nobody has to close the dialog to read it. */
  protected readonly reminder = computed(() => {
    if (this.mode() === 'resubmit') return this.latest()?.returnReason ?? '';
    const code = wrongCodes(this.work())[0];
    return code
      ? this.i18n.translate(
          `workPanel.remind.wrong.${code.reason === 'PRODUCT_MISMATCH' ? 'PRODUCT_MISMATCH' : 'CUSTOMER_MISMATCH'}`,
          { code: code.transactionCode },
        )
      : '';
  });

  /** Only a campaign customer can get their first CIF here (WORK_TRANSACTION_CONTRACT). */
  protected readonly needsCif = computed(
    () => !this.work().customerCif && !!this.work().businessCampaignId,
  );
  protected readonly codes = computed(() => parseTransactionCodes(this.codesText()));
  protected readonly acceptAttr = computed(() => this.context()?.allowedFileTypes.join(',') ?? '');
  protected readonly filesHint = computed(() => {
    const context = this.context();
    return this.i18n.translate('workSubmit.filesHint', {
      types: (context?.allowedFileTypes ?? [])
        .map((type) => type.replace('.', '').toUpperCase())
        .join(', '),
      max: context?.maxFileCount ?? 0,
    });
  });

  protected readonly codesError = computed(() => {
    const codes = this.codes();
    const text = this.localization.workSubmit.errors;
    const wrong = wrongCodes(this.work()).map((code) => code.transactionCode.toUpperCase());
    const kept = liveCodes(this.work()).filter((code) => code.status === 'MATCHED').length;
    const same = codes.find((code) => wrong.includes(code));
    if (codes.length + kept > MAX_CODES) {
      return this.i18n.translate('workSubmit.errors.tooMany', { max: MAX_CODES });
    }
    if (codes.some((code) => code.length > MAX_CODE_LENGTH)) {
      return this.i18n.translate('workSubmit.errors.tooLong', { max: MAX_CODE_LENGTH });
    }
    if (same) return this.i18n.translate('workSubmit.errors.sameWrong', { code: same });
    if (codes.length > 0) return null;
    if (this.mode() === 'fix') return text.needCode;
    return this.files().length === 0 && kept === 0 ? text.needOne : null;
  });
  protected readonly cifError = computed(() =>
    this.needsCif() && this.codes().length > 0 && !this.cif().trim()
      ? this.localization.workSubmit.errors.cif
      : null,
  );

  ngOnInit(): void {
    this.codesText.set(
      waitingCodes(this.work())
        .map((code) => code.transactionCode)
        .join('\n'),
    );
    if (this.mode() === 'fix') {
      this.state.set('ready');
      return;
    }
    this.api
      .getSubmissionContext(this.work().id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (context) => {
          this.context.set(context);
          this.metrics.set(
            context.kpiCriteria
              .filter((criteria) => criteria.isRequired)
              .map((criteria) => ({ criteria, value: '', denominator: '' })),
          );
          this.state.set('ready');
        },
        error: () => this.state.set('error'),
      });
  }

  @HostListener('document:keydown.escape')
  protected close(): void {
    if (!this.saving()) this.closed.emit();
  }

  // ---- achieved value -------------------------------------------------------------------------------

  protected metricLabel(draft: MetricDraft): string {
    const text = this.localization.workSubmit;
    const unit = draft.criteria.unit === 'VND' ? text.vnd : draft.criteria.unit;
    const name = this.metrics().length > 1 ? draft.criteria.name : text.value;
    return `${name} (${unit})`;
  }

  protected isRatio(draft: MetricDraft): boolean {
    return draft.criteria.aggregationType.toUpperCase() === 'RATIO';
  }

  /** Whole numbers, grouped while typing; the raw digits are what is sent. */
  protected setMetric(
    index: number,
    field: 'value' | 'denominator',
    target: EventTarget | null,
  ): void {
    const box = target as HTMLInputElement;
    const digits = box.value.replace(/\D/g, '');
    this.metrics.update((list) =>
      list.map((draft, i) => (i === index ? { ...draft, [field]: digits } : draft)),
    );
    box.value = this.grouped(digits);
  }

  protected grouped(digits: string): string {
    return digits ? this.i18n.formatNumber(digits) : '';
  }

  // ---- files ----------------------------------------------------------------------------------------

  protected onPick(event: Event): void {
    const box = event.target as HTMLInputElement;
    this.addFiles(Array.from(box.files ?? []));
    box.value = '';
  }

  protected removeFile(file: File): void {
    this.files.update((list) => list.filter((item) => item !== file));
    this.fileErrors.set([]);
  }

  private addFiles(incoming: File[]): void {
    const context = this.context();
    if (!context) return;
    const accepted = [...this.files()];
    const errors: string[] = [];
    const reject = (key: string, params: Record<string, string | number>): void => {
      errors.push(this.i18n.translate(`workSubmit.errors.${key}`, params));
    };
    for (const file of incoming) {
      const { name } = file;
      if (!context.allowedFileTypes.includes(fileExtension(name))) reject('fileType', { name });
      else if (file.size === 0) reject('fileEmpty', { name });
      else if (file.size > context.maxFileSizeBytes) {
        reject('fileSize', { name, max: Math.round(context.maxFileSizeBytes / BYTES_PER_MB) });
      } else if (accepted.length >= context.maxFileCount) {
        reject('fileCount', { max: context.maxFileCount });
        break;
      } else if (!accepted.some((item) => item.name === name && item.size === file.size)) {
        accepted.push(file);
      }
    }
    this.files.set(accepted);
    this.fileErrors.set(errors);
  }

  // ---- save -----------------------------------------------------------------------------------------

  protected submit(): void {
    this.attempted.set(true);
    const badValue = this.metrics().some(
      (draft) => !Number(draft.value) || (this.isRatio(draft) && !Number(draft.denominator)),
    );
    if (this.saving() || this.state() !== 'ready') return;
    if (badValue || this.codesError() || this.cifError()) return;

    const typed = this.codes();
    const current = liveCodes(this.work());
    const added = typed.filter(
      (code) => !current.some((item) => item.transactionCode.toUpperCase() === code),
    );
    const removed = (
      this.mode() === 'fix' ? [...wrongCodes(this.work()), ...waitingCodes(this.work())] : current
    ).filter(
      (item) => item.status !== 'MATCHED' && !typed.includes(item.transactionCode.toUpperCase()),
    );

    this.saving.set(true);
    this.errorText.set(null);
    this.save(added, removed)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (oldCodeKept) => this.submittedResult.emit({ mode: this.mode(), oldCodeKept }),
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.errorText.set(this.messageFor(error));
        },
      });
  }

  /** Emits whether a code that should be gone is still there. */
  private save(added: string[], removed: WorkDetailTransaction[]): Observable<boolean> {
    const id = this.work().id;
    const clear = (): Observable<unknown> =>
      concat(of(null), ...removed.map((code) => this.api.removeTransactionCode(id, code.id))).pipe(
        last(),
      );
    if (this.mode() === 'fix') {
      const add: Observable<unknown> =
        added.length > 0 ? this.api.addTransactionCodes(id, added) : of(null);
      return add.pipe(switchMap(() => this.reported(clear())));
    }
    const send = this.api.createSubmission(id, this.form(added));
    // Taking the last code off a submitted work reopens it, so with files only the codes go first.
    return this.codes().length === 0
      ? clear().pipe(
          switchMap(() => send),
          map(() => false),
        )
      : send.pipe(switchMap(() => this.reported(clear())));
  }

  private reported(removal: Observable<unknown>): Observable<boolean> {
    return removal.pipe(
      map(() => false),
      catchError(() => of(true)),
    );
  }

  private form(added: string[]): FormData {
    const form = new FormData();
    if (this.note().trim()) form.append('comment', this.note().trim());
    const metrics: SubmissionMetricInput[] = this.metrics().map((draft) => ({
      kpiDefinitionId: draft.criteria.kpiDefinitionId,
      value: Number(draft.value),
      ...(this.isRatio(draft) ? { denominator: Number(draft.denominator) } : {}),
    }));
    if (metrics.length > 0) form.append('metricItemsJson', JSON.stringify(metrics));
    for (const code of added) form.append('transactionCodes', code);
    if (this.needsCif() && added.length > 0) form.append('customerCif', this.cif().trim());
    for (const file of this.files()) form.append('files', file, file.name);
    return form;
  }

  private messageFor(error: HttpErrorResponse): string {
    const text = this.localization.workSubmit.errors;
    switch (apiErrorCode(error)) {
      case 'WORK_TRANSACTION_DUPLICATE':
        return text.duplicate;
      case 'WORK_TRANSACTION_LIMIT':
        return this.i18n.translate('workSubmit.errors.tooMany', { max: MAX_CODES });
      case 'CAMPAIGN_CUSTOMER_CIF_TAKEN':
        return text.cifTaken;
    }
    if (error.status === 403) return text.denied;
    if (error.status === 409) return text.stale;
    return error.status === 400 || error.status === 422 ? text.invalid : text.generic;
  }
}
