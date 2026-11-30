import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter, Router } from '@angular/router';
import { Subject, of } from 'rxjs';
import { environment } from '../../../environments/environment';
import { EmployeeService } from '../../core/employee.service';
import { EvaluationService } from '../../core/evaluation.service';
import { I18nService } from '../../core/i18n/i18n.service';
import { KpiDefinition } from '../../core/kpi-definition.models';
import { KpiDefinitionService } from '../../core/kpi-definition.service';
import { TargetAssignment } from '../../core/target-assignment.models';
import { TargetAssignmentService } from '../../core/target-assignment.service';
import { HeaderComponent, SidebarComponent } from '../../shared/layout';
import {
  EmployeeAllocation,
  SuggestionEngineKpiResult,
  SuggestionEngineResponse,
} from '../../core/target-allocation.models';
import { TargetAllocationComponent } from './target-allocation.component';

// Swap the real HeaderComponent/SidebarComponent for empty stubs so this spec only renders the screen under test.
@Component({ selector: 'app-header', standalone: true, template: '' })
class HeaderStub {}

@Component({ selector: 'app-sidebar', standalone: true, template: '' })
class SidebarStub {}

const paged = <T>(items: T[]) => ({ items, totalCount: items.length, page: 1, pageSize: 100 });

const kpi = (overrides: Partial<KpiDefinition> = {}): KpiDefinition => ({
  id: 'k1',
  kpiGroupId: 'g1',
  kpiGroupName: 'Huy động vốn',
  code: 'KPI_NFI',
  name: 'Tiền gửi - giới thiệu',
  description: null,
  formula: null,
  unit: 'tr VND',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  maxAchievementPercent: null,
  status: 'ACTIVE',
  updatedAt: '2027-01-01T00:00:00Z',
  rejectReason: null,
  requestNote: null,
  creditRole: 'PROCESSOR',
  dataSource: 'TRANSACTION',
  productName: null,
  baselineValue: null,
  jobPositions: [],
  effectiveFrom: null,
  effectiveTo: null,
  submittedAt: null,
  ...overrides,
});

const matchedRow = (overrides: Partial<EmployeeAllocation> = {}): EmployeeAllocation => ({
  deptYearId: 'dy1',
  kpiId: 'k1',
  kpiName: 'Tiền gửi - giới thiệu',
  unit: 'tr VND',
  departmentId: 'd1',
  departmentName: 'Phòng KHCN',
  departmentStatus: 'ACTIVE',
  status: 'DRAFT',
  department: { year: 100, q1: 25, q2: 25, q3: 25, q4: 25 },
  employees: [
    {
      employeeId: 'e1',
      employeeName: 'Nguyễn Văn A',
      jobPositionName: 'Sales Officer',
      year: 100,
      q1: 25,
      q2: 25,
      q3: 25,
      q4: 25,
      previousYear: 90,
      previousYearActual: 92,
      matched: true,
    },
  ],
  totals: { year: 100, q1: 25, q2: 25, q3: 25, q4: 25 },
  remaining: { year: 0, q1: 0, q2: 0, q3: 0, q4: 0 },
  lockedEmployees: [],
  ...overrides,
});

const deptYearAssignment: TargetAssignment = {
  id: 'dy1',
  kpiDefinitionId: 'k1',
  evaluationPeriodId: 'y2027',
  departmentId: 'd1',
  employeeId: null,
  parentAssignmentId: null,
  targetValue: 100,
  status: 'ACTIVE',
  updatedAt: '2027-01-01T00:00:00Z',
  feedbackStatus: null,
  feedbackAt: null,
};

describe('TargetAllocationComponent (W10/W11)', () => {
  const assignmentsUrl = `${environment.apiUrl}/target-assignments`;
  const autosaveKey = 'ta-v3-dm-draft:d1:2027';
  let http: HttpTestingController;
  let targetApi: jasmine.SpyObj<TargetAssignmentService>;

  function flushAllocations(rows: EmployeeAllocation[], anchorId = 'dy1'): void {
    http
      .expectOne({ method: 'GET', url: `${assignmentsUrl}/${anchorId}/employee-allocations` })
      .flush({ success: true, data: rows });
  }

  afterEach(() => {
    http.verify();
    localStorage.removeItem(autosaveKey);
  });

  async function render(
    row: EmployeeAllocation = matchedRow(),
    otherRows: EmployeeAllocation[] = [],
    assignment: TargetAssignment = deptYearAssignment,
    initialYear = 2027,
  ): Promise<ComponentFixture<TargetAllocationComponent>> {
    targetApi = jasmine.createSpyObj<TargetAssignmentService>('TargetAssignmentService', ['list']);
    targetApi.list.and.returnValue(of([assignment]));

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: { queryParamMap: convertToParamMap({ year: String(initialYear) }) },
          },
        },
        { provide: TargetAssignmentService, useValue: targetApi },
        {
          provide: EvaluationService,
          useValue: {
            periods: () =>
              of([
                { id: 'y2026', periodType: 'YEAR', startDate: '2026-01-01', endDate: '2026-12-31' },
                { id: 'y2027', periodType: 'YEAR', startDate: '2027-01-01', endDate: '2027-12-31' },
              ]),
          },
        },
        { provide: KpiDefinitionService, useValue: { list: () => of(paged([kpi()])) } },
        {
          provide: EmployeeService,
          useValue: {
            me: () => of({ id: 'e-me', departmentId: 'd1', departmentName: 'Phòng KHCN' }),
          },
        },
      ],
    }).overrideComponent(TargetAllocationComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).currentLanguage.set('vi');

    const fixture = TestBed.createComponent(TargetAllocationComponent);
    fixture.detectChanges();
    flushAllocations([row, ...otherRows], assignment.id);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  /* eslint-disable @typescript-eslint/no-explicit-any */
  const protectedApi = (fixture: ComponentFixture<TargetAllocationComponent>) =>
    fixture.componentInstance as any;
  /* eslint-enable @typescript-eslint/no-explicit-any */

  function changeYear(fixture: ComponentFixture<TargetAllocationComponent>, year: number): void {
    const page: HTMLElement = fixture.nativeElement;
    const select = page.querySelector<HTMLSelectElement>('select')!;
    const option = [...select.options].find((item) => item.textContent?.includes(String(year)))!;
    select.value = option.value;
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  function expandKpiGroups(fixture: ComponentFixture<TargetAllocationComponent>): HTMLElement {
    const page: HTMLElement = fixture.nativeElement;
    fixture.detectChanges();
    for (const button of page.querySelectorAll<HTMLButtonElement>(
      '.group-toggle[aria-expanded="false"]',
    )) {
      button.click();
      fixture.detectChanges();
    }
    return page;
  }

  function editGridCell(
    fixture: ComponentFixture<TargetAllocationComponent>,
    value: number,
  ): HTMLElement {
    const page = expandKpiGroups(fixture);
    const input = page.querySelector<HTMLInputElement>('.employee-cell .cell-input')!;
    input.value = String(value);
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new Event('blur'));
    fixture.detectChanges();
    return page;
  }

  const suggestedValues = { year: 96, q1: 24, q2: 24, q3: 24, q4: 24 };
  const warning = 'Tổng gợi ý của quý chưa khớp.';

  function previewSuggestion(
    fixture: ComponentFixture<TargetAllocationComponent>,
    result: Partial<SuggestionEngineKpiResult> = {},
  ): HTMLElement {
    const page = expandKpiGroups(fixture);
    const component = protectedApi(fixture);
    component.createSuggestion({
      basis: 'TARGET_LAST_YEAR',
      scope: 'GROUP',
      employeeScope: 'ALL',
      periodScope: 'YEAR_AND_QUARTERS',
      applyMode: 'OVERWRITE_UNLOCKED',
      rounding: {
        moneyStep: 10_000_000,
        countStep: 1,
        mode: 'NEAREST',
        remainderMethod: 'LARGEST_REMAINDER',
        bufferUnitId: null,
      },
    });
    const suggestion: SuggestionEngineResponse = {
      tier: 3,
      basis: 'TARGET_LAST_YEAR',
      overwrite: 'UNLOCKED',
      warnings: [],
      kpis: [
        {
          kpiId: 'k1',
          kpiCode: 'KPI_NFI',
          kpiName: 'Tiền gửi - giới thiệu',
          unit: 'tr VND',
          aggregationType: 'SUM',
          cells: [
            {
              unitId: 'e1',
              unitName: 'Nguyễn Văn A',
              ...suggestedValues,
              usedFallbackAverage: false,
              overwritten: true,
              locked: false,
              lockReason: null,
            },
          ],
          lockedUnits: [],
          total: 96,
          sumMatches: false,
          disabledReason: null,
          warnings: [warning],
          ...result,
        },
      ],
    };
    http
      .expectOne({ method: 'POST', url: `${environment.apiUrl}/target-suggestions/2027` })
      .flush({ success: true, data: suggestion });
    fixture.detectChanges();
    return page;
  }

  function storeDraft(values = { k1: { e1: suggestedValues } }): void {
    localStorage.setItem(
      autosaveKey,
      JSON.stringify({ savedAt: new Date(2027, 0, 1, 9, 5).toISOString(), values }),
    );
  }

  it('previews without writing storage and locks both save actions until undo', async () => {
    const fixture = await render();
    const page = editGridCell(fixture, 92);
    const stored = localStorage.getItem(autosaveKey);
    expect(stored).not.toBeNull();
    const write = spyOn(Storage.prototype, 'setItem').and.callThrough();
    jasmine.clock().install();
    try {
      previewSuggestion(fixture);
      jasmine.clock().tick(1000);
    } finally {
      jasmine.clock().uninstall();
    }
    page.querySelector<HTMLButtonElement>('.employee-head')!.click();
    fixture.detectChanges();

    expect(page.querySelector('.employee-cell .is-suggested')).not.toBeNull();
    expect(page.querySelector<HTMLInputElement>('.employee-cell input')?.value).toBe('96');
    expect(write).not.toHaveBeenCalled();
    expect(localStorage.getItem(autosaveKey)).toBe(stored);
    expect(
      page.querySelector<HTMLButtonElement>('.alloc-footer .button-secondary')?.disabled,
    ).toBeTrue();
    expect(
      page.querySelector<HTMLButtonElement>('.drawer-footer-actions .button-primary')?.disabled,
    ).toBeTrue();
    const component = protectedApi(fixture);
    component.saveDraft();
    component.saveEmployee();
    http.expectNone({ method: 'PUT', url: `${assignmentsUrl}/dy1/employee-allocation` });

    page.querySelectorAll<HTMLButtonElement>('.banner-actions .button-secondary')[1].click();
    fixture.detectChanges();
    expect(page.querySelector<HTMLInputElement>('.employee-cell input')?.value).toBe('92');
    expect(
      page.querySelector<HTMLButtonElement>('.alloc-footer .button-secondary')?.disabled,
    ).toBeFalse();
    expect(
      page.querySelector<HTMLButtonElement>('.drawer-footer-actions .button-primary')?.disabled,
    ).toBeFalse();
    expect(localStorage.getItem(autosaveKey)).toBe(stored);
  });

  it('writes a timestamped change and shows the notice, warning and marker after applying', async () => {
    const fixture = await render();
    const page = previewSuggestion(fixture);
    expect(localStorage.getItem(autosaveKey)).toBeNull();
    page.querySelector<HTMLButtonElement>('.banner-actions .button-primary')!.click();
    expandKpiGroups(fixture);

    expect(JSON.parse(localStorage.getItem(autosaveKey)!)).toEqual({
      savedAt: jasmine.any(String),
      values: { k1: { e1: suggestedValues } },
    });
    expect(page.querySelector('app-suggestion-preview-banner')).toBeNull();
    expect(page.querySelector('.applied-notice [role="status"]')?.textContent).toBe(
      'Đã áp dụng 1 ô trong 1 KPI · chưa lưu',
    );
    expect(page.querySelector('.suggest-warning')?.textContent).toContain(warning);
    expect(page.querySelector('.employee-cell .is-unsaved')).not.toBeNull();

    TestBed.inject(I18nService).currentLanguage.set('en');
    fixture.detectChanges();
    expect(page.querySelector('.applied-notice [role="status"]')?.textContent).toBe(
      'Applied 1 cells across 1 KPIs · unsaved',
    );
    expect(page.querySelector('.unsaved-legend')?.textContent).toContain('Unsaved value');
    expect(page.querySelector('.suggest-warning')?.textContent).toContain(warning);
  });

  it('restores editable values, skips active KPIs, and displays the draft time in both languages', async () => {
    localStorage.setItem(
      autosaveKey,
      JSON.stringify({
        savedAt: new Date(2027, 0, 1, 9, 5).toISOString(),
        values: { k1: { e1: suggestedValues }, k2: { e1: suggestedValues } },
      }),
    );
    const fixture = await render(matchedRow(), [matchedRow({ kpiId: 'k2', status: 'ACTIVE' })]);
    const page = expandKpiGroups(fixture);
    expect(protectedApi(fixture).cellYear('k2', 'e1')).toBe(100);
    expect(page.querySelector<HTMLInputElement>('.employee-cell input')?.value).toBe('96');
    expect(page.querySelector('.draft-notice [role="status"]')?.textContent).toBe(
      'Đang hiển thị bản nháp chưa lưu trên máy này (lúc 09:05)',
    );
    TestBed.inject(I18nService).currentLanguage.set('en');
    fixture.detectChanges();
    expect(page.querySelector('.draft-notice [role="status"]')?.textContent).toBe(
      'Showing the unsaved draft on this device (at 09:05)',
    );
    expect(page.querySelector('.draft-notice button:last-child')?.textContent).toContain(
      'Discard draft',
    );
  });

  it('discards the restored draft, reloads the server values and removes the marker', async () => {
    storeDraft();
    const fixture = await render();
    const page = expandKpiGroups(fixture);
    page.querySelector<HTMLButtonElement>('.draft-notice button:last-child')!.click();
    expect(localStorage.getItem(autosaveKey)).toBeNull();
    flushAllocations([matchedRow()]);
    expandKpiGroups(fixture);
    expect(page.querySelector('.draft-notice')).toBeNull();
    expect(page.querySelector('.employee-cell .is-unsaved')).toBeNull();
    expect(page.querySelector<HTMLInputElement>('.employee-cell input')?.value).toBe('100');
  });

  it('saves from the restore banner via plan 02 and removes the storage key', async () => {
    storeDraft();
    const fixture = await render();
    const page = expandKpiGroups(fixture);
    page.querySelector<HTMLButtonElement>('.draft-notice button')!.click();
    const saved = matchedRow({ employees: [{ ...matchedRow().employees[0], ...suggestedValues }] });
    http
      .expectOne({ method: 'PUT', url: `${assignmentsUrl}/dy1/employee-allocation` })
      .flush({ success: true, data: saved });
    expect(localStorage.getItem(autosaveKey)).toBeNull();
    flushAllocations([saved]);
    expandKpiGroups(fixture);
    expect(page.querySelector('.draft-notice')).toBeNull();
    expect(page.querySelector('.employee-cell .is-unsaved')).toBeNull();
    expect(page.querySelector<HTMLInputElement>('.employee-cell input')?.value).toBe('96');
  });

  it('removes legacy drafts without restoring their values', async () => {
    localStorage.setItem(autosaveKey, JSON.stringify({ k1: { e1: suggestedValues } }));
    const fixture = await render();
    const page = expandKpiGroups(fixture);
    expect(localStorage.getItem(autosaveKey)).toBeNull();
    expect(page.querySelector('.draft-notice')).toBeNull();
    expect(page.querySelector<HTMLInputElement>('.employee-cell input')?.value).toBe('100');
  });

  it('loads the department-year anchor and the bulk employee-allocation grid', async () => {
    const fixture = await render();
    expect(targetApi.list).toHaveBeenCalledWith({
      departmentId: 'd1',
      evaluationPeriodId: 'y2027',
    });
    expect(protectedApi(fixture).rows().length).toBe(1);
  });

  it('loads 2027 from the native year dropdown and ignores the previous year response', async () => {
    const previousYear = { ...deptYearAssignment, id: 'dy2026', evaluationPeriodId: 'y2026' };
    const fixture = await render(
      matchedRow({ deptYearId: previousYear.id }),
      [],
      previousYear,
      2026,
    );
    const navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    const page: HTMLElement = fixture.nativeElement;
    targetApi.list.and.callFake(({ evaluationPeriodId } = {}) =>
      of(evaluationPeriodId === 'y2027' ? [previousYear, deptYearAssignment] : [previousYear]),
    );

    changeYear(fixture, 2027);
    expect(navigate).toHaveBeenCalledWith([], {
      queryParams: { year: 2027 },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
    expect(targetApi.list).toHaveBeenCalledWith({
      departmentId: 'd1',
      evaluationPeriodId: 'y2027',
    });
    expect(page.querySelector<HTMLElement>('main')?.getAttribute('aria-busy')).toBe('true');
    expect(page.querySelector('.state-card .spinner')).not.toBeNull();
    const obsolete = http.expectOne(`${assignmentsUrl}/dy1/employee-allocations`);

    changeYear(fixture, 2026);
    expect(obsolete.cancelled).toBeTrue();
    const pending2026 = http.expectOne(`${assignmentsUrl}/dy2026/employee-allocations`);

    changeYear(fixture, 2027);
    expect(pending2026.cancelled).toBeTrue();
    const rows2027 = Array.from({ length: 15 }, (_, index) =>
      matchedRow({ kpiId: `y2027-kpi-${index}` }),
    );
    flushAllocations(rows2027);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(protectedApi(fixture).rows()).toEqual(rows2027);
    expect(page.querySelector<HTMLElement>('main')?.getAttribute('aria-busy')).toBe('false');
    expect(page.querySelector('.state-card')).toBeNull();
  });

  it('shows the empty state only after the selected year assignments have loaded', async () => {
    const fixture = await render();
    spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    const pending = new Subject<TargetAssignment[]>();
    targetApi.list.and.returnValue(pending);
    const page: HTMLElement = fixture.nativeElement;
    const emptyText = TestBed.inject(I18nService).translate('targetDm.noPublishedTier2');

    changeYear(fixture, 2026);
    expect(page.querySelector('.state-card .spinner')).not.toBeNull();
    expect(page.querySelector('.state-card')?.textContent).not.toContain(emptyText);

    pending.next([]);
    pending.complete();
    fixture.detectChanges();
    expect(page.querySelector('.state-card .spinner')).toBeNull();
    expect(page.querySelector('.state-card')?.textContent).toContain(emptyText);
  });

  it('can publish once the only KPI is fully matched in all 5 periods', async () => {
    const fixture = await render();
    expect(protectedApi(fixture).canPublish()).toBeTrue();
  });

  it('edits only a KPI with an active department and draft employee allocations', async () => {
    const fixture = await render(
      matchedRow({
        kpiId: 'k2',
        kpiName: 'Chỉ tiêu phòng nháp',
        departmentStatus: 'DRAFT',
        department: { year: 200, q1: 50, q2: 50, q3: 50, q4: 50 },
      }),
      [matchedRow(), matchedRow({ kpiId: 'k3', kpiName: 'Chỉ tiêu đã công bố', status: 'ACTIVE' })],
    );
    const page = expandKpiGroups(fixture);
    const component = protectedApi(fixture);
    const rows = [...page.querySelectorAll('tr')];
    expect(
      rows.find((row) => row.textContent?.includes('Chỉ tiêu phòng nháp'))?.textContent,
    ).toContain('Phòng chưa phát hành');
    expect(page.querySelectorAll('.employee-cell .cell-input').length).toBe(1);
    expect(component.cellState('k2', 'e1')).toBe('LOCKED');
    expect(component.cellState('k3', 'e1')).toBe('LOCKED');
    expect(component.canPublish()).toBeTrue();
    expect(page.querySelector('.draft-badge')?.textContent).toContain('Nháp');

    component.openEmployee('e1');
    fixture.detectChanges();
    expect(page.querySelectorAll('.drawer-table .cell-input').length).toBe(4);
  });

  it('shows Published once all active department KPIs have published employee allocations', async () => {
    const fixture = await render(matchedRow({ kpiId: 'k2', departmentStatus: 'DRAFT' }), [
      matchedRow({ status: 'ACTIVE' }),
    ]);
    const page = expandKpiGroups(fixture);
    expect(page.querySelector('.draft-badge')?.textContent).toContain('Đã công bố');
    expect(page.querySelectorAll('.employee-cell .cell-input').length).toBe(0);
    expect(protectedApi(fixture).canPublish()).toBeFalse();
  });

  it('loads a read-only grid when the year only has draft department KPIs', async () => {
    const fixture = await render(matchedRow({ departmentStatus: 'DRAFT' }), [], {
      ...deptYearAssignment,
      status: 'DRAFT',
    });
    const page = expandKpiGroups(fixture);
    expect(page.querySelector('.draft-badge')?.textContent).toContain('Nháp');
    expect(page.querySelectorAll('.employee-cell .cell-input').length).toBe(0);
    expect(protectedApi(fixture).canPublish()).toBeFalse();
  });

  it('cannot publish while a KPI is short of the department target', async () => {
    // `canPublish`/`kpiMatched` recompute Σemployees vs. department straight from the draft, not
    // from `remaining` — so the employee split itself must fall short of the department target.
    const fixture = await render(
      matchedRow({
        employees: [
          {
            employeeId: 'e1',
            employeeName: 'Nguyễn Văn A',
            jobPositionName: 'Sales Officer',
            year: 90,
            q1: 25,
            q2: 25,
            q3: 25,
            q4: 15,
            previousYear: 90,
            previousYearActual: 92,
            matched: false,
          },
        ],
        remaining: { year: 10, q1: 0, q2: 0, q3: 0, q4: 10 },
      }),
    );
    expect(protectedApi(fixture).canPublish()).toBeFalse();
  });

  it('editing a year cell spreads the value over Q1-Q4 by the department quarter shape', async () => {
    const fixture = await render();
    const component = protectedApi(fixture);
    component.editYear('k1', 'e1', 80);
    const cell = component.draft()['k1']['e1'];
    expect(cell.year).toBe(80);
    expect(cell.q1 + cell.q2 + cell.q3 + cell.q4).toBe(80);
  });

  it('publish() calls the Phase-3 publish-employees endpoint with the anchor id', async () => {
    const fixture = await render();
    storeDraft();
    protectedApi(fixture).publish();
    http.expectOne({ method: 'POST', url: `${assignmentsUrl}/dy1/publish-employees` }).flush({
      success: true,
      data: {
        publishedAt: '2027-01-01T00:00:00Z',
        departmentId: 'd1',
        year: 2027,
        employeeYearCount: 1,
        employeeQuarterCount: 4,
      },
    });
    expect(localStorage.getItem(autosaveKey)).toBeNull();
    flushAllocations([matchedRow({ status: 'ACTIVE' })]);
  });

  it('saves just the edited KPI with all its employees and enables Publish after a matched reload', async () => {
    const row = matchedRow();
    const secondEmployee = {
      ...row.employees[0],
      employeeId: 'e2',
      employeeName: 'Trần Thị B',
      year: 20,
      q1: 5,
      q2: 5,
      q3: 5,
      q4: 5,
    };
    const saved = matchedRow({
      employees: [
        { ...row.employees[0], year: 80, q1: 20, q2: 20, q3: 20, q4: 20 },
        secondEmployee,
      ],
    });
    const unsaved = matchedRow({
      employees: [
        { ...saved.employees[0], year: 76, q1: 19, q2: 19, q3: 19, q4: 19 },
        secondEmployee,
      ],
    });
    const other = matchedRow({ kpiId: 'k2', deptYearId: 'dy2', kpiName: 'KPI khác' });
    const fixture = await render(unsaved, [other]);
    const page = editGridCell(fixture, 80);
    const save = page.querySelector<HTMLButtonElement>('.alloc-footer .button-secondary')!;
    const publish = page.querySelector<HTMLButtonElement>('.alloc-footer .button-primary')!;

    expect(save.disabled).toBeFalse();
    expect(publish.disabled).toBeTrue();
    expect(page.querySelector('.publish-hint')?.textContent).toContain('Còn thay đổi chưa lưu');
    protectedApi(fixture).publish();
    http.expectNone({ method: 'POST', url: `${assignmentsUrl}/dy1/publish-employees` });

    localStorage.setItem(autosaveKey, JSON.stringify(protectedApi(fixture).draft()));
    save.click();
    fixture.detectChanges();
    expect(save.disabled).toBeTrue();
    const put = http.expectOne({ method: 'PUT', url: `${assignmentsUrl}/dy1/employee-allocation` });
    http.expectNone({ method: 'PUT', url: `${assignmentsUrl}/dy2/employee-allocation` });
    expect(put.request.body).toEqual({
      employees: [
        { employeeId: 'e1', year: 80, q1: 20, q2: 20, q3: 20, q4: 20 },
        { employeeId: 'e2', year: 20, q1: 5, q2: 5, q3: 5, q4: 5 },
      ],
    });
    put.flush({ success: true, data: saved });
    expect(localStorage.getItem(autosaveKey)).toBeNull();
    flushAllocations([saved, other]);
    fixture.detectChanges();
    expect(
      page.querySelector<HTMLButtonElement>('.alloc-footer .button-primary')?.disabled,
    ).toBeFalse();
    expect(
      page.querySelector<HTMLButtonElement>('.alloc-footer .button-secondary')?.disabled,
    ).toBeTrue();
    expect(page.querySelector('.notice[data-kind="success"]')?.textContent).toBe('Đã lưu 1 KPI');
  });

  it('keeps the draft visible and allows retry after the PUT fails', async () => {
    const fixture = await render(
      matchedRow({ department: { year: 104, q1: 26, q2: 26, q3: 26, q4: 26 } }),
    );
    const page = editGridCell(fixture, 96);
    const save = page.querySelector<HTMLButtonElement>('.alloc-footer .button-secondary')!;
    save.click();
    http
      .expectOne({ method: 'PUT', url: `${assignmentsUrl}/dy1/employee-allocation` })
      .flush(
        { message: 'Tổng không khớp', traceId: 'test-trace' },
        { status: 422, statusText: 'Unprocessable Entity' },
      );
    fixture.detectChanges();

    expect(page.querySelector<HTMLInputElement>('.employee-cell .cell-input')?.value).toBe('96');
    expect(page.querySelector('.notice[data-kind="error"]')?.textContent).toContain(
      'Tổng không khớp',
    );
    expect(page.querySelector('.notice[data-kind="error"]')?.textContent).toContain('test-trace');
    expect(save.disabled).toBeFalse();
    expect(
      page.querySelector<HTMLButtonElement>('.alloc-footer .button-primary')?.disabled,
    ).toBeTrue();
  });

  it('updates the save action and unsaved-changes hint when the language changes', async () => {
    const fixture = await render();
    const page = editGridCell(fixture, 96);
    expect(page.querySelector('.alloc-footer .button-secondary')?.textContent).toContain(
      'Lưu nháp',
    );

    TestBed.inject(I18nService).currentLanguage.set('en');
    fixture.detectChanges();

    expect(page.querySelector('.alloc-footer .button-secondary')?.textContent).toContain(
      'Save draft',
    );
    expect(page.querySelector('.publish-hint')?.textContent).toContain('You have unsaved changes');
  });

  it('waits for all PUTs and retries just the failed KPI after a partial save', async () => {
    const row = (kpiId: string, deptYearId: string, year: number) => {
      const quarter = year / 4;
      return matchedRow({
        kpiId,
        deptYearId,
        employees: [
          {
            ...matchedRow().employees[0],
            year,
            q1: quarter,
            q2: quarter,
            q3: quarter,
            q4: quarter,
          },
        ],
      });
    };
    const fixture = await render(row('k1', 'dy1', 96), [row('k2', 'dy2', 96)]);
    const component = protectedApi(fixture);
    component.editYear('k1', 'e1', 100);
    component.editYear('k2', 'e1', 100);
    component.saveDraft();
    const firstUrl = `${assignmentsUrl}/dy1/employee-allocation`;
    const secondUrl = `${assignmentsUrl}/dy2/employee-allocation`;
    const first = http.expectOne({ method: 'PUT', url: firstUrl });
    const second = http.expectOne({ method: 'PUT', url: secondUrl });

    second.flush({ message: 'Lưu thất bại' }, { status: 422, statusText: 'Unprocessable Entity' });
    expect(component.saving()).toBeTrue();
    const firstSaved = row('k1', 'dy1', 100);
    first.flush({ success: true, data: firstSaved });
    expect(component.saving()).toBeFalse();
    expect(component.dirtyKpiIds()).toEqual(['k2']);

    component.saveDraft();
    http.expectNone({ method: 'PUT', url: firstUrl });
    const secondSaved = row('k2', 'dy2', 100);
    http.expectOne({ method: 'PUT', url: secondUrl }).flush({ success: true, data: secondSaved });
    flushAllocations([firstSaved, secondSaved]);
    expect(component.canPublish()).toBeTrue();
  });

  it('counts a SUM KPI with no employees as not split', async () => {
    const fixture = await render(
      matchedRow({
        kpiId: 'k2',
        deptYearId: 'dy2',
        employees: [],
        remaining: { year: 1, q1: 1, q2: 0, q3: 0, q4: 0 },
      }),
    );
    expect(protectedApi(fixture).counts().notSplit).toBe(1);
  });

  it('moves an all-zero employee draft from not split to mismatch and then matched as values are entered', async () => {
    const zero = { year: 0, q1: 0, q2: 0, q3: 0, q4: 0 };
    const fixture = await render(
      matchedRow({ employees: [{ ...matchedRow().employees[0], ...zero }] }),
      [
        matchedRow({
          kpiId: 'k2',
          kpiName: 'KPI có giá trị quý',
          employees: [{ ...matchedRow().employees[0], ...zero, q4: 1 }],
        }),
      ],
    );
    const page = expandKpiGroups(fixture);
    const component = protectedApi(fixture);
    expect(component.counts()).toEqual({ matched: 0, total: 2, mismatched: 1, notSplit: 1 });
    const chips = page.querySelectorAll<HTMLButtonElement>('app-tier-status-line .chip');
    chips[1].click();
    fixture.detectChanges();
    expect(page.querySelector('app-kpi-group-table')?.textContent).toContain('KPI có giá trị quý');
    expect(page.querySelector('app-kpi-group-table')?.textContent).not.toContain(
      'Tiền gửi - giới thiệu',
    );
    chips[2].click();
    fixture.detectChanges();
    expect(page.querySelector('app-kpi-group-table')?.textContent).toContain(
      'Tiền gửi - giới thiệu',
    );
    expect(page.querySelector('app-kpi-group-table')?.textContent).not.toContain(
      'KPI có giá trị quý',
    );
    chips[0].click();
    editGridCell(fixture, 40);
    expect(component.counts()).toEqual({ matched: 0, total: 2, mismatched: 2, notSplit: 0 });
    editGridCell(fixture, 100);
    expect(component.counts()).toEqual({ matched: 1, total: 2, mismatched: 1, notSplit: 0 });
  });

  it('renders one locked-quarter warning per KPI with compact money and updates it when the locale changes', async () => {
    const fixture = await render();
    const page = previewSuggestion(fixture, {
      kpiName: 'Giải ngân tín dụng',
      unit: 'VND',
      lockedQuarterMismatches: [
        { quarter: 1, difference: 10_000_000_000 },
        { quarter: 2, difference: 10_000_000_000 },
        { quarter: 4, difference: -500_000_000 },
      ],
    });
    const warnings = page.querySelectorAll('.locked-quarter-warning');
    const message = () => warnings[0].textContent?.replace(/\s+/g, ' ');
    expect(warnings.length).toBe(1);
    expect(message()).toContain('Giải ngân tín dụng: Q1–Q2 đã khóa, thiếu 20 tỷ');
    expect(message()).toContain('Q4 đã khóa, vượt 500 triệu');
    TestBed.inject(I18nService).currentLanguage.set('en');
    fixture.detectChanges();
    expect(message()).toContain('Q1–Q2 locked, short by 20 billion');
    expect(message()).toContain('Q4 locked, over by 500 million');
  });

  it('shows department, remaining and employee money compactly and edits the full value on focus', async () => {
    const fixture = await render(
      matchedRow({
        unit: 'VND',
        department: {
          year: 2_000_000_000,
          q1: 500_000_000,
          q2: 500_000_000,
          q3: 500_000_000,
          q4: 500_000_000,
        },
        employees: [{ ...matchedRow().employees[0], year: 1_500_000_000 }],
      }),
    );
    const page = expandKpiGroups(fixture);
    const input = page.querySelector<HTMLInputElement>('.employee-cell .cell-input')!;
    expect(page.querySelector('td.col-dept-target')?.textContent).toContain('2 tỷ');
    expect(page.querySelector('td.col-remaining')?.textContent).toContain('500 triệu');
    expect(input.value).toBe('1,5 tỷ');
    input.dispatchEvent(new Event('focus'));
    fixture.detectChanges();
    expect(input.value).toBe('1.500.000.000');
    input.dispatchEvent(new Event('blur'));
    fixture.detectChanges();
    expect(input.value).toBe('1,5 tỷ');
    expect(protectedApi(fixture).dirtyKpiIds()).toEqual([]);
    editGridCell(fixture, 750_000_000);
    expect(input.value).toBe('750 triệu');
    expect(protectedApi(fixture).draft().k1.e1.year).toBe(750_000_000);
    TestBed.inject(I18nService).currentLanguage.set('en');
    fixture.detectChanges();
    expect(input.value).toBe('750 million');
  });

  it('shows the change against last year as a signed percent coloured by direction, without arrows', async () => {
    const fixture = await render(
      matchedRow({
        department: { year: 100, q1: 25, q2: 25, q3: 25, q4: 25, previousYear: 80 },
        employees: [
          {
            ...matchedRow().employees[0],
            previousYear: 90,
          },
          {
            ...matchedRow().employees[0],
            employeeId: 'e2',
            employeeName: 'Trần Thị B',
            previousYear: 125,
          },
        ],
      }),
    );
    fixture.detectChanges();

    const deltas = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('.compare-delta'),
    ).map((el) => [
      el.textContent?.trim(),
      el.classList.contains('is-up'),
      el.classList.contains('is-down'),
    ]);
    expect(deltas).toEqual([
      ['+25,0%', true, false],
      ['+11,1%', true, false],
      ['−20,0%', false, true],
    ]);
    expect((fixture.nativeElement as HTMLElement).textContent).not.toMatch(/[▲▼]/);
  });
});
