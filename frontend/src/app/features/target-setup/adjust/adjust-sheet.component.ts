import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { ActionIconComponent, ActionIconName } from '../../../shared/ui';

/** `ahead` is the light bar of a forecast, `mark` the line of the target in effect; else a colour. */
export interface LegendItem {
  readonly label: string;
  readonly mark: string;
}

/** The card around a table: its name, a note, whatever belongs next to them (`[tools]`) and the legend. */
@Component({
  selector: 'app-adjust-sheet',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  template: `
    <header>
  @if (icon(); as name) {
    <app-action-icon [name]="name" />
  }
  <h2>{{heading()}}</h2>
  @if (note()) {
    <span>{{note()}}</span>
  }
  <ng-content select="[tools]" />
  @if (legend().length) {
    <ul>
      @for (item of legend(); track item.label) {
        <li>
          <i
            [class]="item.mark"
            [style.background]="item.mark.startsWith('#') ? item.mark : null"
          ></i
          >{{item.label}}
        </li>
      }
    </ul>
  }
</header>
<ng-content />
  `,
  styleUrl: './adjust-sheet.component.scss',
})
export class AdjustSheetComponent {
  readonly icon = input<ActionIconName | null>(null);
  readonly heading = input.required<string>();
  readonly note = input('');
  readonly legend = input<readonly LegendItem[]>([]);
}
