import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { ActionIconComponent } from '../../../../shared/ui';
import { SecondaryLine } from './progress-people';
import { ProgressText } from './progress-text';

/** A department, and a KPI in it when one was picked. */
export interface OpenedUnit {
  readonly departmentId: string;
  readonly kpiId: string | null;
}

/** What the department managers gave on top of the primary targets: by department for the branch, or of one department. */
@Component({
  selector: 'app-progress-secondary',
  imports: [ActionIconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './progress-secondary.component.html',
  styleUrls: [
    './progress-table.scss',
    './progress-levels.scss',
    './progress-secondary.component.scss',
  ],
})
export class ProgressSecondaryComponent extends ProgressText {
  /** Null while loading. */
  readonly lines = input.required<readonly SecondaryLine[] | null>();
  readonly departments =
    input.required<readonly { readonly id: string; readonly name: string }[]>();
  /** The period is over: there is a result, no forecast. */
  readonly over = input(false);
  readonly failed = input(false);
  readonly opened = output<OpenedUnit>();
  readonly retried = output<void>();

  protected readonly groups = computed(() =>
    this.departments().map((d) => ({
      ...d,
      lines: (this.lines() ?? []).filter((l) => l.departmentId === d.id),
    })),
  );
}
