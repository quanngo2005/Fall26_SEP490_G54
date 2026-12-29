import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { ApiResponse } from '../../../core/api-response.model';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { TargetImportPreview } from '../../../core/target-assignment.models';
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import { TargetPlanService } from '../../../core/target-plan.service';

const MAX_FILE_BYTES = 10 * 1024 * 1024;
const MAX_CODES = 4;

/** A file the server has checked, ready to be written. */
export interface CheckedPlanFile {
  file: File;
  valid: number;
  invalid: number;
  /** Take the KPIs the file gives no number for out of the plan. */
  removeOthers: boolean;
}

/**
 * The head-office Excel file of a year: pick it, have the server check it at once, and see how many KPIs it gives and
 * which rows to fix. Nothing is written here; `checked` hands the file to the dialog around it (null: no usable file).
 */
@Component({
  selector: 'app-plan-file',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './plan-file.component.html',
  styleUrl: './plan-file.component.scss',
})
export class PlanFileComponent extends LocalizedComponent {
  readonly branchId = input.required<string>();
  readonly year = input.required<number>();
  /** The dialog cannot go on without a file. */
  readonly needed = input(false);
  readonly checked = output<CheckedPlanFile | null>();
  /** A file is picked that cannot be used: still being checked, or refused. */
  readonly blocked = output<boolean>();

  private readonly targetApi = inject(TargetAssignmentService);
  private readonly planApi = inject(TargetPlanService);

  protected readonly file = signal<File | null>(null);
  protected readonly checking = signal(false);
  protected readonly preview = signal<TargetImportPreview | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly invalidRows = computed(() =>
    (this.preview()?.rows ?? []).filter((r) => r.action === 'INVALID'),
  );
  /** The KPIs of the plan missing from the file, by code; the rest of a long list as a count. */
  protected readonly othersCodes = computed(() => {
    const codes = (this.preview()?.kpisNotInFile ?? []).map((k) => k.kpiCode);
    const more = codes.length - MAX_CODES;
    return codes.slice(0, MAX_CODES).join(', ') + (more > 0 ? `, +${more}` : '');
  });
  /** The KPIs of the plan the file gives no number for leave the plan. */
  protected readonly removeOthers = signal(false);
  /** Only the answer to the latest check counts (another file or year may have been picked meanwhile). */
  private run = 0;

  constructor() {
    super();
    // the same file is checked again for another year
    effect(() => {
      this.year();
      untracked(() => this.check());
    });
  }

  protected pick(field: HTMLInputElement): void {
    const file = field.files?.[0] ?? null;
    field.value = '';
    if (!file) {
      return;
    }
    const text = this.localization.targetPlan.file;
    const problem = !file.name.toLowerCase().endsWith('.xlsx')
      ? text.notXlsx
      : file.size > MAX_FILE_BYTES
        ? text.tooLarge
        : null;
    this.file.set(problem ? null : file);
    this.check();
    if (problem) {
      this.error.set(problem);
    }
  }

  protected clear(): void {
    this.file.set(null);
    this.check();
  }

  private check(): void {
    const run = ++this.run;
    const file = this.file();
    this.preview.set(null);
    this.error.set(null);
    this.checked.emit(null);
    this.blocked.emit(file !== null);
    this.checking.set(file !== null);
    if (!file) {
      return;
    }
    this.targetApi.importPreview(this.branchId(), this.year(), file).subscribe({
      next: (preview) => {
        if (run !== this.run) {
          return;
        }
        this.checking.set(false);
        this.preview.set(preview);
        // a refused row may be a mistyped code of one of them
        this.setRemoveOthers(
          !preview.summary.invalid && !preview.kpisNotInFile.some((k) => k.hasTypedNumbers),
        );
      },
      error: (error: HttpErrorResponse) => {
        if (run === this.run) {
          this.checking.set(false);
          this.error.set(this.message(error));
        }
      },
    });
  }

  protected setRemoveOthers(remove: boolean): void {
    this.removeOthers.set(remove);
    const file = this.file();
    const { valid, invalid } = this.preview()!.summary;
    this.checked.emit(file && valid ? { file, valid, invalid, removeOthers: remove } : null);
    this.blocked.emit(!valid);
  }

  protected downloadTemplate(): void {
    const year = this.year();
    this.planApi.downloadTemplate(this.branchId(), year).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = `Mau-nhap-chi-tieu-${year}.xlsx`;
        link.click();
        URL.revokeObjectURL(url);
      },
      error: () => this.error.set(this.localization.targetPlan.templateFailed),
    });
  }

  protected size(file: File): string {
    return `${Math.max(1, Math.round(file.size / 1024))} KB`;
  }

  private message(error: HttpErrorResponse): string {
    const body = error.error as ApiResponse<unknown> | null;
    return (
      this.errorText(body?.errorCode ?? '', body?.message ?? '') ||
      this.localization.targetPlan.file.checkFailed
    );
  }

  /** The server names the value and column in Vietnamese; another language gets the text of the error code. */
  protected errorText(code: string, message: string): string {
    const errors: Record<string, string> = this.localization.targetPlan.file.errors;
    return this.i18n.currentLanguage() === 'vi' ? message : (errors[code] ?? message);
  }
}
