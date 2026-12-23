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
    expect(text).toContain('Không đối soát theo sản phẩm');
  });

  it('shows assigned position chips or unassigned warning tag', () => {
    setup(workType, { assignedPositions: ['QA', 'Sales'] });
    flushUsage(1, 1);
    expect(root().querySelectorAll('.position-chips .ui-chip').length).toBe(2);
    expect(root().querySelector('.unassigned-chip')).toBeNull();

    TestBed.resetTestingModule();
    setup(workType, { assignedPositions: [] });
    flushUsage(0, 0);
    expect(root().querySelector('.unassigned-chip')?.textContent).toContain('Chưa gán vị trí');
  });

  it('hides edit and status buttons when canManage is false (BM/DM read-only)', () => {
    setup(workType, { canManage: false });
    flushUsage(0, 0);
    expect(root().querySelector('.ui-drawer-foot')).toBeNull();
  });

  it('emits editRequested with openWorksCount when clicking Edit', () => {
    setup(workType, { canManage: true });
    flushUsage(4, 1);
    const emitted: { workType: WorkTypeDetail; openWorksCount: number }[] = [];
    fixture.componentInstance.editRequested.subscribe((val) => emitted.push(val));

    root().querySelector<HTMLButtonElement>('.ui-drawer-foot .button-primary')?.click();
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
      root().querySelector<HTMLButtonElement>('.ui-drawer-foot .button-primary')?.disabled,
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
    root().querySelector<HTMLElement>('.ui-drawer-close')?.click();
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
    expect(root().querySelector('.ui-info-grid')?.textContent).toContain(vi.usageOpen);
    expect(root().querySelector('.ui-drawer')?.getAttribute('aria-label')).toBe(vi.drawerTitle);

    i18n.setLanguage('en');
    fixture.detectChanges();
    const en = i18n.localization.workTypes;
    expect(en.usageOpen).not.toBe(vi.usageOpen);
    expect(root().querySelector('.ui-info-grid')?.textContent).toContain(en.usageOpen);
    expect(root().querySelector('.ui-drawer')?.getAttribute('aria-label')).toBe(en.drawerTitle);
  });
});
