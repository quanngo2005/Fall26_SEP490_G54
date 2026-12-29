import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { ForecastRow, monthResult, Scope } from './plan-forecast';
import { progressChart } from './progress-chart';
import { ProgressFiguresComponent } from './progress-figures.component';
import { ProgressText } from './progress-text';

/** One KPI of one unit month by month: target against actual, and the forecast from there on. */
@Component({
  selector: 'app-progress-detail',
  imports: [ProgressFiguresComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-detail.component.html',
  styleUrls: [
    './progress-card.scss',
    './progress-levels.scss',
    './progress-detail.component.scss',
    './progress-plot.scss',
  ],
})
export class ProgressDetailComponent extends ProgressText {
  readonly row = input.required<ForecastRow>();
  readonly scope = input.required<Scope>();

  protected readonly chart = computed(() => progressChart(this.row()));
  protected readonly months = computed(() => {
    const { kpi, forecast } = this.row();
    return forecast.months.map((m) => ({ ...m, ...monthResult(kpi, m) }));
  });
}
