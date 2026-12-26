import { Component, DestroyRef, inject, input, OnInit, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { EmployeeDepartmentOption } from '../../core/employee.models';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { ImportCoverage } from '../../core/import-history.models';
import { ImportHistoryService } from '../../core/import-history.service';
import { ServiceRatingImportService } from '../../core/service-rating-import.service';

/**
 * Optional confirmation sent with an import (P6Z-01, S2): the file completes the data of one unit up to a day. `null` means
 * nothing is confirmed; a half-filled form emits `undefined` so the page can block the upload.
 */
@Component({
  selector: 'app-import-coverage',
  imports: [FormsModule],
  templateUrl: './import-coverage.component.html',
  styles: `
    fieldset {
      display: flex;
      flex-wrap: wrap;
      gap: 8px 12px;
      min-width: 0;
      margin: 0 0 16px;
      padding: 12px;
      border: 1px solid #e2e8f0;
      border-radius: 8px;
      font-size: 14px;
    }
    label {
      display: grid;
      flex: 1 1 220px;
      gap: 4px;
      min-width: 0;
    }
    input,
    select {
      box-sizing: border-box;
      width: 100%;
      min-width: 0;
      height: 36px;
      font: inherit;
    }
    p {
      flex: 1 1 100%;
      margin: 0;
    }
  `,
})
export class ImportCoverageComponent extends LocalizedComponent implements OnInit {
  private readonly transactions = inject(ImportHistoryService);
  private readonly ratings = inject(ServiceRatingImportService);
  private readonly destroyRef = inject(DestroyRef);

  /** Which import permission the caller holds decides which list of units they may read. */
  readonly source = input.required<'TRANSACTION' | 'SERVICE_RATING'>();
  readonly initial = input<ImportCoverage | null>();
  readonly coverageChange = output<ImportCoverage | null | undefined>();

  protected readonly departments = signal<EmployeeDepartmentOption[]>([]);
  protected readonly failed = signal(false);
  protected readonly through = signal('');
  protected readonly departmentId = signal('');
  protected readonly incomplete = signal(false);

  /** The form is rebuilt when the page returns to step 1 after a rejected file: keep what the user already confirmed. */
  ngOnInit(): void {
    (this.source() === 'TRANSACTION' ? this.transactions : this.ratings)
      .departments()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (departments) => this.departments.set(departments),
        error: () => this.failed.set(true),
      });
    this.through.set(this.initial()?.dataCompleteThrough ?? '');
    this.departmentId.set(this.initial()?.coveredDepartmentId ?? '');
  }

  protected changed(): void {
    const dataCompleteThrough = this.through();
    const coveredDepartmentId = this.departmentId();
    this.incomplete.set(!dataCompleteThrough !== !coveredDepartmentId);
    this.coverageChange.emit(
      this.incomplete()
        ? undefined
        : dataCompleteThrough
          ? { dataCompleteThrough, coveredDepartmentId }
          : null,
    );
  }
}
