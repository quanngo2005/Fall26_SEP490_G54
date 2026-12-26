import { NgTemplateOutlet } from '@angular/common';
import { Component, input } from '@angular/core';
import { LocalizedComponent } from '../../../core/i18n/localized.component';
import { ActionIconComponent, ActionIconName } from '../../../shared/ui';
import { PersonAvatarComponent } from '../../target-setup/adjust/person-avatar.component';

/** One side of the transfer: who gives or takes, and how many KPIs are forecast to be met before and after. */
export interface PersonCard {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly note: string | null;
  readonly tag: string | null;
  readonly tagIcon?: ActionIconName;
  readonly before: number;
  readonly after: number;
  /** KPIs with a forecast; 0 for someone without a result yet. */
  readonly count: number;
}

@Component({
  selector: 'app-transfer-people',
  imports: [NgTemplateOutlet, ActionIconComponent, PersonAvatarComponent],
  templateUrl: './transfer-people.component.html',
  styleUrl: './transfer-people.component.scss',
})
export class TransferPeopleComponent extends LocalizedComponent {
  readonly from = input.required<PersonCard>();
  readonly to = input.required<readonly PersonCard[]>();
}
