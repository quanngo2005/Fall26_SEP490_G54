import { inject } from '@angular/core';
import { CanActivateFn, RedirectFunction, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { FULL_ACCESS_PERMISSION, normalizePermission } from './organization.guard';

/**
 * Permission codes that let a user handle appeals of other employees (DM/BM via `VERIFICATION_DECIDE`,
 * QA via `RISK_EVENT_REVERSE`). The API enforces exact scope and stage transitions.
 */
export const APPEAL_DECISION_PERMISSION = 'VERIFICATION_DECIDE';
export const APPEAL_QA_PERMISSION = 'RISK_EVENT_REVERSE';
export const APPEAL_HEAD_OFFICE_PERMISSION = 'EVALUATION_FINALIZE';

export function canDecideAppeals(permissions: readonly string[] | null | undefined): boolean {
  return (permissions ?? []).some((permission) => {
    const code = normalizePermission(permission);
    return (
      code === APPEAL_DECISION_PERMISSION ||
      code === APPEAL_QA_PERMISSION ||
      code === FULL_ACCESS_PERMISSION
    );
  });
}

export function canSubmitWorkAppealsToHeadOffice(
  permissions: readonly string[] | null | undefined,
): boolean {
  return (permissions ?? []).some((permission) => {
    const code = normalizePermission(permission);
    return code === APPEAL_HEAD_OFFICE_PERMISSION || code === FULL_ACCESS_PERMISSION;
  });
}

export function isQaOnlyReviewer(permissions: readonly string[] | null | undefined): boolean {
  const normalized = (permissions ?? []).map(normalizePermission);
  return (
    normalized.includes(APPEAL_QA_PERMISSION) &&
    !normalized.includes(FULL_ACCESS_PERMISSION) &&
    !normalized.includes('EVALUATION_CALIBRATE') &&
    !normalized.includes(APPEAL_HEAD_OFFICE_PERMISSION)
  );
}

/** Sends users who cannot decide appeals to their own appeals. Compose after `authGuard`. */
export const appealQueueGuard: CanActivateFn = () =>
  canDecideAppeals(inject(AuthService).currentUser()?.permissions) ||
  inject(Router).parseUrl('/appeals/mine');

/**
 * Own appeals belong to employees; whoever can decide appeals works from the queue of the department instead.
 * Compose after `authGuard`.
 */
export const ownAppealsGuard: CanActivateFn = () =>
  !canDecideAppeals(inject(AuthService).currentUser()?.permissions) ||
  inject(Router).parseUrl('/appeals/department');

/** `/appeals`: managers/QA land on the appeal queue, everybody else on their own appeals. */
export const appealsHomeRedirect: RedirectFunction = () =>
  inject(Router).parseUrl(
    canDecideAppeals(inject(AuthService).currentUser()?.permissions)
      ? '/appeals/department'
      : '/appeals/mine',
  );
