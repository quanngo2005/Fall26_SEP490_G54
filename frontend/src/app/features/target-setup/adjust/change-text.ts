import { formatDate } from '@angular/common';
import { Directive } from '@angular/core';
import {
  TargetChangeKind,
  TargetChangeReason,
  TargetChangeRequest,
  TargetChangeStatus,
} from '../../../core/target-change.models';
import { ActionIconName } from '../../../shared/ui';
import { ProgressText } from '../plan/progress/progress-text';

export const KIND_ICONS: Readonly<Record<TargetChangeKind, ActionIconName>> = {
  MONTH: 'transfer',
  RATIO: 'percent',
  SECONDARY: 'layers',
};

export const REASON_ICONS: Readonly<Record<TargetChangeReason, ActionIconName>> = {
  REASSIGN: 'transfer',
  CUSTOMERS: 'person',
  CORRECTION: 'edit',
  HANDOVER: 'file',
  NEW_CUSTOMERS: 'person',
  NEW_STAFF: 'department',
  AHEAD: 'trend',
  OTHER: 'more',
};

/** The reasons each kind of change allows, the usual one first. */
export const REASONS: Readonly<Record<TargetChangeKind, readonly TargetChangeReason[]>> = {
  MONTH: ['REASSIGN', 'CUSTOMERS', 'CORRECTION', 'OTHER'],
  RATIO: ['HANDOVER', 'REASSIGN', 'CORRECTION', 'OTHER'],
  SECONDARY: ['NEW_CUSTOMERS', 'NEW_STAFF', 'AHEAD', 'OTHER'],
};

export const STATUS_ICONS: Readonly<Record<TargetChangeStatus, ActionIconName>> = {
  PENDING: 'history',
  APPROVED: 'check',
  REJECTED: 'close',
  WITHDRAWN: 'undo',
  EXPIRED: 'lock',
};

/** Names of changes and requests, the same for the department and the branch manager. */
@Directive()
export abstract class ChangeText extends ProgressText {
  protected readonly kindIcons = KIND_ICONS;
  protected readonly reasonIcons = REASON_ICONS;
  protected readonly statusIcons = STATUS_ICONS;

  protected get words() {
    return this.localization.targetChange;
  }

  /** "Tháng 11", or "Tháng 11/2026" with the year. */
  protected periodText(code: string, year?: number): string {
    const name = code.startsWith('Q') ? this.text.quarter : this.text.month;
    return `${name.replace('{n}', code.slice(1))}${year ? `/${year}` : ''}`;
  }

  /** A level easier than the department's is a lower one, or a higher one where less is better. */
  protected kindText(request: Pick<TargetChangeRequest, 'kind' | 'direction'>): string {
    const { kinds, ratioHigher } = this.words;
    return request.kind === 'RATIO' && request.direction === 'LOWER_BETTER'
      ? ratioHigher
      : kinds[request.kind];
  }

  /** "09:20 20/11". */
  protected dateTime(iso: string): string {
    return formatDate(iso, 'HH:mm dd/MM', 'en');
  }
}
