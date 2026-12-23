import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkTypeDetail } from '../../core/work-type.models';
import { WorkTypeListComponent } from './work-type-list.component';

const item = (over: Partial<WorkTypeDetail>): WorkTypeDetail => ({
  id: 'w1',
  code: 'WT-T-001',
  name: 'Mở tài khoản',
  description: null,
  productCode: null,
  status: 'ACTIVE',
  createdAt: '2026-10-12T09:30:00+07:00',
  kpis: [
    {
      kpiDefinitionId: 'k1',
      kpiCode: 'KPI-T01',
      kpiName: 'Tài khoản mới',
      isRequired: true,
      multiplier: 1,
      effectiveFrom: '2026-01-01',
      effectiveTo: null,
    },
  ],
  ...over,
});

describe('WorkTypeListComponent', () => {
  function setup(permissions: string[] = []) {
    TestBed.configureTestingModule({
      imports: [WorkTypeListComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: AuthService,
          useValue: {
            currentUser: () =>
              permissions.length > 0
                ? {
                    id: 'u1',
                    email: 'admin@bpms.com',
                    fullName: 'Admin',
                    roles: ['SYSTEM_ADMIN'],
                    permissions,
                  }
                : null,
            logout: () => undefined,
            isAuthenticated: () => true,
          },
        },
      ],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(WorkTypeListComponent);
    fixture.detectChanges();
    return { http, fixture };
  }

  function flushLookups(http: HttpTestingController) {
    http
      .match((r) => r.url === `${environment.apiUrl}/work-types/kpis`)
      .forEach((r) =>
        r.flush({
          success: true,
          data: [{ id: 'k1', code: 'KPI-T01', name: 'Tài khoản mới', unit: 'tài khoản' }],
        }),
      );
    http
      .match((r) => r.url === `${environment.apiUrl}/job-positions`)
      .forEach((r) =>
        r.flush({
          success: true,
          data: {
            items: [
              {
                id: 'p1',
                code: 'SALES',
                title: 'RM Khách hàng cá nhân',
                description: null,
                employeeCount: 3,
                evaluationProfileId: null,
                evaluationProfileName: null,
                workTypeCount: 1,
                kpiItems: [],
                lastSyncAt: '2026-10-12T00:00:00+07:00',
                status: 'ACTIVE',
              },
            ],
            totalCount: 1,
            page: 1,
            pageSize: 100,
          },
        }),
      );
    http
      .match((r) => r.url === `${environment.apiUrl}/job-positions/p1/work-types`)
      .forEach((r) =>
        r.flush({
          success: true,
          data: [
            {
              id: 'w1',
              code: 'WT-T-001',
              name: 'Mở tài khoản',
              description: null,
              kpiCount: 1,
              kpis: [],
            },
          ],
        }),
      );
  }

  it('requests work types, positions, KPI options and renders rows with position and open works', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    const req = http.expectOne((r) => r.url === `${environment.apiUrl}/work-types`);
    req.flush({
      success: true,
      data: { items: [item({})], totalCount: 1, page: 1, pageSize: 100 },
    });
    http
      .match((r) => r.url === `${environment.apiUrl}/works`)
      .forEach((r) =>
        r.flush({ success: true, data: { items: [], totalCount: 42, page: 1, pageSize: 1 } }),
      );
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('WT-T-001');
    expect(text).toContain('RM Khách hàng cá nhân');
    expect(text).toContain('42');
  });

  it('shows Chưa gán vị trí when no job position maps the work type, and filters by unassigned tab', () => {
    const { http, fixture } = setup();
    http
      .match((r) => r.url === `${environment.apiUrl}/job-positions`)
      .forEach((r) =>
        r.flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } }),
      );
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/work-types`)
      .flush({
        success: true,
        data: { items: [item({ code: 'WT-S-001' })], totalCount: 1, page: 1, pageSize: 100 },
      });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const badge = root.querySelector('.unassigned-chip');
    expect(badge?.textContent).toContain('Chưa gán vị trí');
    expect(root.querySelector('.ui-page-subtitle')).toBeNull();
    expect(root.querySelector('.ui-banner.tone-info')).toBeNull();
    expect(root.querySelector('.ui-table-footnote')).toBeNull();
    expect(root.querySelector('.ui-filter-clear')).toBeNull();
  });

  it('hides the create button without work-type:manage and opens the modal when authorized', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/work-types`)
      .flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } });
    fixture.detectChanges();
    const createHidden = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
      '.ui-page-header .button-primary',
    );
    expect(createHidden).toBeNull();

    TestBed.resetTestingModule();
    const adminSetup = setup(['work-type:manage']);
    flushLookups(adminSetup.http);
    adminSetup.http
      .expectOne((r) => r.url === `${environment.apiUrl}/work-types`)
      .flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } });
    adminSetup.fixture.detectChanges();

    const createBtn = (
      adminSetup.fixture.nativeElement as HTMLElement
    ).querySelector<HTMLButtonElement>('.ui-page-header .button-primary');
    expect(createBtn).not.toBeNull();
    expect(createBtn?.disabled).toBeFalse();

    createBtn?.click();
    adminSetup.fixture.detectChanges();
    expect(
      (adminSetup.fixture.nativeElement as HTMLElement).querySelector('app-work-type-form-dialog'),
    ).not.toBeNull();
  });

  it('opens the detail drawer with the KPI mappings when a row is clicked', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/work-types`)
      .flush({
        success: true,
        data: { items: [item({})], totalCount: 1, page: 1, pageSize: 100 },
      });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    root.querySelector<HTMLElement>('.work-type-row')?.click();
    fixture.detectChanges();
    const drawer = root.querySelector('app-work-type-detail-drawer');
    expect(drawer?.textContent).toContain('KPI-T01');
    root.querySelector<HTMLElement>('.ui-drawer-close')?.click();
    fixture.detectChanges();
    expect(root.querySelector('app-work-type-detail-drawer')).toBeNull();
  });

  it('recalculates the page count when only the page size changes', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    const items = Array.from({ length: 45 }, (_, i) =>
      item({ id: `w${i + 1}`, code: `WT-T-${i + 1}` }),
    );
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/work-types`)
      .flush({
        success: true,
        data: { items, totalCount: 45, page: 1, pageSize: 100 },
      });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    // prev, pages 1-3, next
    expect(root.querySelectorAll('.ui-page-btn').length).toBe(5);
    expect(root.querySelector('.ui-pagination-range')?.textContent).toContain('/ 45');

    const trigger = root.querySelector<HTMLButtonElement>('.ui-size-dropdown .ui-select-trigger');
    trigger?.click();
    fixture.detectChanges();
    root.querySelectorAll<HTMLElement>('.ui-select-option')[2].click();
    fixture.detectChanges();
    // 50 per page fits all 45 rows on one page: prev, page 1, next
    expect(root.querySelectorAll('.ui-page-btn').length).toBe(3);
    expect(root.querySelector('.ui-page-btn.is-active')?.textContent).toContain('1');
  });

  it('deactivates the selected work type after confirmation and reloads the list', () => {
    const { http, fixture } = setup(['work-type:manage']);
    flushLookups(http);
    const listUrl = `${environment.apiUrl}/work-types`;
    http
      .expectOne((r) => r.url === listUrl)
      .flush({
        success: true,
        data: { items: [item({})], totalCount: 1, page: 1, pageSize: 100 },
      });
    http
      .match((r) => r.url === `${environment.apiUrl}/works`)
      .forEach((r) =>
        r.flush({ success: true, data: { items: [], totalCount: 7, page: 1, pageSize: 1 } }),
      );
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    root.querySelector<HTMLElement>('.work-type-row')?.click();
    fixture.detectChanges();
    const usage = http.match((r) => r.url === `${environment.apiUrl}/works`);
    expect(usage.length).toBe(2);
    usage.forEach((r) =>
      r.flush({ success: true, data: { items: [], totalCount: 7, page: 1, pageSize: 1 } }),
    );
    fixture.detectChanges();

    root.querySelector<HTMLElement>('.danger-button')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLElement>('.confirm-actions .button-primary')?.click();
    const patch = http.expectOne(`${listUrl}/w1/status`);
    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.body).toEqual({ status: 'INACTIVE' });
    patch.flush({ success: true, status: 200, data: null });
    http.expectOne((r) => r.url === listUrl);
  });

  it('shows traceId when loading work types fails', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/work-types`)
      .flush(
        { success: false, traceId: 'TRACE-ERR-1' },
        { status: 500, statusText: 'Server Error' },
      );
    fixture.detectChanges();
    const errCard = (fixture.nativeElement as HTMLElement).querySelector('.state-error');
    expect(errCard).not.toBeNull();
    expect(errCard?.textContent).toContain('TRACE-ERR-1');
  });

  it('switches title and tab labels live between VI and EN', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    http
      .expectOne((r) => r.url === `${environment.apiUrl}/work-types`)
      .flush({ success: true, data: { items: [item({})], totalCount: 1, page: 1, pageSize: 100 } });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.ui-page-title')?.textContent?.trim()).toBe('Loại công việc');

    const i18n = TestBed.inject(I18nService);
    i18n.setLanguage('en');
    fixture.detectChanges();
    expect(root.querySelector('.ui-page-title')?.textContent?.trim()).toBe('Work types');
    expect(root.querySelector('.ui-tab')?.textContent).toContain('All');
    i18n.setLanguage('vi');
  });
});
