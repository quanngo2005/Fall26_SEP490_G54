import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent, ActionIconName } from '../../../shared/ui';

export interface PeriodCard {
  readonly code: string;
  readonly title: string;
  readonly state: string;
  /** What happens to a change of this period: cannot, has to be approved, takes effect at once. */
  readonly effect: string;
  readonly tone: 'closed' | 'approval' | 'now' | 'ratio';
}

const ICONS: Readonly<Record<PeriodCard['tone'], ActionIconName>> = {
  closed: 'lock',
  approval: 'history',
  now: 'calendar',
  ratio: 'percent',
};

/** The periods a change can be for, each with who decides it. */
@Component({
  selector: 'app-change-periods',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  template: `
    <div role="radiogroup" [attr.aria-label]="localization.targetChange.periodAria">
  @for (c of cards(); track c.code) {
    <button
      type="button"
      role="radio"
      [class.on]="isPicked(c)"
      [attr.aria-checked]="isPicked(c)"
      [attr.data-tone]="c.tone"
      [disabled]="c.tone === 'closed'"
      (click)="pick.emit(c.code)"
    >
      <span class="icon"><app-action-icon [name]="icons[c.tone]" /></span>
      <span class="name"
        ><b>{{c.title}}</b
        ><small>{{c.state}}</small></span
      >
      <em>{{c.effect}}</em>
    </button>
  }
</div>
  `,
  styleUrl: './change-periods.component.scss',
})
export class ChangePeriodsComponent extends LocalizedComponent {
  readonly cards = input.required<readonly PeriodCard[]>();
  /** Code of the period; a quarter stands for the ratio KPIs. */
  readonly picked = input.required<string>();
  readonly pick = output<string>();

  protected readonly icons = ICONS;

  protected isPicked(card: PeriodCard): boolean {
    return card.tone === 'ratio' ? this.picked().startsWith('Q') : card.code === this.picked();
  }
}
