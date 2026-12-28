import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { environment } from '../../../environments/environment';
import { AuthService } from '../../core/auth.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkTypeDetail, WorkTypeSummary } from '../../core/work-type.models';
import { WorkTypeListComponent } from './work-type-list.component';

const item = (over: Partial<WorkTypeDetail>): WorkTypeDetail => ({
  id: 'w1',
  code: 'WT-T-001',
  name: 'Mở tài khoản',
  description: null,
  productCode: null,
  status: 'ACTIVE',
  createdAt: '2026-10-12T09:30:00+07:00',
  openWorksCount: 42,
  positions: [{ id: 'p1', code: 'SALES', title: 'RM Khách hàng cá nhân' }],
  kpis: [
    {
      kpiDefinitionId: 'k1',
      kpiCode: 'KPI-T01',
      kpiName: 'Tài khoản mới',
      isRequired: true,
      multiplier: 1,
      effectiveFrom: '2026-01-01',
      effectiveTo: null,
      unit: 'TK',
      aggregationType: 'SUM',
    },
  ],
  ...over,
});

const summaryData = (over: Partial<WorkTypeSummary> = {}): WorkTypeSummary => ({
  totalCount: 1,
  activeCount: 1,
  unassignedCount: 0,
  filteredTotalCount: 1,
  filteredUnassignedCount: 0,
  ...over,
});

describe('WorkTypeListComponent', () => {
  const listUrl = `${environment.apiUrl}/work-types`;
  const summaryUrl = `${environment.apiUrl}/work-types/summary`;
  const worksUrl = `${environment.apiUrl}/works`;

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
    TestBed.inject(I18nService).setLanguage('vi');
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
              {
                id: 'p2',
                code: 'QA',
                title: 'Kiểm soát chất lượng',
                description: null,
                employeeCount: 2,
                evaluationProfileId: null,
                evaluationProfileName: null,
                workTypeCount: 0,
                kpiItems: [],
                lastSyncAt: '2026-10-12T00:00:00+07:00',
                status: 'ACTIVE',
              },
            ],
            totalCount: 2,
            page: 1,
            pageSize: 100,
          },
        }),
      );
  }

  function flushListAndSummary(
    http: HttpTestingController,
    items: WorkTypeDetail[],
    opts: { totalCount?: number; page?: number; pageSize?: number; summary?: WorkTypeSummary } = {},
  ) {
    const req = http.expectOne((r) => r.url === listUrl);
    req.flush({
      success: true,
      data: {
        items,
        totalCount: opts.totalCount ?? items.length,
        page: opts.page ?? 1,
        pageSize: opts.pageSize ?? 20,
      },
    });
    const sumReq = http.expectOne((r) => r.url === summaryUrl);
    sumReq.flush({
      success: true,
      data: opts.summary ?? summaryData({ totalCount: items.length, activeCount: items.length }),
    });
    return { req, sumReq };
  }

  it('loads list and summary server-side with zero N+1 /works or position work-type requests', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    const { req } = flushListAndSummary(http, [item({})]);
    expect(req.request.params.get('status')).toBe('ACTIVE');
    expect(req.request.params.get('page')).toBe('1');
    expect(req.request.params.get('pageSize')).toBe('20');
    expect(req.request.params.get('sortBy')).toBe('code');
    expect(req.request.params.get('sortDir')).toBe('asc');
    http.expectNone((r) => r.url === worksUrl);
    http.expectNone((r) => r.url.includes('/job-positions/') && r.url.endsWith('/work-types'));

    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Loại công việc');
    expect(root.textContent).toContain('WT-T-001');
    expect(root.textContent).toContain('RM Khách hàng cá nhân');
    expect(root.textContent).toContain('42');
    expect(root.querySelector('.ui-filter-clear')).toBeNull();
  });

  it('shows up to 3 position chips, collapses extras to +N with tooltip, and renders reconcile state, multiplier badge, and muted zero', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [
      item({
        productCode: null,
        openWorksCount: 0,
        positions: [
          { id: 'p1', code: 'A', title: 'Pos A' },
          { id: 'p2', code: 'B', title: 'Pos B' },
          { id: 'p3', code: 'C', title: 'Pos C' },
          { id: 'p4', code: 'D', title: 'Pos D' },
        ],
      }),
      item({
        id: 'w2',
        code: 'WT-T-002',
        productCode: 'LOAN_REFERRAL',
        kpis: [
          {
            kpiDefinitionId: 'k1',
            kpiCode: 'KPI-T02',
            kpiName: 'Giải ngân',
            isRequired: true,
            multiplier: 1.5,
            effectiveFrom: '2026-01-01',
            effectiveTo: null,
            unit: 'TK',
            aggregationType: 'SUM',
          },
          {
            kpiDefinitionId: 'k2',
            kpiCode: 'KPI-T03',
            kpiName: 'Khách hàng mới',
            isRequired: false,
            multiplier: 1,
            effectiveFrom: '2026-01-01',
            effectiveTo: null,
            unit: 'TK',
            aggregationType: 'SUM',
          },
        ],
      }),
    ]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const rows = root.querySelectorAll('.work-type-row');
    expect(rows[0].querySelectorAll('.position-badge').length).toBe(3);
    const more = rows[0].querySelector('.wt-pos-more');
    expect(more?.textContent?.trim()).toBe('+1');
    expect(more?.getAttribute('title')).toContain('Pos D');
    expect(rows[0].querySelector('.col-reconcile .wt-reconcile-manual')?.textContent?.trim()).toBe(
      'Thủ công',
    );
    expect(rows[0].querySelector('.wt-kpi-mult')?.textContent?.trim()).toBe('×1');
    expect(rows[0].querySelector('.wt-kpi-mult')?.classList.contains('is-boosted')).toBeFalse();
    expect(rows[0].querySelector('.col-num.is-zero')?.textContent?.trim()).toBe('0');

    expect(rows[1].querySelector('.wt-reconcile-pill')).toBeNull();
    expect(rows[1].querySelector('.wt-reconcile-code')?.textContent?.trim()).toBe('LOAN_REFERRAL');
    const kpiRows = rows[1].querySelectorAll('.wt-kpi-row');
    expect(kpiRows.length).toBe(2);
    expect(kpiRows[0].querySelector('.wt-kpi-code')?.textContent?.trim()).toBe('KPI-T02');
    expect(kpiRows[0].querySelector('.wt-kpi-mult')?.textContent?.trim()).toBe('×1.5');
    expect(kpiRows[0].querySelector('.wt-kpi-mult')?.classList.contains('is-boosted')).toBeTrue();
    expect(kpiRows[0].getAttribute('title')).toBe('KPI-T02 · Giải ngân (×1.5)');
    expect(kpiRows[1].querySelector('.wt-kpi-code')?.textContent?.trim()).toBe('KPI-T03');
    expect(kpiRows[1].querySelector('.wt-kpi-mult')?.textContent?.trim()).toBe('×1');
    expect(kpiRows[1].querySelector('.wt-kpi-mult')?.classList.contains('is-boosted')).toBeFalse();
    expect(kpiRows[1].getAttribute('title')).toBe('KPI-T03 · Khách hàng mới (×1)');
  });

  it('filters by unassigned tab and clickable subtitle link, and clears position filter', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [item({ code: 'WT-S-001', positions: [] })], {
      summary: summaryData({
        totalCount: 3,
        activeCount: 3,
        unassignedCount: 1,
        filteredTotalCount: 3,
        filteredUnassignedCount: 1,
      }),
    });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.unassigned-chip')?.textContent).toContain('Chưa gán vị trí');

    root.querySelector<HTMLButtonElement>('.wt-unassigned-link')?.click();
    fixture.detectChanges();
    const { req } = flushListAndSummary(http, [item({ code: 'WT-S-001', positions: [] })]);
    expect(req.request.params.get('unassignedOnly')).toBe('true');
    expect(req.request.params.has('jobPositionId')).toBeFalse();
    fixture.detectChanges();
    expect(root.querySelector('.ui-filter-clear')).not.toBeNull();
  });

  it('sorts openWorksCount descending on first click and toggles direction', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [item({})]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const openSortBtn = root.querySelectorAll<HTMLButtonElement>('.ui-sort-btn')[1];
    openSortBtn.click();
    fixture.detectChanges();
    const desc = flushListAndSummary(http, [item({})]);
    expect(desc.req.request.params.get('sortBy')).toBe('openWorksCount');
    expect(desc.req.request.params.get('sortDir')).toBe('desc');

    openSortBtn.click();
    fixture.detectChanges();
    const asc = flushListAndSummary(http, [item({})]);
    expect(asc.req.request.params.get('sortDir')).toBe('asc');
  });

  it('dismisses the info banner when clicking its close button', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [item({})]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.wt-banner')).not.toBeNull();
    root.querySelector<HTMLButtonElement>('.wt-banner-close')?.click();
    fixture.detectChanges();
    expect(root.querySelector('.wt-banner')).toBeNull();
  });

  it('hides create/quick-edit actions without work-type:manage and opens edit dialog directly when authorized', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [item({ positions: [] })]);
    fixture.detectChanges();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('.list-toolbar .button-primary'),
    ).toBeNull();
    expect((fixture.nativeElement as HTMLElement).querySelector('.wt-quick-action')).toBeNull();

    TestBed.resetTestingModule();
    const adminSetup = setup(['work-type:manage']);
    flushLookups(adminSetup.http);
    flushListAndSummary(adminSetup.http, [item({ positions: [] })]);
    adminSetup.fixture.detectChanges();

    const adminRoot = adminSetup.fixture.nativeElement as HTMLElement;
    const quickBtn = adminRoot.querySelector<HTMLButtonElement>('.wt-quick-action');
    expect(quickBtn?.textContent?.trim()).toBe('Gán vị trí');
    quickBtn?.click();
    adminSetup.http
      .match((r) => r.url === listUrl)
      .forEach((r) =>
        r.flush({ success: true, data: { items: [], totalCount: 0, page: 1, pageSize: 100 } }),
      );
    adminSetup.http.expectNone((r) => r.url === worksUrl);
    adminSetup.fixture.detectChanges();
    expect(adminRoot.querySelector('app-work-type-form-dialog')).not.toBeNull();
    expect(adminRoot.querySelector('app-work-type-detail-drawer')).toBeNull();
  });

  it('opens the detail drawer with immediate openWorksCount when a row is clicked', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [item({ openWorksCount: 17 })]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    root.querySelector<HTMLElement>('.work-type-row')?.click();
    fixture.detectChanges();
    const openWorksReq = http.expectOne((r) => r.url === worksUrl);
    expect(openWorksReq.request.params.get('workTypeId')).toBe('w1');
    expect(openWorksReq.request.params.get('pageSize')).toBe('5');
    openWorksReq.flush({
      success: true,
      data: {
        items: [
          {
            id: 'wk1',
            code: 'CV-001',
            title: 'Hồ sơ giải ngân khách hàng',
            workTypeId: 'w1',
            workTypeName: 'Mở tài khoản',
            businessCampaignId: null,
            assigneeEmployeeId: 'e1',
            assigneeEmployeeCode: 'NV001',
            assigneeEmployeeName: 'Nguyễn Văn A',
            departmentId: 'd1',
            departmentCode: 'KD',
            departmentName: 'Kinh doanh',
            priority: 'Medium',
            status: 'IN_PROGRESS',
            plannedStartDate: '2026-12-01',
            plannedEndDate: '2026-12-30',
            updatedAt: '2026-12-20T09:00:00+07:00',
          },
        ],
        totalCount: 17,
        page: 1,
        pageSize: 5,
      },
    });
    fixture.detectChanges();
    const drawer = root.querySelector('app-work-type-detail-drawer');
    expect(drawer?.textContent).toContain('KPI-T01');
    expect(drawer?.textContent).toContain('17');
    expect(drawer?.textContent).toContain('CV-001');
    root.querySelector<HTMLElement>('.close-button')?.click();
    fixture.detectChanges();
    expect(root.querySelector('app-work-type-detail-drawer')).toBeNull();
  });

  it('requests the server with the updated page size when page size changes', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [item({})], { totalCount: 45, pageSize: 20 });
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const trigger = root.querySelector<HTMLButtonElement>('.ui-size-dropdown .ui-select-trigger');
    trigger?.click();
    fixture.detectChanges();
    root.querySelectorAll<HTMLElement>('.ui-select-option')[2].click();
    fixture.detectChanges();
    const { req } = flushListAndSummary(http, [item({})], { totalCount: 45, pageSize: 50 });
    expect(req.request.params.get('pageSize')).toBe('50');
    expect(req.request.params.get('page')).toBe('1');
  });

  it('deactivates the selected work type after confirmation and reloads the list', () => {
    const { http, fixture } = setup(['work-type:manage']);
    flushLookups(http);
    flushListAndSummary(http, [item({ openWorksCount: 7 })]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    root.querySelector<HTMLElement>('.work-type-row')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLElement>('.danger-button')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLElement>('.confirm-actions .button-primary')?.click();
    const patch = http.expectOne(`${listUrl}/w1/status`);
    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.body).toEqual({ status: 'INACTIVE' });
    patch.flush({ success: true, status: 200, data: null });
    flushLookups(http);
    flushListAndSummary(http, []);
  });

  it('shows traceId when loading work types fails', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    http.expectOne((r) => r.url === summaryUrl).flush({ success: true, data: summaryData() });
    http
      .expectOne((r) => r.url === listUrl)
      .flush(
        { success: false, traceId: 'TRACE-ERR-1' },
        { status: 500, statusText: 'Server Error' },
      );
    fixture.detectChanges();
    const errCard = (fixture.nativeElement as HTMLElement).querySelector('.state-error');
    expect(errCard).not.toBeNull();
    expect(errCard?.textContent).toContain('TRACE-ERR-1');
  });

  it('switches labels live between Vietnamese and English', () => {
    const { http, fixture } = setup();
    flushLookups(http);
    flushListAndSummary(http, [item({})]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Loại công việc');
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(root.querySelector('h1')?.textContent?.trim()).toBe('Work types');
  });
});
