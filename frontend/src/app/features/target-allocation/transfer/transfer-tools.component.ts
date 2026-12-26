import { Component, computed, input, model, output } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent } from '../../../shared/ui';
import { Scope } from '../../target-setup/plan/progress/plan-forecast';

export type TransferFilter = 'picked' | 'all' | 'open';

/** The line above the table: find, filter, the period to compare, and the split tools. */
@Component({
  selector: 'app-transfer-tools',
  imports: [ActionIconComponent],
  templateUrl: './transfer-tools.component.html',
  styleUrls: [
    '../../target-setup/plan/plan-filters.component.scss',
    '../../target-setup/plan/plan-segments.scss',
    '../../target-setup/plan-buttons.scss',
    './transfer-tools.component.scss',
  ],
})
export class TransferToolsComponent extends LocalizedComponent {
  readonly counts = input.required<Readonly<Record<TransferFilter, number>>>();
  readonly quarter = input.required<Scope>();
  /** Null while no picked KPI has a secondary target. */
  readonly secondary = input.required<boolean | null>();
  readonly canUndo = input(false);
  readonly query = model('');
  readonly filter = model<TransferFilter>('all');
  readonly scope = model<Scope>(0);

  readonly suggest = output<void>();
  readonly clear = output<void>();
  readonly undo = output<void>();
  readonly toggleSecondary = output<void>();

  protected readonly filters: readonly TransferFilter[] = ['picked', 'all', 'open'];
  protected readonly scopes = computed<readonly Scope[]>(() => [this.quarter(), 0]);
}
