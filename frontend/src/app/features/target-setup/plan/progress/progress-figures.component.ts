import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { percentText } from '../plan-number';
import { ForecastRow, isAdditive, isOver, Scope } from './plan-forecast';
import { ProgressText } from './progress-text';

/** One KPI in four numbers: where it ends, what is done, how fast it goes and how fast it has to go. */
@Component({
  selector: 'app-progress-figures',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-figures.component.html',
  styleUrls: ['./progress-levels.scss', './progress-figures.component.scss'],
  host: { '[class.compact]': 'compact()' },
})
export class ProgressFiguresComponent extends ProgressText {
  readonly row = input.required<ForecastRow>();
  readonly scope = input.required<Scope>();
  readonly compact = input(false);

  protected readonly adds = computed(() => isAdditive(this.row().kpi));
  /** The actual is the result itself then. */
  protected readonly over = computed(() => isOver(this.row().forecast));
  protected readonly change = computed(() =>
    this.trend(this.row().forecast.speedChange, this.row().kpi),
  );

  /** "62,2% chỉ tiêu năm" while the period runs. */
  protected readonly reached = computed(() => {
    const { kpi, forecast } = this.row();
    if (
      !this.adds() ||
      kpi.direction !== 'HIGHER_BETTER' ||
      !forecast.target ||
      forecast.actual === null ||
      this.over()
    ) {
      return null;
    }
    const label = this.scope() === 0 ? this.text.ofYear : this.text.ofQuarter;
    return label.replace('{percent}', this.percent((forecast.actual / forecast.target) * 100));
  });

  /** How the speed that is needed compares with the present one. */
  protected readonly times = computed(() => {
    const { speed, needed } = this.row().forecast;
    if (!speed || needed === null) {
      return null;
    }
    const times = Math.round((needed / speed) * 10) / 10;
    return times <= 1
      ? this.text.enough
      : this.text.times.replace('{n}', percentText(times).slice(0, -1));
  });
}
