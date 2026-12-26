import { Component, computed, input, output, signal } from '@angular/core';
import {
  EmployeeImportError,
  EmployeeImportPreview,
  EmployeeImportRow,
} from '../../core/employee-import.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { AppDatePipe } from '../../shared/pipes';
import { ActionIconComponent } from '../../shared/ui';
import { PersonAvatarComponent } from '../target-setup/adjust/person-avatar.component';

/** Why a row fails: the server's own words in Vietnamese, a translation by code otherwise. */
export function employeeErrorText(i18n: I18nService, error: EmployeeImportError): string {
  if (i18n.currentLanguage() === 'vi') return error.message;
  const text = i18n.localization.dataImport;
  const messages: Record<string, string> = {
    REQUIRED_FIELD: text.employeeErrorRequired,
    DATA_IMPORT_INVALID_VALUE: text.employeeErrorInvalid,
    DATA_IMPORT_DUPLICATE: text.employeeErrorDuplicate,
    DATA_IMPORT_REFERENCE_NOT_FOUND: text.employeeErrorMissingReference,
  };
  return messages[error.code] ?? text.employeeErrorUnknown;
}

/** The rows of the other employees listed before "see all". */
export const SHOWN_EMPLOYEES = 5;

/**
 * What an employee file will do before it is written: the rows that fail, the employees who change departments with the
 * targets their manager has to hand over, and everyone else.
 */
@Component({
  selector: 'app-employee-preview',
  imports: [ActionIconComponent, AppDatePipe, PersonAvatarComponent],
  templateUrl: './employee-preview.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../target-setup/plan-buttons.scss',
    './employee-preview.component.scss',
  ],
})
export class EmployeePreviewComponent extends LocalizedComponent {
  readonly preview = input.required<EmployeeImportPreview>();
  readonly busy = input(false);
  /** Why writing was refused. */
  readonly failure = input<string | null>(null);
  readonly again = output<void>();
  readonly commit = output<void>();

  protected readonly all = signal(false);
  protected readonly failed = computed(() =>
    this.preview().rows.filter((r) => r.action === 'INVALID'),
  );
  protected readonly moving = computed(() => this.preview().rows.filter((r) => r.transfer));
  protected readonly others = computed(() =>
    this.preview().rows.filter((r) => r.action !== 'INVALID' && !r.transfer),
  );
  protected readonly shown = computed(() =>
    this.all() ? this.others() : this.others().slice(0, SHOWN_EMPLOYEES),
  );
  protected readonly counts = computed(() => {
    const { create, update, invalid } = this.preview().summary;
    const text = this.localization.dataImport;
    const moving = this.moving().length;
    return [
      { label: text.employeeCreated, count: create, tone: 'new', icon: 'person' },
      { label: text.employeeUpdated, count: update - moving, tone: 'update', icon: 'edit' },
      { label: text.employeeMove.title, count: moving, tone: 'move', icon: 'department' },
      { label: text.errors, count: invalid, tone: invalid ? 'error' : 'none', icon: 'alert' },
    ] as const;
  });

  protected cell(row: EmployeeImportRow, column: 'code' | 'name' | 'department') {
    const headers = {
      code: 'Mã NV*',
      name: 'Họ tên*',
      department: 'Tên phòng ban*',
    };
    return row.data[headers[column]] ?? '';
  }

  protected position(row: EmployeeImportRow): string {
    return this.named(this.localization.dataImport.employeePositions, row.data['Vị trí*']);
  }

  protected status(row: EmployeeImportRow): string {
    return this.named(this.localization.dataImport.employeeStatuses, row.data['Trạng thái*']);
  }

  private named(names: Record<string, string>, code: string | null | undefined): string {
    return names[code?.toUpperCase() ?? ''] ?? code ?? '';
  }

  protected reason(error: EmployeeImportError): string {
    return employeeErrorText(this.i18n, error);
  }
}
