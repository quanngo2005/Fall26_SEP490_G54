import { Component, input, output } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { WorkDetailTransaction } from '../../core/work.models';
import { StatusBadgeComponent, StatusBadgeTone } from '../../shared/ui';
import { dateOnly } from '../work-board/work-board.utils';
import { isMistake } from './work-panel.utils';

/** The transaction codes of a work and what Core says about each one. */
@Component({
  selector: 'app-work-codes',
  imports: [StatusBadgeComponent],
  templateUrl: './work-codes.component.html',
  styleUrls: ['./work-panel.scss', './work-codes.component.scss'],
})
export class WorkCodesComponent extends LocalizedComponent {
  readonly codes = input.required<readonly WorkDetailTransaction[]>();
  /** The codes the reader may take off. */
  readonly removable = input<readonly WorkDetailTransaction[]>([]);
  readonly busy = input(false);
  readonly remove = output<WorkDetailTransaction>();

  protected badge(code: WorkDetailTransaction): { tone: StatusBadgeTone; label: string } {
    const names = this.localization.workPanel.codes.status;
    if (isMistake(code)) return { tone: 'neutral', label: names.MISTAKE };
    if (code.status === 'MATCHED') return { tone: 'success', label: names.MATCHED };
    if (code.status === 'NOT_MATCHED') return { tone: 'danger', label: names.NOT_MATCHED };
    return { tone: 'warning', label: code.reason ? names.CHECK : names.IN_REVIEW };
  }

  protected note(code: WorkDetailTransaction): string {
    const text = this.localization.workPanel.codes;
    if (code.status === 'MATCHED') {
      return [
        code.transactionDate ? this.i18n.formatDate(dateOnly(code.transactionDate)) : '',
        code.amount ? this.i18n.formatCurrency(code.amount) : '',
      ]
        .filter(Boolean)
        .join(' · ');
    }
    if (isMistake(code)) return text.mistake;
    if (code.reason === 'REVIEW_DISMISSED') return text.dismissed;
    if (code.reason === 'NO_IMPORT_TIMEOUT') return text.late;
    const reasons: Readonly<Record<string, string>> = this.localization.myWork.codeReason;
    return code.reason ? (reasons[code.reason] ?? reasons['OTHER']) : text.waiting;
  }
}
