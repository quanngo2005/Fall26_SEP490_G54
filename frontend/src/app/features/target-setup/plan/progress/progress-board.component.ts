import { ChangeDetectionStrategy, Component, computed, input, model } from '@angular/core';
import { ActionIconComponent } from '../../../../shared/ui';
import { ForecastRow, isAdditive, isOver } from './plan-forecast';
import { ProgressText } from './progress-text';

/** The primary targets of the branch or a department, one KPI per line, the worst forecast first. */
@Component({
  selector: 'app-progress-board',
  imports: [ActionIconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-board.component.html',
  styleUrls: ['./progress-table.scss', './progress-levels.scss', './progress-board.component.scss'],
})
export class ProgressBoardComponent extends ProgressText {
  readonly rows = input.required<readonly ForecastRow[]>();
  /** Beside the detail of a KPI: only the numbers that tell the KPIs apart. */
  readonly compact = input(false);
  readonly selected = model<string | null>(null);

  protected readonly over = computed(() => isOver(this.rows()[0]?.forecast));
  protected readonly paced = computed(() => !this.compact() && !this.over());

  protected readonly lines = computed(() =>
    this.rows().map((row) => ({
      ...row,
      adds: isAdditive(row.kpi),
      trend: this.trend(row.forecast.speedChange, row.kpi),
    })),
  );
}
