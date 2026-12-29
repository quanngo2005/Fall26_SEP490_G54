import { Component, computed, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { MyTargetFeedback } from '../../../core/my-targets.models';
import { MyTargetsService } from '../../../core/my-targets.service';
import { ActionIconComponent } from '../../../shared/ui';

/** Opens the feedback of the employees, with how many of the year are still to answer. */
@Component({
  selector: 'app-feedback-button',
  imports: [ActionIconComponent],
  template: `
    <button type="button" class="tb" (click)="open()">
  <app-action-icon name="chat" />
  {{localization.employeePlan.feedback.open}}
  @if (waiting()) {
    <span
      class="count"
      [attr.aria-label]="
        localization.employeePlan.feedback.unanswered.replace('{n}', '' + waiting())
      "
      >{{waiting()}}</span
    >
  }
</button>
  `,
  styleUrl: '../../target-setup/plan-buttons.scss',
  styles: `
    .count {
      color: #b45309;
      font-weight: 700;
    }
  `,
})
export class FeedbackButtonComponent extends LocalizedComponent {
  private readonly api = inject(MyTargetsService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  readonly department = input.required<string>();
  readonly year = input.required<number>();

  private readonly feedback = signal<readonly MyTargetFeedback[]>([]);
  protected readonly waiting = computed(
    () => this.feedback().filter((f) => f.year === this.year() && f.reply === null).length,
  );

  constructor() {
    super();
    effect(() => {
      this.api
        .received(this.department())
        .pipe(takeUntilDestroyed(this.destroyRef))
        // without the count the button still opens the page
        .subscribe({ next: (list) => this.feedback.set(list), error: () => undefined });
    });
  }

  protected open(): void {
    void this.router.navigate(['/target-allocation', this.year(), 'feedback']);
  }
}
