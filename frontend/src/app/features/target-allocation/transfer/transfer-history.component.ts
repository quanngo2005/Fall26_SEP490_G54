import { DatePipe } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { EmployeeTransferHistory } from '../../../core/employee-plan.models';
import { ActionIconComponent } from '../../../shared/ui';
import { RightDrawerComponent } from '../../../shared/target/right-drawer/right-drawer.component';
import { PersonAvatarComponent } from '../../target-setup/adjust/person-avatar.component';
import { ProgressText } from '../../target-setup/plan/progress/progress-text';

/** The saved transfers of the year: who gave what to whom, when and why. */
@Component({
  selector: 'app-transfer-history',
  imports: [DatePipe, ActionIconComponent, PersonAvatarComponent, RightDrawerComponent],
  templateUrl: './transfer-history.component.html',
  styleUrls: ['./transfer-history.component.scss', '../../target-setup/plan-buttons.scss'],
})
export class TransferHistoryComponent extends ProgressText {
  readonly year = input.required<number>();
  /** Null while loading; an error is said by `failed`. */
  readonly entries = input.required<readonly EmployeeTransferHistory[] | null>();
  readonly failed = input(false);

  readonly closed = output<void>();
  readonly retry = output<void>();

  protected readonly list = computed(() =>
    (this.entries() ?? []).map((entry) => {
      const lines = new Map<string, { label: string; cells: typeof entry.cells }>();
      for (const cell of entry.cells) {
        const key = `${cell.kpiCode}|${cell.period}`;
        const line = lines.get(key) ?? {
          label: `${cell.kpiName} · ${this.periodText(cell.period)}`,
          cells: [],
        };
        line.cells.push(cell);
        lines.set(key, line);
      }
      const from = entry.cells.find((c) => c.employeeId === entry.fromEmployeeId);
      return { ...entry, from, lines: [...lines.values()] };
    }),
  );

  /** `M12`, `Q4*` (secondary target of the quarter). */
  private periodText(period: string): string {
    const n = period.replace(/\D/g, '');
    return period.startsWith('M')
      ? this.text.month.replace('{n}', n)
      : `${this.text.secondary}, ${this.text.quarter.replace('{n}', n).toLowerCase()}`;
  }
}
