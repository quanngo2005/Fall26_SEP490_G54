import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { I18nService } from '../../core/i18n/i18n.service';
import { WorkTypeDetail } from '../../core/work-type.models';
import { WorkTypeDetailDrawerComponent } from './work-type-detail-drawer.component';

const workType: WorkTypeDetail = {
  id: 'w1',
  code: 'WT-T-001',
  name: 'Mở tài khoản',
  description: 'Mô tả công việc',
  productCode: null,
  status: 'ACTIVE',
  createdAt: '2026-10-12T09:30:00+07:00',
  kpis: [
    {
      kpiDefinitionId: 'k1',
      kpiCode: 'KPI-T01',
      kpiName: 'Tài khoản mới',
      isRequired: true,
      multiplier: 1.5,
      effectiveFrom: '2026-01-01',
      effectiveTo: null,
      unit: 'TK',
      aggregationType: 'SUM',
    },
  ],
};

describe('WorkTypeDetailDrawerComponent', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<WorkTypeDetailDrawerComponent>;
  const worksUrl = `${environment.apiUrl}/works`;
  const root = () => fixture.nativeElement as HTMLElement;

  function setup(
    detail: WorkTypeDetail = workType,
    opts: { canManage?: boolean; assignedPositions?: string[] } = {},
  ) {
    TestBed.configureTestingModule({
      imports: [WorkTypeDetailDrawerComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(WorkTypeDetailDrawerComponent);
    fixture.componentRef.setInput('workType', detail);
    fixture.componentRef.setInput('canManage', opts.canManage ?? true);
    fixture.componentRef.setInput('assignedPositions', opts.assignedPositions ?? []);
    fixture.detectChanges();
  }

  const flushUsage = (open: number, completed: number) => {
    const requests = http.match((r) => r.url === worksUrl);
    expect(requests.length).toBe(2);
    requests.forEach((r) =>
      r.flush({
        success: true,
        data: {
          items: [],
          totalCount: r.request.params.get('status')?.includes('DONE') ? completed : open,
          page: 1,
          pageSize: 1,
        },
      }),
    );
    fixture.detectChanges();
  };

  it('shows the work type fields, KPI mapping (stripping trailing zeros) and open work count', () => {
    setup({
      ...workType,
      kpis: [{ ...workType.kpis[0], multiplier: 1.25 }],
    });
    flushUsage(7, 3);
    const text = root().textContent ?? '';
    expect(text).toContain('WT-T-001');
    expect(text).toContain('Mở tài khoản');
    expect(text).toContain('KPI-T01');
    expect(text).toContain('×1.25');
    expect(text).toContain('7');
    expect(root().querySelector('.summary-tile dd .muted-val')?.textContent?.trim()).toBe(
      'Không đối soát theo sản phẩm',
    );
    expect(root().querySelector('.summary-tile dd')?.getAttribute('title')).toContain(
      'mã sản phẩm Core Banking',
    );
    expect(text).toContain('KPI & Hệ số (1)');
    expect(text).toContain('Cập nhật lần cuối:');
    expect(root().querySelector('.hint-badge')).toBeNull();
    expect(root().querySelector('.kpi-mult-pill.is-boosted')).not.toBeNull();
  });

  it('shows assigned position chips or unassigned warning tag', () => {
    setup(workType, { assignedPositions: ['QA', 'Sales'] });
    flushUsage(1, 1);
    expect(root().querySelectorAll('.position-chip').length).toBe(2);
    expect(root().querySelector('.unassigned-tag')).toBeNull();
    expect(root().textContent).toContain('Vị trí áp dụng (2)');

    TestBed.resetTestingModule();
    setup(workType, { assignedPositions: [] });
    flushUsage(0, 0);
    expect(root().querySelector('.unassigned-tag')?.textContent).toContain('Chưa gán vị trí');
  });

  it('hides edit and status buttons when canManage is false (BM/DM read-only)', () => {
    setup(workType, { canManage: false });
    flushUsage(0, 0);
    expect(root().querySelector('.drawer-footer')).toBeNull();
  });

  it('emits editRequested with openWorksCount when clicking Edit', () => {
    setup(workType, { canManage: true });
    flushUsage(4, 1);
    const emitted: { workType: WorkTypeDetail; openWorksCount: number }[] = [];
    fixture.componentInstance.editRequested.subscribe((val) => emitted.push(val));

    root().querySelector<HTMLButtonElement>('.drawer-footer .button-primary')?.click();
    expect(emitted.length).toBe(1);
    expect(emitted[0].workType.id).toBe('w1');
    expect(emitted[0].openWorksCount).toBe(4);
  });

  it('deactivates after confirmation dialog mentioning open works and emits changed', () => {
    setup(workType, { canManage: true });
    flushUsage(3, 0);
    let changed = 0;
    fixture.componentInstance.changed.subscribe(() => changed++);

    root().querySelector<HTMLElement>('.danger-button')?.click();
    fixture.detectChanges();
    const confirmText = root().querySelector('.confirm-card')?.textContent ?? '';
    expect(confirmText).toContain('WT-T-001');
    expect(confirmText).toContain('3');

    root().querySelector<HTMLElement>('.confirm-actions .button-primary')?.click();
    const patch = http.expectOne(`${environment.apiUrl}/work-types/w1/status`);
    expect(patch.request.method).toBe('PATCH');
    expect(patch.request.body).toEqual({ status: 'INACTIVE' });
    patch.flush({ success: true, status: 200, data: null });
    expect(changed).toBe(1);
  });

  it('does not claim zero open works when usage fails', () => {
    setup();
    const requests = http.match((r) => r.url === worksUrl);
    requests[0].flush({}, { status: 500, statusText: 'Server Error' });
    fixture.detectChanges();
    root().querySelector<HTMLElement>('.danger-button')?.click();
    fixture.detectChanges();
    expect(root().querySelector('.confirm-card')?.textContent).toContain('Không tải được số việc');
    expect(
      root().querySelector<HTMLButtonElement>('.drawer-footer .button-primary')?.disabled,
    ).toBeTrue();
  });

  it('activates an inactive work type and warns if unassigned', () => {
    setup({ ...workType, status: 'INACTIVE' }, { canManage: true, assignedPositions: [] });
    flushUsage(0, 0);
    root().querySelector<HTMLElement>('.danger-button')?.click();
    fixture.detectChanges();
    expect(root().querySelector('.confirm-note')?.textContent).toContain('chưa gán vị trí');

    root().querySelector<HTMLElement>('.confirm-actions .button-primary')?.click();
    const patch = http.expectOne(`${environment.apiUrl}/work-types/w1/status`);
    expect(patch.request.body).toEqual({ status: 'ACTIVE' });
    patch.flush({ success: true, status: 200, data: null });
  });

  it('shows the real error and does not reload when changing the status fails', () => {
    setup(workType, { canManage: true });
    flushUsage(0, 0);
    let changed = 0;
    fixture.componentInstance.changed.subscribe(() => changed++);

    root().querySelector<HTMLElement>('.danger-button')?.click();
    fixture.detectChanges();
    root().querySelector<HTMLElement>('.confirm-actions .button-primary')?.click();
    http
      .expectOne(`${environment.apiUrl}/work-types/w1/status`)
      .flush({ success: false }, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();

    expect(root().querySelector('.action-error')).not.toBeNull();
    expect(changed).toBe(0);
  });

  it('emits closeDrawer when the close button is pressed', () => {
    setup();
    flushUsage(0, 0);
    let closed = 0;
    fixture.componentInstance.closeDrawer.subscribe(() => closed++);
    root().querySelector<HTMLElement>('.close-button')?.click();
    expect(closed).toBe(1);
  });

  it('uses Escape to cancel confirmation before closing the drawer', () => {
    setup();
    flushUsage(0, 0);
    let closed = 0;
    fixture.componentInstance.closeDrawer.subscribe(() => closed++);
    root().querySelector<HTMLElement>('.danger-button')?.click();
    fixture.detectChanges();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    fixture.detectChanges();
    expect(root().querySelector('.confirm-card')).toBeNull();
    expect(closed).toBe(0);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(closed).toBe(1);
  });

  it('renders the Vietnamese labels, then the English ones after the language is switched', () => {
    setup();
    flushUsage(0, 0);
    const i18n = TestBed.inject(I18nService);
    i18n.setLanguage('vi');
    fixture.detectChanges();
    const vi = i18n.localization.workTypes;
    expect(root().querySelector('.info-grid')?.textContent).toContain(vi.usageOpen);
    expect(root().querySelector('.drawer')?.getAttribute('aria-label')).toBe(vi.drawerTitle);

    i18n.setLanguage('en');
    fixture.detectChanges();
    const en = i18n.localization.workTypes;
    expect(en.usageOpen).not.toBe(vi.usageOpen);
    expect(root().querySelector('.info-grid')?.textContent).toContain(en.usageOpen);
    expect(root().querySelector('.drawer')?.getAttribute('aria-label')).toBe(en.drawerTitle);
  });

  it('uses provided openWorksCount immediately without querying /works', () => {
    setup({ ...workType, openWorksCount: 19 }, { canManage: true });
    const reqs = http.match((r) => r.url === worksUrl);
    expect(reqs.length).toBe(1);
    expect(reqs[0].request.params.get('pageSize')).toBe('5');
    const editBtn = root().querySelector<HTMLButtonElement>('.drawer-footer .button-primary');
    expect(editBtn?.disabled).toBeFalse();
    expect(root().querySelector('.info-grid')?.textContent).toContain('19');
  });

  it('emits prev/next navigation from header buttons and arrow keys', () => {
    setup({ ...workType, openWorksCount: 5 }, { canManage: true });
    fixture.componentRef.setInput('hasPrev', true);
    fixture.componentRef.setInput('hasNext', true);
    fixture.detectChanges();
    let prev = 0;
    let next = 0;
    fixture.componentInstance.prevRequested.subscribe(() => prev++);
    fixture.componentInstance.nextRequested.subscribe(() => next++);

    const navBtns = root().querySelectorAll<HTMLButtonElement>('.nav-group .icon-btn');
    navBtns[0].click();
    navBtns[1].click();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp' }));
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown' }));
    expect(prev).toBe(2);
    expect(next).toBe(2);
  });

  it('offers an assign-now shortcut when unassigned and canManage is true', () => {
    setup({ ...workType, openWorksCount: 2 }, { canManage: true, assignedPositions: [] });
    const emitted: { workType: WorkTypeDetail; openWorksCount: number }[] = [];
    fixture.componentInstance.editRequested.subscribe((val) => emitted.push(val));

    const assignBtn = root().querySelector<HTMLButtonElement>('.unassigned-row .link-action');
    expect(assignBtn?.textContent?.trim()).toBe('Gán ngay');
    assignBtn?.click();
    expect(emitted.length).toBe(1);
    expect(emitted[0].openWorksCount).toBe(2);
  });

  it('shows expired KPI tag, hides hint badge, renders nav counter, copies code, and closes multiplier panel on switch', () => {
    setup(
      {
        ...workType,
        productCode: 'LOAN_REFERRAL',
        openWorksCount: 3,
        kpis: [
          { ...workType.kpis[0], multiplier: 1, effectiveTo: '2020-01-01' },
          {
            kpiDefinitionId: 'k2',
            kpiCode: 'KPI-T02',
            kpiName: 'Giải ngân',
            isRequired: false,
            multiplier: 1.5,
            effectiveFrom: '2026-01-01',
            effectiveTo: null,
            unit: 'TK',
            aggregationType: 'SUM',
          },
        ],
      },
      { canManage: true },
    );
    fixture.componentRef.setInput('hasPrev', true);
    fixture.componentRef.setInput('hasNext', true);
    fixture.componentRef.setInput('currentIndex', 2);
    fixture.componentRef.setInput('totalItems', 21);
    fixture.detectChanges();

    expect(root().querySelector('.expired-tag')?.textContent?.trim()).toBe('Hết hiệu lực');
    expect(root().querySelector('.hint-badge')).toBeNull();
    expect(root().querySelector('.nav-counter')?.textContent?.trim()).toBe('2/21');

    root().querySelector<HTMLButtonElement>('.drawer-code.copy-btn')?.click();
    fixture.detectChanges();
    expect(root().querySelector('.copied-tag')?.textContent?.trim()).toBe('✓');

    const proposeBtn = root().querySelector<HTMLButtonElement>('.section-head .link-action');
    expect(proposeBtn?.textContent?.trim()).toBe('Đề xuất hệ số');
    proposeBtn?.click();
    fixture.detectChanges();
    http.expectNone((r) => r.url.includes('/multiplier-requests'));
    expect(root().querySelector('app-work-type-multiplier-panel')).not.toBeNull();

    fixture.componentRef.setInput('workType', {
      ...workType,
      id: 'w2',
      code: 'WT-T-002',
      openWorksCount: 0,
      kpis: [],
    });
    fixture.detectChanges();
    expect(root().querySelector('app-work-type-multiplier-panel')).toBeNull();
    expect(root().querySelector('.section-head .link-action')).toBeNull();
  });
});
