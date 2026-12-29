import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { PlanKpi } from '../../../../core/target-plan.models';
import { ActionIconComponent } from '../../../../shared/ui';
import { ringPaths } from '../../list/completion-chart';
import { isSplit } from '../plan-engine';
import { isOver } from './plan-forecast';
import { Share } from './progress-people';
import { ProgressText } from './progress-text';

/** Shades of the ring; every part after them takes the lightest. */
const SHADES = 5;

/**
 * Who brings how much to a KPI, and how fast: the departments of the branch or the employees of a department. Numbers
 * that are not shared out (averages, ratios) are compared without a part of the whole.
 */
@Component({
  selector: 'app-progress-shares',
  imports: [ActionIconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-shares.component.html',
  styleUrls: ['./progress-shares.component.scss', './progress-levels.scss'],
})
export class ProgressSharesComponent extends ProgressText {
  readonly kpi = input.required<PlanKpi>();
  readonly shares = input.required<readonly Share[]>();
  readonly people = input(false);
  readonly compact = input(false);
  readonly openable = input(false);
  readonly opened = output<string>();

  protected readonly adds = computed(() => isSplit(this.kpi()));
  protected readonly over = computed(() => isOver(this.shares()[0]?.forecast));
  protected readonly who = computed(() =>
    this.people() ? this.text.employee : this.text.department,
  );
  protected readonly title = computed(() =>
    this.people()
      ? this.text.shareByEmployee
      : this.adds()
        ? this.text.shareByDepartment
        : this.text.departments,
  );
  protected readonly actual = computed(() =>
    this.shares().reduce((sum, s) => sum + (s.forecast.actual ?? 0), 0),
  );
  protected readonly ring = computed(() =>
    this.compact() || !this.adds() || this.actual() <= 0
      ? null
      : ringPaths(this.shares().map((s) => s.forecast.actual ?? 0)),
  );
  protected readonly lines = computed(() =>
    this.shares().map((s) => ({ ...s, trend: this.trend(s.forecast.speedChange, this.kpi()) })),
  );

  protected part(index: number): number {
    return Math.min(index + 1, SHADES);
  }
}
