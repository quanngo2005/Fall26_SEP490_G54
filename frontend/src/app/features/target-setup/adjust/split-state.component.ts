import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent } from '../../../shared/ui';

/** How far a number is given out: `done` once it adds up, else `note` says what is missing. */
export interface SplitState {
  readonly done: boolean;
  readonly note: string;
  /** More was given than there is. */
  readonly over?: boolean;
}

/**
 * The cell of the "Đã chia" column in every target table: the number, then a tick or a box of one width, so both stand
 * under each other whatever the row. Without a state it is the heading of that column.
 */
@Component({
  selector: 'app-split-state',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  template: `
    @let s = state();
<span class="given" [class.done]="s?.done">{{text()}}</span>
<span class="state">
  @if (s?.done) {
    <app-action-icon
      name="done"
      role="img"
      [attr.aria-label]="localization.targetPlan.split.complete"
    />
  } @else if (s?.note) {
    <em [class.over]="s?.over">{{s?.note}}</em>
  }
</span>
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      gap: 10px;
      min-width: 0;
      white-space: nowrap;
    }
    .given {
      flex: 1;
      min-width: 0;
      text-align: right;
      font-variant-numeric: tabular-nums;
    }
    .done {
      color: #047857;
      font-weight: 600;
    }
    .state {
      display: flex;
      flex: 0 0 55%;
      min-width: 0;
      --action-size: 16px;
    }
    em {
      box-sizing: border-box;
      width: 100%;
      overflow: hidden;
      padding: 0 4px;
      border-radius: 5px;
      background: #fdeee2;
      color: #b45309;
      font-size: 11.5px;
      font-style: normal;
      font-weight: 700;
      line-height: 20px;
      text-align: center;
      text-overflow: ellipsis;
      &.over {
        background: #cf3341;
        color: #fff;
      }
    }
  `,
})
export class SplitStateComponent extends LocalizedComponent {
  readonly text = input.required<string>();
  readonly state = input<SplitState | null>(null);
}
