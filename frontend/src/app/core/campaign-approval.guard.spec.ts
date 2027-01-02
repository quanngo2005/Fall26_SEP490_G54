import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  Router,
  RouterStateSnapshot,
  provideRouter,
} from '@angular/router';
import { AuthService } from './auth.service';
import { campaignApprovalGuard } from './campaign-approval.guard';

describe('campaignApprovalGuard', () => {
  const run = (role: string) => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: { currentUser: () => ({ roles: [role] }) } },
      ],
    });
    return TestBed.runInInjectionContext(() =>
      campaignApprovalGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
  };

  it('lets the branch manager in', () => {
    expect(run('BRANCH_MANAGER')).toBeTrue();
  });

  it('sends a department manager to the campaign list', () => {
    expect(run('DEPT_MANAGER')).toEqual(TestBed.inject(Router).parseUrl('/campaigns'));
  });
});
