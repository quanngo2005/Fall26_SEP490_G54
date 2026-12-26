import { Component, input, model } from '@angular/core';
import { ActionIconComponent, ActionIconName } from '../../../shared/ui';

export interface ReasonOption {
  readonly id: string;
  readonly label: string;
  readonly icon: ActionIconName;
  readonly disabled?: boolean;
  /** Why it cannot be picked. */
  readonly hint?: string | null;
}

/** Why targets change: one reason out of a few, what else the page asks (projected), and what it is about in words. */
@Component({
  selector: 'app-reason-bar',
  imports: [ActionIconComponent],
  template: `
    <div class="reasons" role="radiogroup" [attr.aria-label]="label()">
  @for (r of reasons(); track r.id) {
    <button
      type="button"
      role="radio"
      class="tb"
      [class.on]="picked() === r.id"
      [attr.aria-checked]="picked() === r.id"
      [disabled]="r.disabled"
      [attr.title]="r.hint"
      (click)="picked.set(r.id)"
    >
      <app-action-icon [name]="r.icon" />
      {{r.label}}
    </button>
  }
</div>
<ng-content />
<label class="note">
  <app-action-icon name="edit" />
  <input
    type="text"
    maxlength="500"
    [placeholder]="notePlaceholder()"
    [attr.aria-label]="noteLabel()"
    [value]="note()"
    (input)="note.set($any($event.target).value)"
  />
</label>
  `,
  styleUrls: ['./reason-bar.component.scss', '../plan-buttons.scss'],
  host: { '[class.stacked]': 'stacked()' },
})
export class ReasonBarComponent {
  readonly label = input.required<string>();
  readonly reasons = input.required<readonly ReasonOption[]>();
  readonly noteLabel = input.required<string>();
  readonly notePlaceholder = input.required<string>();
  readonly picked = model.required<string>();
  readonly note = model.required<string>();
  /** The note under the reasons, without a frame of its own: the bar stands in a card. */
  readonly stacked = input(false);
}
