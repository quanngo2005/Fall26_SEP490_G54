import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { ReturnCategory, VerificationDecisionPayload } from '../../core/verification.models';
import { parseDay } from '../work-detail/due-date.utils';
import { dateOnly } from '../work-board/work-board.utils';

/** The server refuses a shorter reason. */
const MIN_FEEDBACK = 10;
const MAX_FEEDBACK = 500;

/** Why a submission goes back, until when, and what is missing. */
@Component({
  selector: 'app-return-form',
  imports: [FormsModule],
  templateUrl: './return-form.component.html',
  styleUrls: [
    '../../shared/ui/ui-controls.scss',
    '../work-detail/work-dialog.scss',
    './return-form.component.scss',
  ],
})
export class ReturnFormComponent extends LocalizedComponent {
  readonly dueDate = input.required<string | null>();
  /** Business day, `YYYY-MM-DD`. */
  readonly today = input.required<string>();
  readonly saving = input(false);
  readonly cancelled = output<void>();
  readonly returned = output<VerificationDecisionPayload>();

  protected readonly max = MAX_FEEDBACK;
  protected readonly category = signal<ReturnCategory | null>(null);
  protected readonly until = signal('');
  protected readonly feedback = signal('');
  protected readonly tried = signal(false);

  protected readonly categories = computed(() => {
    const text = this.localization.review.return;
    const due = this.dueDate();
    return [
      {
        value: 'EMPLOYEE_ERROR' as const,
        label: text.employeeError,
        hint: due
          ? this.i18n.translate('review.return.employeeErrorDue', {
              date: this.i18n.formatDate(dateOnly(due)),
            })
          : text.employeeErrorHint,
      },
      {
        value: 'CUSTOMER_REQUEST' as const,
        label: text.customerRequest,
        hint: text.customerRequestHint,
      },
    ];
  });

  protected readonly errors = computed(() => {
    const text = this.localization.review.return.errors;
    const day = parseDay(this.until());
    const length = this.feedback().trim().length;
    return {
      category: this.category() ? '' : text.category,
      until: !this.until().trim()
        ? text.until
        : !day
          ? text.untilFormat
          : day < this.today()
            ? text.untilPast
            : '',
      feedback:
        length === 0
          ? text.feedback
          : length < MIN_FEEDBACK
            ? this.i18n.translate('review.return.errors.feedbackShort', { min: MIN_FEEDBACK })
            : '',
    };
  });

  protected submit(): void {
    this.tried.set(true);
    if (this.saving() || Object.values(this.errors()).some(Boolean)) return;
    this.returned.emit({
      decision: 'REVISION_REQUIRED',
      feedback: this.feedback().trim(),
      // The last second of that day in Vietnam, whatever the clock of this device says.
      resubmitDeadline: `${parseDay(this.until())}T23:59:59+07:00`,
      reasonCategory: this.category(),
    });
  }
}
