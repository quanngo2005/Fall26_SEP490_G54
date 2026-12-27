import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { environment } from '../../../environments/environment';
import { JobPositionSummary } from '../../core/job-position.models';
import { KpiOption, WorkTypeDetail } from '../../core/work-type.models';
import {
  WorkTypeCreatedResult,
  WorkTypeFormDialogComponent,
} from './work-type-form-dialog.component';

const kpis: KpiOption[] = [
  { id: 'k1', code: 'HDV', name: 'Huy động vốn', unit: 'tỷ VND' },
  { id: 'k2', code: 'KH_MOI', name: 'Khách hàng mới', unit: 'khách hàng' },
];

const positions: JobPositionSummary[] = [
  {
    id: 'p1',
    code: 'QA',
    title: 'Kiểm soát chất lượng',
    description: null,
    employeeCount: 3,
    evaluationProfileId: null,
    evaluationProfileName: null,
    workTypeCount: 1,
    kpiItems: [],
    lastSyncAt: '2026-10-01T00:00:00+07:00',
    status: 'ACTIVE',
  },
  {
    id: 'p2',
    code: 'SALES',
    title: 'Chuyên viên Kinh doanh',
    description: null,
    employeeCount: 5,
    evaluationProfileId: null,
    evaluationProfileName: null,
    workTypeCount: 2,
    kpiItems: [],
    lastSyncAt: '2026-10-01T00:00:00+07:00',
    status: 'ACTIVE',
  },
];

const existingWorkType: WorkTypeDetail = {
  id: 'w-existing',
  code: 'HUY_DONG',
  name: 'Huy động tiền gửi',
  description: null,
  productCode: 'PROD-1',
  status: 'ACTIVE',
  createdAt: '2026-10-01T00:00:00+07:00',
  kpis: [],
};

describe('WorkTypeFormDialogComponent', () => {
  function setup(opts: { preselectedPositionId?: string } = {}) {
    TestBed.configureTestingModule({
      imports: [WorkTypeFormDialogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(WorkTypeFormDialogComponent);
    fixture.componentRef.setInput('kpiOptions', kpis);
    fixture.componentRef.setInput('positions', positions);
    fixture.componentRef.setInput('existingWorkTypes', [existingWorkType]);
    if (opts.preselectedPositionId) {
      fixture.componentRef.setInput('preselectedPositionId', opts.preselectedPositionId);
    }
    fixture.detectChanges();
    return { http, fixture, root: fixture.nativeElement as HTMLElement };
  }

  function setInputValue(el: HTMLInputElement | HTMLSelectElement, value: string) {
    el.value = value;
    el.dispatchEvent(new Event(el.tagName === 'SELECT' ? 'change' : 'input'));
  }

  it('validates step 1 fields before advancing and shows warning dot on step tab', () => {
    const { fixture, root } = setup();
    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();

    expect(root.querySelectorAll('.field-error').length).toBe(2);
    expect(root.querySelector('.step-tab.has-error .step-error-dot')).not.toBeNull();
    expect(root.querySelector('#wt-code')).not.toBeNull();
  });

  it('allows repeated KPIs for different intervals and validates overlapping rows', () => {
    const { fixture, root } = setup();
    setInputValue(root.querySelector<HTMLInputElement>('#wt-code')!, 'NEW_WT');
    setInputValue(root.querySelector<HTMLInputElement>('#wt-name')!, 'Loại việc mới');
    fixture.detectChanges();

    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();

    expect(root.querySelector('.empty-kpi-box')?.textContent).toContain('không tính điểm');

    root.querySelector<HTMLButtonElement>('.add-kpi-btn')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.add-kpi-btn')?.click();
    fixture.detectChanges();

    const selects = root.querySelectorAll<HTMLSelectElement>('.kpi-cell-select select');
    setInputValue(selects[0], 'k1');
    fixture.detectChanges();

    const row2Options = Array.from(selects[1].options).map((o) => o.value);
    expect(row2Options).toContain('k1');
    expect(row2Options).toContain('k2');
    setInputValue(selects[1], 'k1');

    const multInput = root.querySelector<HTMLInputElement>('#wt-mult-0')!;
    setInputValue(multInput, '15');
    fixture.detectChanges();

    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();

    expect(root.querySelectorAll('.kpi-row-errors .field-error').length).toBeGreaterThan(0);
    expect(root.querySelectorAll('.step-tab.has-error').length).toBe(1);
  });

  it('preselects the active position tab, creates work type and assigns positions sequentially', () => {
    const { http, fixture, root } = setup({ preselectedPositionId: 'p1' });
    const createdEvents: WorkTypeCreatedResult[] = [];
    fixture.componentInstance.created.subscribe((res) => createdEvents.push(res));

    setInputValue(root.querySelector<HTMLInputElement>('#wt-code')!, 'WT_TEST');
    setInputValue(root.querySelector<HTMLInputElement>('#wt-name')!, 'Kiểm thử');
    fixture.detectChanges();

    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();

    const checkboxes = root.querySelectorAll<HTMLInputElement>('.position-checkbox input');
    expect(checkboxes[0].checked).toBeTrue();
    expect(checkboxes[1].checked).toBeFalse();
    expect(root.querySelector('.summary-card')?.textContent).toContain('Kiểm soát chất lượng');

    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();

    const postWt = http.expectOne(`${environment.apiUrl}/work-types`);
    expect(postWt.request.method).toBe('POST');
    postWt.flush({
      success: true,
      status: 201,
      data: { ...existingWorkType, id: 'w-new', code: 'WT_TEST', name: 'Kiểm thử' },
    });

    const postPos = http.expectOne(`${environment.apiUrl}/work-types/w-new/positions/p1`);
    expect(postPos.request.method).toBe('POST');
    expect(postPos.request.body).toBeNull();
    postPos.flush({ success: true, status: 201, data: { id: 'p1' } });

    expect(createdEvents.length).toBe(1);
    expect(createdEvents[0].workType.id).toBe('w-new');
    expect(createdEvents[0].assignedPositionIds).toEqual(['p1']);
  });

  it('returns to step 1 on 409 conflict with inline error and open link', () => {
    const { http, fixture, root } = setup();
    const openedIds: string[] = [];
    fixture.componentInstance.openExisting.subscribe((id) => openedIds.push(id));

    setInputValue(root.querySelector<HTMLInputElement>('#wt-code')!, 'HUY_DONG');
    setInputValue(root.querySelector<HTMLInputElement>('#wt-name')!, 'Trùng mã');
    fixture.detectChanges();

    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();

    http.expectOne(`${environment.apiUrl}/work-types`).flush(
      {
        success: false,
        status: 409,
        errorCode: 'CONFLICT',
        message: "Mã 'HUY_DONG' đã tồn tại.",
      },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();

    expect(root.querySelector('#wt-code')).not.toBeNull();
    expect(root.querySelector('.field-error')?.textContent).toContain('HUY_DONG');
    root.querySelector<HTMLButtonElement>('.inline-open-link')?.click();
    expect(openedIds).toEqual(['w-existing']);
  });

  it('shows partial save state when position assignment fails and supports retry', () => {
    const { http, fixture, root } = setup({ preselectedPositionId: 'p1' });
    const createdEvents: WorkTypeCreatedResult[] = [];
    fixture.componentInstance.created.subscribe((res) => createdEvents.push(res));

    setInputValue(root.querySelector<HTMLInputElement>('#wt-code')!, 'WT_PARTIAL');
    setInputValue(root.querySelector<HTMLInputElement>('#wt-name')!, 'Lưu một phần');
    fixture.detectChanges();

    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.footer-right .button-primary')?.click();
    fixture.detectChanges();

    http.expectOne(`${environment.apiUrl}/work-types`).flush({
      success: true,
      status: 201,
      data: { ...existingWorkType, id: 'w-part', code: 'WT_PARTIAL' },
    });

    http
      .expectOne(`${environment.apiUrl}/work-types/w-part/positions/p1`)
      .flush(
        { success: false, status: 500, traceId: 'TRACE-999' },
        { status: 500, statusText: 'Server Error' },
      );
    fixture.detectChanges();

    const partialBox = root.querySelector('.partial-box');
    expect(partialBox?.textContent).toContain('WT_PARTIAL');
    expect(partialBox?.textContent).toContain('Kiểm soát chất lượng');
    expect(partialBox?.textContent).toContain('TRACE-999');

    root.querySelector<HTMLButtonElement>('.work-type-footer .button-primary')?.click();
    const retryReq = http.expectOne(`${environment.apiUrl}/work-types/w-part/positions/p1`);
    retryReq.flush({ success: true, status: 201, data: { id: 'p1' } });

    expect(createdEvents.length).toBe(1);
    expect(createdEvents[0].assignedPositionIds).toEqual(['p1']);
  });

  it('asks for discard confirmation when closing a dirty form', () => {
    const { fixture, root } = setup();
    let dismissedCount = 0;
    fixture.componentInstance.dismissed.subscribe(() => dismissedCount++);

    setInputValue(root.querySelector<HTMLInputElement>('#wt-code')!, 'DIRTY');
    fixture.detectChanges();

    root.querySelector<HTMLButtonElement>('.modal-close')?.click();
    fixture.detectChanges();

    expect(root.querySelector('.discard-overlay')).not.toBeNull();
    expect(dismissedCount).toBe(0);

    root.querySelector<HTMLButtonElement>('.discard-actions .button-secondary')?.click();
    fixture.detectChanges();
    expect(root.querySelector('.discard-overlay')).toBeNull();

    root.querySelector<HTMLButtonElement>('.modal-close')?.click();
    fixture.detectChanges();
    root.querySelector<HTMLButtonElement>('.discard-actions .button-danger')?.click();
    expect(dismissedCount).toBe(1);
  });

  it('opens in edit mode as a single scrolling page, locks code when openWorks > 0, highlights changes and syncs position diffs', () => {
    TestBed.configureTestingModule({
      imports: [WorkTypeFormDialogComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(WorkTypeFormDialogComponent);
    const editDetail: WorkTypeDetail = {
      id: 'w-edit',
      code: 'WT_EDIT',
      name: 'Loại việc cũ',
      description: null,
      productCode: null,
      status: 'ACTIVE',
      createdAt: '2026-10-01T00:00:00+07:00',
      kpis: [
        {
          kpiDefinitionId: 'k1',
          kpiCode: 'HDV',
          kpiName: 'Huy động vốn',
          isRequired: true,
          multiplier: 1.25,
          effectiveFrom: '2026-01-01',
          effectiveTo: null,
          unit: 'TK',
          aggregationType: 'SUM',
        },
      ],
    };

    fixture.componentRef.setInput('kpiOptions', kpis);
    fixture.componentRef.setInput('positions', positions);
    fixture.componentRef.setInput('editingWorkType', editDetail);
    fixture.componentRef.setInput('initialPositionIds', ['p1']);
    fixture.componentRef.setInput('openWorksCount', 3);
    fixture.detectChanges();

    http.expectOne(`${environment.apiUrl}/work-types/w-edit`).flush({
      success: true,
      data: editDetail,
    });
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('.stepper')).toBeNull();
    expect(root.querySelector('.edit-open-banner')?.textContent).toContain('3');
    const codeInput = root.querySelector<HTMLInputElement>('#wt-code')!;
    expect(codeInput.disabled).toBeTrue();

    const saveBtn = root.querySelector<HTMLButtonElement>('.footer-right .button-primary')!;
    expect(saveBtn.disabled).toBeTrue();

    setInputValue(root.querySelector<HTMLInputElement>('#wt-mult-0')!, '2');
    const posCheckboxes = root.querySelectorAll<HTMLInputElement>('.position-checkbox input');
    posCheckboxes[0].click();
    posCheckboxes[1].click();
    fixture.detectChanges();

    expect(saveBtn.disabled).toBeFalse();
    const changesText = root.querySelector('.changes-box')?.textContent ?? '';
    expect(changesText).toContain('1.25');
    expect(changesText).toContain('2');

    const updatedEvents: WorkTypeCreatedResult[] = [];
    fixture.componentInstance.updated.subscribe((res) => updatedEvents.push(res));

    saveBtn.click();
    fixture.detectChanges();

    const putReq = http.expectOne(`${environment.apiUrl}/work-types/w-edit`);
    expect(putReq.request.method).toBe('PUT');
    expect(putReq.request.body.kpis[0].multiplier).toBe(2);
    putReq.flush({ success: true, status: 200, data: editDetail });

    const unassignReq = http.expectOne(`${environment.apiUrl}/work-types/w-edit/positions/p1`);
    expect(unassignReq.request.method).toBe('DELETE');
    unassignReq.flush({ success: true, status: 200, data: { id: 'p1' } });

    const assignReq = http.expectOne(`${environment.apiUrl}/work-types/w-edit/positions/p2`);
    expect(assignReq.request.method).toBe('POST');
    assignReq.flush({ success: true, status: 201, data: { id: 'p2' } });

    expect(updatedEvents.length).toBe(1);
    expect(updatedEvents[0].assignedPositionIds).toEqual(['p2']);
  });

  it('renders form labels, section titles, and KPI table header without forced uppercase', () => {
    const { fixture } = setup();
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const label = root.querySelector('label[for="wt-code"]');
    expect(label).not.toBeNull();
    expect(getComputedStyle(label!).textTransform).toBe('none');
  });
});
