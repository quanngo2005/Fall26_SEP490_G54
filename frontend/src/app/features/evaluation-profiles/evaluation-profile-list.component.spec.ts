import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { EvaluationProfileListItem } from '../../core/evaluation-profile.models';
import { EvaluationProfileListComponent } from './evaluation-profile-list.component';

const profile = (over: Partial<EvaluationProfileListItem>): EvaluationProfileListItem => ({
  id: 'p1',
  code: 'EP-SALES',
  name: 'Sales profile',
  jobPositionId: 'j1',
  jobPositionCode: 'SALES',
  jobPositionTitle: 'RM Khách hàng cá nhân',
  version: 1,
  effectiveFrom: '2026-10-01',
  effectiveTo: '2026-12-31',
  status: 'ACTIVE',
  itemCount: 3,
  totalWeightPercent: 100,
  updatedAt: '2026-10-23T07:00:00+00:00',
  ...over,
});

/** The protected members the specs drive directly. */
interface ListInternals {
  keyword: string;
  status: EvaluationProfileListItem['status'] | '';
  applyFilter(): void;
  clearFilter(): void;
  periodLabel(item: EvaluationProfileListItem): string;
  isLocked(item: EvaluationProfileListItem): boolean;
  isViewOnly(item: EvaluationProfileListItem): boolean;
  canSubmitRow(item: EvaluationProfileListItem): boolean;
  submitForApproval(item: EvaluationProfileListItem): void;
  onSaved(result?: { submitted: boolean; submitError?: string }): void;
  submittingId(): string | null;
  actionNotice(): { tone: 'success' | 'error'; text: string } | null;
  filteredProfiles(): EvaluationProfileListItem[];
  allProfiles(): EvaluationProfileListItem[];
  failed(): boolean;
  loading(): boolean;
}
describe('EvaluationProfileListComponent', () => {
  function setup(items: EvaluationProfileListItem[] | 'error', permissions: string[] = []) {
    TestBed.configureTestingModule({
      imports: [EvaluationProfileListComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            currentUser: () => (permissions.length ? { permissions } : null),
            logout: () => undefined,
            isAuthenticated: () => true,
          },
        },
      ],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(EvaluationProfileListComponent);
    fixture.detectChanges();
    const req = http.expectOne((r) => r.url === `${environment.apiUrl}/evaluation-profiles`);
    if (items === 'error') req.flush({}, { status: 500, statusText: 'Server Error' });
    else
      req.flush({
        success: true,
        data: { items, totalCount: items.length, page: 1, pageSize: 100 },
      });
    fixture.detectChanges();
    const component = fixture.componentInstance as unknown as ListInternals;
    return { http, fixture, component, element: fixture.nativeElement as HTMLElement };
  }

  it('loads the profiles from the API and renders their code and job position', () => {
    const { http, element } = setup([profile({})]);

    expect(element.textContent).toContain('Sales profile');
    expect(element.textContent).toContain('RM Khách hàng cá nhân');
    http.verify();
  });

  it('labels a whole calendar quarter as Qn/yyyy and any other range as dates', () => {
    const { component } = setup([]);

    expect(component.periodLabel(profile({}))).toBe('Q4/2026');
    expect(component.periodLabel(profile({ effectiveFrom: '2026-10-15' }))).toContain('15/10/2026');
  });

  it('filters by status and keyword in the browser and resets to the first page', () => {
    const { component } = setup([
      profile({ id: 'a', code: 'EP-A', name: 'Alpha', status: 'ACTIVE' }),
      profile({ id: 'b', code: 'EP-B', name: 'Beta', status: 'DRAFT' }),
    ]);

    component.status = 'DRAFT';
    component.applyFilter();
    expect(component.filteredProfiles().map((p) => p.id)).toEqual(['b']);

    component.clearFilter();
    component.keyword = 'alp';
    component.applyFilter();
    expect(component.filteredProfiles().map((p) => p.id)).toEqual(['a']);
  });

  it('treats an archived profile or one whose period has ended as locked', () => {
    const { component } = setup([]);

    expect(component.isLocked(profile({ status: 'ARCHIVED', effectiveTo: null }))).toBeTrue();
    expect(component.isLocked(profile({ effectiveTo: '2020-01-01' }))).toBeTrue();
    expect(component.isLocked(profile({ effectiveTo: null }))).toBeFalse();
  });

  it('opens pending, approved and locked profiles as read-only', () => {
    const { component } = setup([], ['kpi:manage']);

    expect(component.isViewOnly(profile({ status: 'ACTIVE', effectiveTo: null }))).toBeTrue();
    expect(component.isViewOnly(profile({ status: 'INACTIVE', effectiveTo: null }))).toBeTrue();
    expect(component.isViewOnly(profile({ status: 'ARCHIVED', effectiveTo: null }))).toBeTrue();
    expect(
      component.isViewOnly(profile({ status: 'DRAFT', effectiveTo: '2020-01-01' })),
    ).toBeTrue();
    expect(component.isViewOnly(profile({ status: 'DRAFT', effectiveTo: null }))).toBeFalse();
    expect(
      component.isViewOnly(profile({ status: 'PENDING_APPROVAL', effectiveTo: null })),
    ).toBeTrue();
    expect(component.isViewOnly(profile({ status: 'REJECTED', effectiveTo: null }))).toBeFalse();
  });

  it('does not offer editing a draft to a user without manage permission', () => {
    const { component, element } = setup(
      [profile({ status: 'DRAFT', effectiveTo: null })],
      ['kpi:read'],
    );
    expect(component.isViewOnly(profile({ status: 'DRAFT', effectiveTo: null }))).toBeTrue();
    expect(element.textContent).toContain('Xem');
    expect(element.textContent).not.toContain('Sửa');
  });

  it('shows actionable profiles before archived profiles', () => {
    const { component } = setup([
      profile({ id: 'archive', status: 'ARCHIVED' }),
      profile({ id: 'active', status: 'ACTIVE' }),
      profile({ id: 'pending', status: 'PENDING_APPROVAL' }),
      profile({ id: 'draft', status: 'DRAFT' }),
    ]);
    expect(component.filteredProfiles().map((p) => p.id)).toEqual([
      'draft',
      'pending',
      'active',
      'archive',
    ]);
  });

  it('shows the failed state and no rows when the API call fails', () => {
    const { component } = setup('error');

    expect(component.failed()).toBeTrue();
    expect(component.loading()).toBeFalse();
    expect(component.allProfiles()).toEqual([]);
  });

  it('submits a draft or rejected profile for approval and reloads the list', () => {
    const draft = profile({ id: 'p-draft', status: 'DRAFT', effectiveTo: null });
    const rejected = profile({ id: 'p-rej', status: 'REJECTED', effectiveTo: null });
    const active = profile({ id: 'p-act', status: 'ACTIVE', effectiveTo: null });
    const { http, component } = setup([draft, rejected, active], ['kpi:manage']);

    expect(component.canSubmitRow(draft)).toBeTrue();
    expect(component.canSubmitRow(rejected)).toBeTrue();
    expect(component.canSubmitRow(active)).toBeFalse();

    component.submitForApproval(draft);
    const patch = http.expectOne(`${environment.apiUrl}/evaluation-profiles/p-draft/status`);
    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.body).toEqual({ status: 'PENDING_APPROVAL' });
    patch.flush({ success: true });

    const reload = http.expectOne((r) => r.url === `${environment.apiUrl}/evaluation-profiles`);
    reload.flush({
      success: true,
      data: {
        items: [{ ...draft, status: 'PENDING_APPROVAL' }, rejected, active],
        totalCount: 3,
        page: 1,
        pageSize: 100,
      },
    });
    expect(component.actionNotice()?.tone).toBe('success');
    expect(component.submittingId()).toBeNull();

    component.submitForApproval(rejected);
    const failPatch = http.expectOne(`${environment.apiUrl}/evaluation-profiles/p-rej/status`);
    failPatch.flush(
      { success: false, message: 'Weight must equal 100%.' },
      { status: 400, statusText: 'Bad Request' },
    );
    expect(component.actionNotice()).toEqual({
      tone: 'error',
      text: 'Weight must equal 100%.',
    });

    component.onSaved({ submitted: true });
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/evaluation-profiles`)
      .flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } });
    expect(component.actionNotice()?.tone).toBe('success');

    component.onSaved({ submitted: false, submitError: 'Submit blocked.' });
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/evaluation-profiles`)
      .flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } });
    expect(component.actionNotice()).toEqual({ tone: 'error', text: 'Submit blocked.' });

    http.match((r) => r.url === `${environment.apiUrl}/sidebar-configurations/current`);
    http.verify();
  });

  it('supports bulk selection only for 100%-weighted Draft or Rejected rows and handles batch submission', () => {
    const draftReady = profile({
      id: 'p-d1',
      code: 'EP-D1',
      name: 'Draft Ready',
      status: 'DRAFT',
      effectiveTo: null,
      totalWeightPercent: 100,
    });
    const draftIncomplete = profile({
      id: 'p-d2',
      code: 'EP-D2',
      name: 'Draft Incomplete',
      status: 'DRAFT',
      effectiveTo: null,
      totalWeightPercent: 60,
    });
    const rejectedReady = profile({
      id: 'p-r1',
      code: 'EP-R1',
      name: 'Rejected Ready',
      status: 'REJECTED',
      effectiveTo: null,
      totalWeightPercent: 100,
    });
    const active = profile({
      id: 'p-a1',
      code: 'EP-A1',
      name: 'Active',
      status: 'ACTIVE',
      effectiveTo: null,
      totalWeightPercent: 100,
    });

    const { http, fixture, element, component } = setup(
      [draftReady, draftIncomplete, rejectedReady, active],
      ['kpi:manage'],
    );

    const checkboxes = element.querySelectorAll<HTMLInputElement>('tbody .ui-select-checkbox');
    expect(checkboxes.length).toBe(4);
    expect(checkboxes[0].disabled).toBeFalse();
    expect(checkboxes[1].disabled).toBeTrue();
    expect(checkboxes[2].disabled).toBeFalse();
    expect(checkboxes[3].disabled).toBeTrue();

    const selectAll = element.querySelector<HTMLInputElement>('thead .ui-select-checkbox')!;
    selectAll.click();
    fixture.detectChanges();

    expect(element.querySelector('.bulk-count')?.textContent?.trim()).toBe('2 hồ sơ được chọn');
    element.querySelector<HTMLButtonElement>('.bulk-btn-primary')!.click();
    fixture.detectChanges();
    expect(element.querySelector('.bulk-modal')).not.toBeNull();

    element.querySelector<HTMLButtonElement>('.bulk-modal .bulk-btn-primary')!.click();
    fixture.detectChanges();

    const batchReq = http.expectOne(`${environment.apiUrl}/evaluation-profiles/submit-batch`);
    expect(batchReq.request.method).toBe('POST');
    expect(batchReq.request.body).toEqual({ ids: ['p-d1', 'p-r1'] });
    batchReq.flush({
      success: true,
      data: { succeededCount: 2, failedCount: 0, succeededIds: ['p-d1', 'p-r1'], failed: [] },
    });

    const reload = http.expectOne((r) => r.url === `${environment.apiUrl}/evaluation-profiles`);
    reload.flush({
      success: true,
      data: {
        items: [
          { ...draftReady, status: 'PENDING_APPROVAL' },
          draftIncomplete,
          { ...rejectedReady, status: 'PENDING_APPROVAL' },
          active,
        ],
        totalCount: 4,
        page: 1,
        pageSize: 100,
      },
    });
    fixture.detectChanges();

    expect(component.actionNotice()?.tone).toBe('success');
    expect(element.querySelector('.bulk-bar')).toBeNull();

    http.match((r) => r.url === `${environment.apiUrl}/sidebar-configurations/current`);
    http.verify();
  });
});
