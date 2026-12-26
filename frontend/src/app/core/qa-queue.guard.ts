import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { FULL_ACCESS_PERMISSION, normalizePermission } from './organization.guard';
import { QaKind } from './qa-queue.models';

/**
 * Permission code that opens the QA queue (SCR-REV-06). The migration `AddQualityAssurance` grants it to the QA role and
 * the administrators. The API enforces the same permission; this guard only avoids rendering a page whose requests would
 * be rejected.
 */
export const QA_QUEUE_PERMISSION = 'QUALITY_FLAG_READ';

function holds(permissions: readonly string[] | null | undefined, wanted: string): boolean {
  return (permissions ?? []).some((permission) => {
    const code = normalizePermission(permission);
    return code === wanted || code === FULL_ACCESS_PERMISSION;
  });
}

export const canViewQaQueue = (permissions: readonly string[] | null | undefined): boolean =>
  holds(permissions, QA_QUEUE_PERMISSION);

/** Administrators open the queue read-only; only QA holds the permissions that decide an item. */
export const canDecideQaItem = (
  permissions: readonly string[] | null | undefined,
  kind: QaKind,
): boolean => holds(permissions, kind === 'SAMPLE' ? 'QA_SAMPLE_DECIDE' : 'QUALITY_FLAG_DISMISS');

/** Sends everybody else to /home. Compose after `authGuard`. */
export const qaQueueGuard: CanActivateFn = () =>
  canViewQaQueue(inject(AuthService).currentUser()?.permissions) ||
  inject(Router).parseUrl('/home');
