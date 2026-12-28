import { formatDate } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
  model,
  output,
  signal,
} from '@angular/core';
import { BusinessDateService } from '../../../core/business-date.service';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { VersionDocument } from '../../../core/target-plan.models';
import { ActionIconComponent } from '../../../shared/ui';
import { openBlob } from '../../appeals/appeal-display';

const KILOBYTE = 1024;

/** A PDF or an image opens in a new tab; a browser cannot show an Office file, so that one is downloaded. */
export function openDocument(file: Blob, name: string): void {
  if (/^(application\/pdf|image\/)/.test(file.type)) {
    openBlob(file);
    return;
  }
  const url = URL.createObjectURL(file);
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
  URL.revokeObjectURL(url);
}

/** The issued document behind a version: its number, date and file to fill in, or to read once the version is sent. */
@Component({
  selector: 'app-version-document',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  templateUrl: './version-document.component.html',
  styleUrls: ['./version-document.component.scss', '../plan-buttons.scss'],
})
export class VersionDocumentComponent extends LocalizedComponent {
  /** What the server has: the file of a draft, everything of a version that was sent. */
  readonly document = input.required<VersionDocument | null>();
  readonly editable = input(false);
  readonly busy = input(false);
  readonly number = model('');
  /** `yyyy-MM-dd`. */
  readonly date = model('');
  readonly fileChosen = output<File>();
  readonly fileRemoved = output<void>();
  readonly fileOpened = output<void>();

  protected readonly accepted = '.pdf,.doc,.docx,.xls,.xlsx,.png,.jpg,.jpeg';
  protected readonly today = formatDate(inject(BusinessDateService).today(), 'yyyy-MM-dd', 'en');
  protected readonly over = signal(false);

  protected get text() {
    return this.localization.targetPlan.version.document;
  }

  protected pick(field: HTMLInputElement): void {
    this.take(field.files);
    // the same file can be picked again after it was removed
    field.value = '';
  }

  protected drop(event: DragEvent): void {
    event.preventDefault();
    this.over.set(false);
    this.take(event.dataTransfer?.files ?? null);
  }

  protected drag(event: DragEvent, over: boolean): void {
    event.preventDefault();
    this.over.set(over);
  }

  protected dateText(date: string): string {
    return formatDate(date, 'dd/MM/yyyy', 'en');
  }

  /** "248 KB", "1,2 MB". */
  protected size(bytes: number): string {
    const kilobytes = Math.max(1, Math.round(bytes / KILOBYTE));
    return kilobytes < KILOBYTE
      ? `${kilobytes} KB`
      : `${this.i18n.formatNumber(kilobytes / KILOBYTE, 1)} MB`;
  }

  private take(files: FileList | null): void {
    const file = files?.[0];
    if (file && !this.busy()) {
      this.fileChosen.emit(file);
    }
  }
}
