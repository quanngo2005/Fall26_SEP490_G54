import { Component, computed, input, model, output } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent } from '../../../shared/ui';
import { Scope } from '../../target-setup/plan/progress/plan-forecast';

/** Next to the filters: the period to compare, and what acts on the whole table. */
@Component({
  selector: 'app-transfer-tools',
  imports: [ActionIconComponent],
  templateUrl: './transfer-tools.component.html',
  styleUrls: [
    '../../target-setup/plan/plan-segments.scss',
    '../../target-setup/plan-buttons.scss',
    './transfer-tools.component.scss',
  ],
})
export class TransferToolsComponent extends LocalizedComponent {
  readonly quarter = input.required<Scope>();
  /** Some KPI is to be handed over. */
  readonly picked = input.required<boolean>();
  /** Null while no picked KPI has a secondary target. */
  readonly secondary = input.required<boolean | null>();
  readonly canUndo = input(false);
  readonly scope = model<Scope>(0);

  readonly suggest = output<void>();
  readonly clear = output<void>();
  readonly undo = output<void>();
  readonly toggleSecondary = output<void>();

  protected readonly scopes = computed<readonly Scope[]>(() => [this.quarter(), 0]);
}
