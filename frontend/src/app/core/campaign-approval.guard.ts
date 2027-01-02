import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { ROLE, hasRole } from './role-codes';

/** Plans are approved by the branch; a department manager goes to the campaign list. Compose after `authGuard`. */
export const campaignApprovalGuard: CanActivateFn = () =>
  !hasRole(inject(AuthService).currentUser()?.roles, ROLE.deptManager) ||
  inject(Router).parseUrl('/campaigns');
