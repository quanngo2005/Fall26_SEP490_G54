import { ChangeDetectionStrategy, Component, computed, input, model } from '@angular/core';
import { ForecastRow, isOver, Level } from './plan-forecast';
import { heightOf, impactBars, impactScale } from './impact-bars';
import { ProgressText } from './progress-text';

const UP = 12;
const STEPS = [10, 5, -5, -10, -20, -30] as const;
export const LEVELS: readonly Level[] = ['high', 'met', 'short', 'far'];

/** The % achieved of every KPI of the unit as one column, up or down from the line of 100% (the target). */
@Component({
  selector: 'app-progress-impact',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-impact.component.html',
  styleUrls: ['./progress-card.scss', './progress-impact.component.scss'],
})
export class ProgressImpactComponent extends ProgressText {
  readonly rows = input.required<readonly ForecastRow[]>();
  readonly selected = model<string | null>(null);

  protected readonly levels = LEVELS;
  private readonly scale = computed(() => impactScale(this.rows(), UP));
  protected readonly bars = computed(() => impactBars(this.rows(), this.scale()));
  protected readonly zero = computed(() => heightOf(this.scale().up, this.scale()));
  protected readonly grid = computed(() =>
    STEPS.filter((v) => -v < this.scale().down).map((v) => ({
      label: `${100 + v}%`,
      top: heightOf(this.scale().up - v, this.scale()),
    })),
  );

  protected readonly title = computed(() =>
    isOver(this.rows()[0]?.forecast) ? this.text.kpiResult : this.text.kpiForecast,
  );

  /** "227" over a cut column, "95,4" under a short one; the axis carries the % sign. */
  protected label(percent: number | null): string {
    return this.percent(percent !== null && percent >= 110 ? Math.floor(percent) : percent).replace(
      '%',
      '',
    );
  }
}
