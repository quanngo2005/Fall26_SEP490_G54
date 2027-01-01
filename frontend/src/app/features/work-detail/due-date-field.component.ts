import { Component, computed, ElementRef, input, model, viewChild } from '@angular/core';
import { LocalizedComponent } from '../../core/i18n/localized.component';
import { addDays, monthEnd, parseDay, showDay } from './due-date.utils';

/** A due date typed as DD/MM/YYYY, picked on the calendar or set with one of four quick choices. */
@Component({
  selector: 'app-due-date-field',
  templateUrl: './due-date-field.component.html',
  styleUrls: ['../../shared/ui/ui-controls.scss', './work-dialog.scss', './create-work.scss'],
})
export class DueDateFieldComponent extends LocalizedComponent {
  /** What the user typed; read it with `parseDay`. */
  readonly value = model.required<string>();
  /** Business day, `YYYY-MM-DD`: earlier days cannot be picked. */
  readonly today = input.required<string>();
  readonly disabled = input(false);
  readonly error = input<string | null>(null);

  private readonly calendar = viewChild.required<ElementRef<HTMLInputElement>>('calendar');

  protected readonly day = computed(() => parseDay(this.value()) ?? '');
  protected readonly quick = computed(() => {
    const today = this.today();
    const text = this.localization.workCreate.quick;
    return [
      { label: text.today, day: today },
      { label: text.threeDays, day: addDays(today, 3) },
      { label: text.week, day: addDays(today, 7) },
      { label: text.monthEnd, day: monthEnd(today) },
    ].map((choice) => ({ ...choice, short: showDay(choice.day).slice(0, 5) }));
  });

  protected type(event: Event): void {
    this.value.set((event.target as HTMLInputElement).value);
  }

  protected pick(day: string): void {
    if (day) this.value.set(showDay(day));
  }

  protected openCalendar(): void {
    this.calendar().nativeElement.showPicker();
  }

  protected calendarPicked(event: Event): void {
    this.pick((event.target as HTMLInputElement).value);
  }
}
