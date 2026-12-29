import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { TargetChangeKind, TargetChangeStatus } from '../../../core/target-change.models';
import { ActionIconComponent } from '../../../shared/ui';
import { ChangeText } from './change-text';

/** What a request is about, as a tinted icon. */
@Component({
  selector: 'app-request-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  template: `<app-action-icon [name]="kindIcons[kind()]" />`,
  styles: `
    :host {
      --action-size: 19px;
      display: inline-grid;
      flex: none;
      place-items: center;
      width: 36px;
      height: 36px;
      border-radius: 8px;
      background: #e6eefd;
    }
    :host([data-kind='RATIO']) {
      background: #fbeedd;
    }
    :host([data-kind='SECONDARY']) {
      background: #efe9fd;
    }
  `,
  host: { '[attr.data-kind]': 'kind()' },
})
export class RequestIconComponent extends ChangeText {
  readonly kind = input.required<TargetChangeKind>();
}

/** Where a request stands. */
@Component({
  selector: 'app-request-status',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ActionIconComponent],
  template: `<app-action-icon [name]="statusIcons[status()]" />{{words.status[status()]}}`,
  styles: `
    :host {
      --action-size: 15px;
      --action-tone: currentColor;
      display: inline-flex;
      align-items: center;
      gap: 5px;
      padding: 0 8px;
      border-radius: 5px;
      background: #eef1f5;
      color: #475569;
      font-size: 12.5px;
      font-weight: 700;
      line-height: 24px;
      white-space: nowrap;
    }
    :host([data-status='PENDING']) {
      background: #fdeee2;
      color: #b45309;
    }
    :host([data-status='APPROVED']) {
      background: #e0f3ec;
      color: #047857;
    }
    :host([data-status='REJECTED']) {
      background: #fde7e6;
      color: #b42318;
    }
  `,
  host: { '[attr.data-status]': 'status()' },
})
export class RequestStatusComponent extends ChangeText {
  readonly status = input.required<TargetChangeStatus>();
}
