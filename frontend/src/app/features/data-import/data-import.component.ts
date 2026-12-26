import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, Observable, of, switchMap } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { EvaluationPeriodOption } from '../../core/evaluation.models';
import {
  EmployeeImportError,
  EmployeeImportPreview,
  EmployeeImportResult,
  EmployeeImportService,
} from '../../core/employee-import.service';
import { EvaluationService } from '../../core/evaluation.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { normalizePermission } from '../../core/organization.guard';
import {
  ImportBatchResult,
  ImportBatchSummary,
  ImportCoverage,
  ImportFileType,
  ImportUploadEvent,
} from '../../core/import-history.models';
import { ImportHistoryService } from '../../core/import-history.service';
import { currentPeriod } from '../../core/period-options';
import { ReconciliationService } from '../../core/reconciliation.service';
import { ServiceRatingImportService } from '../../core/service-rating-import.service';
import { canManageServiceRatingImport } from '../../core/transaction-import.guard';
import { HeaderComponent, LayoutIconComponent, SidebarComponent } from '../../shared/layout';
import { AppDatePipe, AppNumberPipe } from '../../shared/pipes';
import { fill } from '../home/qa-dashboard/qa-dashboard-display';
import { ImportBatchDrawerComponent } from '../import-history/import-batch-drawer.component';
import { ImportCoverageComponent } from './import-coverage.component';
import { saveFile } from '../performance-dashboard/performance-page';

export type DataImportStep = 'CHOOSE' | 'UPLOAD' | 'PREVIEW' | 'RESULT';
type DataImportType = ImportFileType | 'EMPLOYEE';

/** Reason of a code that still waits for its Core Banking row: the import is what clears it. */
export const WAITING_FOR_FILE_REASON = 'NO_IMPORTED_TRANSACTION';

/** Only the first rejected rows are listed on the result step; the full list stays in the import history. */
export const SHOWN_ERROR_ROWS = 20;

const TEMPLATE_FILE_NAMES: Record<DataImportType, string> = {
  TRANSACTION: 'transaction-import-template.xlsx',
  SERVICE_RATING: 'service-rating-import-template.xlsx',
  EMPLOYEE: 'employee-organization-template.xlsx',
};

/**
 * SCR-ADM-06 · Data import (UC29, UC31, UC32, UC33). Uploads one Core Banking transaction file or, with
 * `service_rating_import:manage`, one customer service rating file. For transactions the server saves the valid rows and
 * reconciles the pending work transaction codes in the same request, so step 3 shows both results and links to the
 * reconciliation list (SCR-REV-03) already filtered; ratings are only saved. There is no server-side preview: rows that fail are
 * skipped and reported, and re-importing the same file is safe because duplicates are skipped.
 */
@Component({
  selector: 'app-data-import',
  imports: [
    RouterLink,
    AppDatePipe,
    AppNumberPipe,
    HeaderComponent,
    SidebarComponent,
    LayoutIconComponent,
    ImportBatchDrawerComponent,
    ImportCoverageComponent,
  ],
  templateUrl: './data-import.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../../shared/ui/workspace-page.scss',
    './data-import.component.scss',
  ],
})
export class DataImportComponent extends LocalizedComponent {
  private readonly imports = inject(ImportHistoryService);
  private readonly ratings = inject(ServiceRatingImportService);
  private readonly employees = inject(EmployeeImportService);
  private readonly reconciliations = inject(ReconciliationService);
  private readonly evaluations = inject(EvaluationService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly dateTime = 'DD/MM/YYYY HH:mm';
  protected readonly waitingReason = WAITING_FOR_FILE_REASON;

  protected readonly canImportRatings = canManageServiceRatingImport(
    inject(AuthService).currentUser()?.permissions,
  );
  protected readonly canImportEmployees = (
    inject(AuthService).currentUser()?.permissions ?? []
  ).some((permission) => ['DATA_IMPORT', 'FULL_ACCESS'].includes(normalizePermission(permission)));
  protected readonly fileType = signal<DataImportType>('TRANSACTION');
  protected readonly step = signal<DataImportStep>('CHOOSE');
  protected readonly file = signal<File | null>(null);
  /** `undefined` while the confirmation is only half filled, which blocks the upload. */
  protected readonly coverage = signal<ImportCoverage | null | undefined>(null);
  protected readonly fileError = signal<string | null>(null);
  protected readonly dragging = signal(false);
  protected readonly progress = signal(0);
  protected readonly uploadError = signal<string | null>(null);
  protected readonly uploadErrorDetail = signal<string | null>(null);
  protected readonly result = signal<ImportBatchResult | null>(null);
  protected readonly employeePreview = signal<EmployeeImportPreview | null>(null);
  protected readonly employeeResult = signal<EmployeeImportResult | null>(null);
  protected readonly employeeBusy = signal(false);
  private previewFile: File | null = null;
  private employeeRequest = 0;
  protected readonly templateBusy = signal(false);
  protected readonly templateFailed = signal(false);
  /** Batch whose error drawer (SCR-ADM-07-D1) is open over the result step. */
  protected readonly errorBatchId = signal<string | null>(null);

  /** Context only: the current period and how many of its codes still wait for a file. `null` when unavailable. */
  protected readonly period = signal<EvaluationPeriodOption | null>(null);
  protected readonly waitingCount = signal<number | null>(null);
  protected readonly lastImport = signal<ImportBatchSummary | null>(null);

  protected readonly waitingText = computed(() => {
    const count = this.waitingCount();
    if (count == null) return '';
    const text = this.localization.dataImport;
    const period = this.period();
    return period
      ? fill(text.waitingInPeriod, { period: period.name, count })
      : fill(text.waitingAll, { count });
  });

  protected readonly resultBar = computed(() => {
    const data = this.result();
    if (!data || data.totalRows <= 0) return null;
    const share = (value: number) => (100 * value) / data.totalRows;
    return {
      imported: share(data.importedRows),
      duplicate: share(data.duplicateRows),
      error: share(data.errorRows),
    };
  });

  protected readonly shownErrors = computed(
    () => this.result()?.errors?.slice(0, SHOWN_ERROR_ROWS) ?? [],
  );

  constructor() {
    super();
    this.loadContext();
  }

  protected onFileChosen(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.choose(input.files?.[0] ?? null);
    input.value = '';
  }

  protected onDragOver(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(true);
  }

  protected onDrop(event: DragEvent): void {
    event.preventDefault();
    this.dragging.set(false);
    this.choose(event.dataTransfer?.files?.[0] ?? null);
  }

  protected selectType(type: DataImportType): void {
    if (type === this.fileType()) return;
    this.clearEmployee();
    this.fileType.set(type);
    this.coverage.set(null);
    this.templateFailed.set(false);
    this.uploadError.set(null);
    this.uploadErrorDetail.set(null);
  }

  protected removeFile(): void {
    this.clearEmployee();
    this.file.set(null);
    this.fileError.set(null);
  }

  protected downloadTemplate(): void {
    this.templateBusy.set(true);
    this.templateFailed.set(false);
    const type = this.fileType();
    const template =
      type === 'EMPLOYEE'
        ? this.employees.template()
        : type === 'TRANSACTION'
          ? this.imports.downloadTemplate()
          : this.ratings.downloadTemplate();
    template.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (blob) => {
        saveFile(blob, TEMPLATE_FILE_NAMES[type]);
        this.templateBusy.set(false);
      },
      error: () => {
        this.templateBusy.set(false);
        this.templateFailed.set(true);
      },
    });
  }

  protected upload(): void {
    const file = this.file();
    if (!file || this.step() === 'UPLOAD') return;
    if (this.fileType() === 'EMPLOYEE') {
      this.previewEmployee(file);
      return;
    }
    const coverage = this.coverage();
    if (coverage === undefined) return;
    this.step.set('UPLOAD');
    this.progress.set(0);
    this.uploadError.set(null);
    this.uploadErrorDetail.set(null);
    const isTransaction = this.fileType() === 'TRANSACTION';
    const upload: Observable<ImportUploadEvent> = isTransaction
      ? this.imports.upload(file, coverage)
      : this.ratings.upload(file, coverage);
    upload.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (event) => {
        if (event.kind === 'progress') {
          this.progress.set(event.percent);
          return;
        }
        this.result.set(event.result);
        this.step.set('RESULT');
        if (isTransaction) this.loadContext();
      },
      error: (error: unknown) => {
        this.step.set('CHOOSE');
        this.showUploadError(error);
      },
    });
  }

  /** Back to step 1 for another file. */
  protected restart(): void {
    this.clearEmployee();
    this.file.set(null);
    this.fileError.set(null);
    this.result.set(null);
    this.errorBatchId.set(null);
    this.uploadError.set(null);
    this.uploadErrorDetail.set(null);
    this.coverage.set(null);
    this.step.set('CHOOSE');
  }

  private choose(file: File | null): void {
    this.clearEmployee();
    this.uploadError.set(null);
    this.uploadErrorDetail.set(null);
    if (!file) return;
    const text = this.localization.dataImport;
    if (!file.name.toLowerCase().endsWith('.xlsx')) {
      this.file.set(null);
      this.fileError.set(text.fileNotXlsx);
      return;
    }
    if (file.size === 0) {
      this.file.set(null);
      this.fileError.set(text.fileEmpty);
      return;
    }
    this.fileError.set(null);
    this.file.set(file);
  }

  protected previewEmployee(file: File): void {
    const request = ++this.employeeRequest;
    this.employeeBusy.set(true);
    this.uploadError.set(null);
    this.employees
      .preview(file)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (preview) => {
          if (request !== this.employeeRequest) return;
          this.employeeBusy.set(false);
          this.previewFile = file;
          this.employeePreview.set(preview);
          this.step.set('PREVIEW');
        },
        error: (error: unknown) => {
          if (request !== this.employeeRequest) return;
          this.employeeBusy.set(false);
          this.showUploadError(error);
        },
      });
  }

  protected commitEmployee(): void {
    const file = this.file();
    if (
      !file ||
      file !== this.previewFile ||
      !this.employeePreview()?.summary.valid ||
      this.employeeBusy()
    )
      return;
    const request = ++this.employeeRequest;
    this.employeeBusy.set(true);
    this.uploadError.set(null);
    this.employees
      .commit(file)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          if (request !== this.employeeRequest) return;
          this.employeeBusy.set(false);
          this.employeeResult.set(result);
          this.step.set('RESULT');
        },
        error: (error: unknown) => {
          if (request !== this.employeeRequest) return;
          this.employeeBusy.set(false);
          this.showUploadError(error);
        },
      });
  }

  private clearEmployee(): void {
    ++this.employeeRequest;
    this.employeeBusy.set(false);
    this.previewFile = null;
    this.employeePreview.set(null);
    this.employeeResult.set(null);
  }

  protected employeeError(error: EmployeeImportError): string {
    if (this.i18n.currentLanguage() === 'vi') return error.message;
    const text = this.localization.dataImport;
    const messages: Record<string, string> = {
      REQUIRED_FIELD: text.employeeErrorRequired,
      DATA_IMPORT_INVALID_VALUE: text.employeeErrorInvalid,
      DATA_IMPORT_DUPLICATE: text.employeeErrorDuplicate,
      DATA_IMPORT_REFERENCE_NOT_FOUND: text.employeeErrorMissingReference,
    };
    return messages[error.code] ?? text.employeeErrorUnknown;
  }

  private showUploadError(error: unknown): void {
    const text = this.localization.dataImport;
    if (!(error instanceof HttpErrorResponse)) {
      this.uploadError.set(text.uploadFailed);
      return;
    }
    const messages: Record<number, string> = {
      400: text.uploadRejected,
      403:
        this.fileType() === 'EMPLOYEE'
          ? text.employeeForbidden
          : this.fileType() === 'TRANSACTION'
            ? text.uploadForbidden
            : text.uploadRatingsForbidden,
      413: text.uploadTooLarge,
      422: this.fileType() === 'EMPLOYEE' ? text.employeeNoValidRows : text.uploadFailed,
    };
    this.uploadError.set(messages[error.status] ?? text.uploadFailed);
    // The server explains a rejected file (which header is missing, empty sheet...) in its own message.
    const detail =
      error.status === 400 &&
      (this.fileType() !== 'EMPLOYEE' || this.i18n.currentLanguage() === 'vi')
        ? (error.error as { message?: unknown } | null)?.message
        : null;
    this.uploadErrorDetail.set(typeof detail === 'string' && detail.trim() ? detail : null);
  }

  /** Period, waiting codes and the last import are supplementary: each one hides itself when its call fails. */
  private loadContext(): void {
    this.evaluations
      .periods()
      .pipe(
        catchError(() => of([] as EvaluationPeriodOption[])),
        switchMap((periods) => {
          const period = currentPeriod(periods);
          this.period.set(period);
          return this.reconciliations
            .list({
              status: 'IN_REVIEW',
              reason: WAITING_FOR_FILE_REASON,
              periodId: period?.id,
              pageSize: 1,
            })
            .pipe(catchError(() => of(null)));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((list) => this.waitingCount.set(list ? list.totalCount : null));

    this.imports
      .list(1, 1)
      .pipe(
        catchError(() => of(null)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((page) => this.lastImport.set(page?.items[0] ?? null));
  }
}
