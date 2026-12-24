import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import { ActionIconComponent } from '../../../../shared/ui';
import { ForecastRow, Scope } from './plan-forecast';
import { ProgressFiguresComponent } from './progress-figures.component';
import { Share } from './progress-people';
import { ProgressSharesComponent } from './progress-shares.component';
import { ProgressText } from './progress-text';

/** The picked KPI of the branch at a glance: its numbers and what each department brings. */
@Component({
  selector: 'app-progress-quote',
  imports: [ActionIconComponent, ProgressFiguresComponent, ProgressSharesComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-quote.component.html',
  styleUrls: ['./progress-card.scss', './progress-quote.component.scss'],
})
export class ProgressQuoteComponent extends ProgressText {
  readonly row = input.required<ForecastRow>();
  readonly scope = input.required<Scope>();
  readonly shares = input.required<readonly Share[]>();
  readonly opened = output<void>();
  /** The id of the department to show. */
  readonly unitOpened = output<string>();
}
