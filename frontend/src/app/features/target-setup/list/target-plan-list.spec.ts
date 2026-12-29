import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { NotificationService } from '../../../core/notification.service';
import { of, Subject, throwError } from 'rxjs';
import { DepartmentSummary } from '../../../core/department.models';
import { DepartmentService } from '../../../core/department.service';
import { EvaluationService } from '../../../core/evaluation.service';
import {
  TargetImportCommitResult,
  TargetImportPreview,
} from '../../../core/target-assignment.models';
import { TargetAssignmentService } from '../../../core/target-assignment.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import {
  PlanVersion,
  TargetPlanDraft,
  TargetPlanDraftItem,
  YearPlan,
  YearPlanSummary,
} from '../../../core/target-plan.models';
import { TargetChangeService } from '../../../core/target-change.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { PlanCreateDialogComponent, YearOption } from './plan-create-dialog.component';
import { TargetPlanListPageComponent } from './target-plan-list-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const branch: DepartmentSummary = {
  id: 'br1',
  code: 'CN01',
  name: 'Chi nhánh 1',
  levelType: 'BRANCH',
  status: 'ACTIVE',
  parentDepartmentId: null,
  parentDepartmentName: null,
  employeeCount: 10,
  childDepartmentCount: 2,
  managerName: null,
  salesCount: 3,
  lastSyncAt: '2026-11-03T08:00:00Z',
};

const summary = (year: number, status: YearPlanSummary['status']): YearPlanSummary => ({
  year,
  status,
  kpiCount: 26,
  yearDone: status === 'DRAFT' ? 10 : 26,
  quarterDone: status === 'DRAFT' ? 0 : 26,
  versionCount: 2,
  updatedAt: '2026-12-07T03:30:00Z',
});

const yearPlan = (year: number): YearPlan => ({
  branchId: 'br1',
  branchCode: 'CN01',
  year,
  hasYearPeriod: false,
  status: 'NONE',
  historyYears: [],
  departments: [],
  kpis: [],
  catalog: [
    {
      kpiId: 'k1',
      code: 'DU_NO',
      name: 'Dư nợ',
      unit: 'VND',
      aggregationType: 'SUM',
      groupName: 'Kinh doanh',
      hadPreviousYearTarget: true,
    },
    {
      kpiId: 'k2',
      code: 'CSAT',
      name: 'Hài lòng',
      unit: 'điểm',
      aggregationType: 'AVG',
      groupName: 'Dịch vụ',
      hadPreviousYearTarget: false,
    },
  ],
});

function planApi(): jasmine.SpyObj<TargetPlanService> {
  const api = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', [
    'list',
    'get',
    'create',
    'listDrafts',
    'updateDraft',
    'deleteDraft',
    'deleteYear',
    'completion',
  ]);
  api.completion.and.returnValue(
    of({
      year: 2026,
      quarter: null,
      startedMonths: 12,
      kpiCount: 26,
      met: 20,
      near: 4,
      low: 1,
      noData: 1,
      groups: [],
      trend: { kpiCount: 0, actual: [], plan: [] },
    }),
  );
  api.list.and.returnValue(
    of([
      summary(2027, 'DRAFT'),
      {
        ...summary(2026, 'ACTIVE'),
        versions: [
          {
            id: 'pv1',
            number: 1,
            name: 'Ban hành 2026',
            status: 'APPLIED',
            reasonType: null,
            reason: null,
            appliedAt: '2026-01-05T02:00:00Z',
            appliedByName: 'BM',
          },
        ],
      },
    ]),
  );
  api.listDrafts.and.returnValue(
    of([{ id: 'v1', name: 'Bản 1', updatedAt: '2026-12-07T03:30:00Z', updatedByName: 'BM' }]),
  );
  api.deleteYear.and.returnValue(of(undefined));
  api.deleteDraft.and.returnValue(of(undefined));
  api.get.and.callFake((_branch: string, year: number) => of(yearPlan(year)));
  api.create.and.returnValue(of(yearPlan(2028)));
  return api;
}

describe('TargetPlanListPageComponent', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let navigate: jasmine.Spy;
  let targetChanges: Subject<void>;
  let fixture: ComponentFixture<TargetPlanListPageComponent>;
  let page: HTMLElement;

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      (b.getAttribute('aria-label') ?? b.textContent)?.includes(text),
    ) as HTMLButtonElement;

  function openDraftYear(): void {
    (page.querySelectorAll('tbody tr')[1] as HTMLElement).click();
    fixture.detectChanges();
  }

  afterEach(() => jasmine.clock().uninstall());

  beforeEach(() => {
    // 2026 is the year in effect
    jasmine
      .clock()
      .install()
      .mockDate(new Date(2026, 11, 21));
    api = planApi();
    const departments = jasmine.createSpyObj<DepartmentService>('DepartmentService', ['list']);
    departments.list.and.returnValue(
      of({ items: [branch], totalCount: 1, page: 1, pageSize: 100 }),
    );
    targetChanges = new Subject<void>();
    TestBed.configureTestingModule({
      providers: [
        { provide: NotificationService, useValue: { targetChanges } },
        { provide: TargetPlanService, useValue: api },
        {
          provide: TargetChangeService,
          useValue: { received: () => of([{ status: 'PENDING' }, { status: 'APPROVED' }]) },
        },
        { provide: DepartmentService, useValue: departments },
        {
          provide: EvaluationService,
          useValue: jasmine.createSpyObj<EvaluationService>('EvaluationService', [
            'createYearPeriods',
          ]),
        },
      ],
    }).overrideComponent(TargetPlanListPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(TargetPlanListPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  });

  it('lists the current year apart from the other years, without opening a plan', () => {
    expect(api.list).toHaveBeenCalledWith('br1');
    const rows = page.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('2026');
    expect(rows[0].textContent).toContain('Đang áp dụng');
    expect(rows[0].textContent).toContain('Đã giao phòng');
    expect(rows[1].textContent).toContain('2027');
    expect(rows[1].textContent).toContain('Nháp');
    expect(rows[1].textContent).toContain('Chưa giao');
    const titles = Array.from(page.querySelectorAll('.plan-section')).map((h) => h.textContent);
    expect(titles).toEqual(['Kế hoạch hiện tại', 'Kế hoạch khác']);
    expect(page.querySelectorAll('table')[0].querySelectorAll('tbody tr').length).toBe(1);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('shows a year published early as published, not in effect', () => {
    api.list.and.returnValue(of([summary(2027, 'ACTIVE'), summary(2026, 'ACTIVE')]));
    fixture = TestBed.createComponent(TargetPlanListPageComponent);
    fixture.detectChanges();
    const rows = (fixture.nativeElement as HTMLElement).querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('2026');
    expect(rows[1].textContent).toContain('Đã phát hành');
    expect(rows[1].textContent).not.toContain('Đang áp dụng');
  });

  it('shows no current section when the current year has no plan', () => {
    api.list.and.returnValue(of([summary(2025, 'ACTIVE'), summary(2027, 'DRAFT')]));
    fixture = TestBed.createComponent(TargetPlanListPageComponent);
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelectorAll('table').length).toBe(1);
    expect(host.querySelector('.plan-section')?.textContent).toBe('Kế hoạch khác');
    expect(host.querySelector('tbody tr')?.textContent).toContain('2027');
  });

  it('opens the versions of one year at a time, the one in effect first', () => {
    const version = (id: string, number: number, status: PlanVersion['status']): PlanVersion => ({
      id,
      number,
      name: `Bản ${number}`,
      status,
      reasonType: null,
      reason: null,
      appliedAt: null,
      appliedByName: null,
    });
    api.list.and.returnValue(
      of([
        summary(2027, 'DRAFT'),
        {
          ...summary(2026, 'ACTIVE'),
          versions: [version('b', 2, 'PENDING_DM'), version('a', 1, 'APPLIED')],
        },
      ]),
    );
    api.listDrafts.and.returnValue(of([]));
    fixture = TestBed.createComponent(TargetPlanListPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
    const toggles = page.querySelectorAll('.year-toggle') as NodeListOf<HTMLButtonElement>;
    expect(page.querySelector('tbody tr')?.textContent).toContain('Chờ phòng xác nhận');

    toggles[0].click();
    fixture.detectChanges();
    expect(toggles[0].getAttribute('aria-expanded')).toBe('true');
    let rows = page.querySelectorAll('.sub-row');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('#1 · Bản 1');
    expect(rows[1].textContent).toContain('#2 · Bản 2');

    toggles[1].click();
    fixture.detectChanges();
    rows = page.querySelectorAll('.sub-row');
    expect(rows.length).toBe(1);

    toggles[1].click();
    fixture.detectChanges();
    expect(page.querySelector('.sub-row')).toBeNull();
  });

  it('shows the results of a published year that has started, not of a draft', () => {
    (page.querySelector('.year-toggle') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(api.completion).toHaveBeenCalledOnceWith('br1', 2026, null);
    expect(page.querySelector('app-plan-completion')?.textContent).toContain('20/26');
    expect(page.querySelector('.summary')).toBeNull();

    (page.querySelectorAll('.year-toggle')[1] as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(page.querySelector('app-plan-completion')).toBeNull();
    expect(page.querySelector('.summary')).not.toBeNull();
  });

  it('shows the progress and the saved versions when a row is clicked', () => {
    openDraftYear();

    expect(api.listDrafts).toHaveBeenCalledWith('br1', 2027);
    expect(page.querySelector('.summary')?.textContent).toContain('10/26');
    expect((page.querySelector('.name-cell') as HTMLInputElement).value).toBe('Bản 1');
    expect(buttonWith('Xoá nháp')).toBeDefined();
  });

  it('ignores the saved versions of a year that is no longer open', () => {
    const slow = new Subject<TargetPlanDraftItem[]>();
    api.listDrafts.and.returnValues(slow, of([]));
    const triggers = page.querySelectorAll('.year-toggle') as NodeListOf<HTMLButtonElement>;
    triggers[0].click();
    triggers[1].click();
    slow.next([{ id: 'v1', name: 'Bản 1', updatedAt: '', updatedByName: null }]);
    fixture.detectChanges();

    expect(page.querySelector('.name-cell')).toBeNull();
  });

  it('puts the old name back on Escape, when emptied, and when the server refuses it', () => {
    openDraftYear();
    const input = page.querySelector('.name-cell') as HTMLInputElement;
    const old = input.value;

    input.focus();
    input.value = 'Khác';
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    input.dispatchEvent(new Event('blur'));
    expect(input.value).toBe(old);

    input.value = '  ';
    input.dispatchEvent(new Event('blur'));
    expect(input.value).toBe(old);
    expect(api.updateDraft).not.toHaveBeenCalled();

    api.updateDraft.and.returnValue(throwError(() => new HttpErrorResponse({ status: 500 })));
    input.value = 'Khác';
    input.dispatchEvent(new Event('blur'));
    fixture.detectChanges();
    expect(input.value).toBe(old);
    expect(page.querySelector('.message')?.getAttribute('data-kind')).toBe('error');
  });

  it('renames and deletes a saved version from its row', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    api.updateDraft.and.returnValue(of({} as TargetPlanDraft));
    openDraftYear();

    const input = page.querySelector('.sub-row input') as HTMLInputElement;
    input.value = 'Bản 2';
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new Event('blur'));
    fixture.detectChanges();
    expect(api.updateDraft).toHaveBeenCalledOnceWith('v1', { name: 'Bản 2' });

    buttonWith('Xoá phiên bản').click();
    expect(api.deleteDraft).toHaveBeenCalledWith('v1');
  });

  it('continues the plan or opens a saved version from its row after a confirm', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    openDraftYear();

    buttonWith('Tiếp tục chia').click();
    expect(navigate).toHaveBeenCalledWith(['/target-setup', 2027], {});

    buttonWith('Mở').click();
    expect(navigate).toHaveBeenCalledWith(['/target-setup', 2027], {
      queryParams: { version: 'v1' },
    });
  });

  it('stays on the list when opening a version is not confirmed', () => {
    spyOn(window, 'confirm').and.returnValue(false);
    openDraftYear();

    buttonWith('Mở').click();

    expect(navigate).not.toHaveBeenCalled();
  });

  it('deletes the draft year after a confirm and reloads the list', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    openDraftYear();

    buttonWith('Xoá nháp').click();
    fixture.detectChanges();

    expect(api.deleteYear).toHaveBeenCalledWith('br1', 2027);
    expect(api.list).toHaveBeenCalledTimes(2);
    expect(page.querySelector('.message')?.textContent).toContain('Đã xoá nháp năm 2027');
  });

  it('keeps the draft when the delete is not confirmed', () => {
    spyOn(window, 'confirm').and.returnValue(false);
    openDraftYear();

    buttonWith('Xoá nháp').click();

    expect(api.deleteYear).not.toHaveBeenCalled();
  });

  it('offers no year delete for a published year', () => {
    (page.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();

    expect(buttonWith('Xem')).toBeDefined();
    expect(buttonWith('Xoá nháp')).toBeUndefined();
  });

  it('opens the create dialog on a free year and goes to the new plan', () => {
    buttonWith('Tạo kế hoạch').click();
    fixture.detectChanges();

    const dialog = fixture.debugElement.query(
      (de) => de.componentInstance instanceof PlanCreateDialogComponent,
    );
    expect(dialog).not.toBeNull();
    const options = (dialog.componentInstance as PlanCreateDialogComponent).years();
    expect(options.find((o) => o.year === 2027)?.status).toBe('DRAFT');
    expect(options.some((o) => o.status === null)).toBeTrue();

    dialog.triggerEventHandler('created', 2028);
    expect(navigate).toHaveBeenCalledWith(['/target-setup', 2028]);
  });

  it('reloads the years when a live notification tells of new targets', () => {
    api.list.calls.reset();
    targetChanges.next();
    expect(api.list).toHaveBeenCalledTimes(1);
    expect(page.querySelector('.spinner')).toBeNull();
  });
});

describe('PlanCreateDialogComponent', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let targets: jasmine.SpyObj<TargetAssignmentService>;
  let periods: jasmine.SpyObj<EvaluationService>;
  let fixture: ComponentFixture<PlanCreateDialogComponent>;
  let created: number[];

  const years: YearOption[] = [
    { year: 2027, status: 'DRAFT' },
    { year: 2028, status: null },
    { year: 2029, status: null },
  ];
  const preview = (valid: number, invalid: number): TargetImportPreview => ({
    fileName: 'a.xlsx',
    branchId: 'br1',
    year: 2028,
    summary: {
      total: 26,
      valid,
      invalid,
      create: valid,
      update: 0,
      unchanged: 0,
      notAssigned: 26 - valid - invalid,
      overwritten: 0,
    },
    quarterRatios: { q1: null, q2: null, q3: null, q4: null },
    kpisNotInFile: [],
    rows: Array.from({ length: invalid }, (_, i) => ({
      rowNumber: 8 + i,
      kpiCode: 'KPI_TRAINING',
      kpiName: null,
      unit: '%',
      value: 120,
      previousYearValue: null,
      delta: null,
      deltaPercent: null,
      action: 'INVALID' as const,
      errors: [{ column: 'Năm nay', code: 'TARGET_IMPORT_INVALID_VALUE', message: 'Quá 100%' }],
      warnings: [],
    })),
  });

  beforeEach(() => {
    api = planApi();
    targets = jasmine.createSpyObj<TargetAssignmentService>('TargetAssignmentService', [
      'importPreview',
      'importCommit',
    ]);
    targets.importPreview.and.returnValue(of(preview(20, 0)));
    targets.importCommit.and.returnValue(of({ committed: 20 } as TargetImportCommitResult));
    periods = jasmine.createSpyObj<EvaluationService>('EvaluationService', ['createYearPeriods']);
    periods.createYearPeriods.and.returnValue(
      of({ yearPeriodId: 'p2028', year: 2028, createdCount: 5 }),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetPlanService, useValue: api },
        { provide: TargetAssignmentService, useValue: targets },
        { provide: EvaluationService, useValue: periods },
      ],
    });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(PlanCreateDialogComponent);
    fixture.componentRef.setInput('branchId', 'br1');
    fixture.componentRef.setInput('years', years);
    fixture.componentRef.setInput('initialYear', 2028);
    created = [];
    fixture.componentInstance.created.subscribe((y) => created.push(y));
  });

  const page = () => fixture.nativeElement as HTMLElement;
  const submit = () => page().querySelector('.modal-footer .button-primary') as HTMLButtonElement;
  function choose(name = 'hoi-so.xlsx', size = 2048): void {
    const field = page().querySelector('input[type="file"]') as HTMLInputElement;
    const files = new DataTransfer();
    files.items.add(new File([new Uint8Array(size)], name));
    field.files = files.files;
    field.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  it('shows years with a plan as disabled and reads the picked year again', () => {
    fixture.detectChanges();
    const options = page().querySelectorAll('option');
    expect(options[0].disabled).toBeTrue();
    expect(options[0].textContent).toContain('đã có kế hoạch');
    expect(options[1].selected).toBeTrue();

    const select = page().querySelector('select')!;
    select.value = '2029';
    select.dispatchEvent(new Event('change'));
    expect(api.get.calls.allArgs()).toEqual([
      ['br1', 2028],
      ['br1', 2029],
    ]);
  });

  it('creates the plan with the KPIs of last year and its year periods when there is no file', () => {
    fixture.detectChanges();
    expect(submit().textContent).toContain('Tạo kế hoạch với 1 KPI');
    submit().click();

    expect(periods.createYearPeriods).toHaveBeenCalledWith(2028);
    expect(api.create).toHaveBeenCalledWith('br1', 2028, ['k1']);
    expect(targets.importCommit).not.toHaveBeenCalled();
    expect(created).toEqual([2028]);
  });

  it('creates an empty plan when no KPI had a target last year', () => {
    api.get.and.returnValue(of({ ...yearPlan(2028), catalog: [] }));
    fixture.detectChanges();
    expect(submit().textContent?.trim()).toBe('Tạo kế hoạch');
    submit().click();
    expect(api.create).toHaveBeenCalledWith('br1', 2028, []);
  });

  it('checks the file as soon as it is chosen and creates the plan from it', () => {
    fixture.detectChanges();
    choose();
    expect(targets.importPreview).toHaveBeenCalledWith('br1', 2028, jasmine.any(File));
    expect(page().querySelector('.counts')?.textContent).toContain('6');
    expect(submit().textContent).toContain('Tạo kế hoạch với 20 KPI');

    submit().click();
    expect(periods.createYearPeriods).toHaveBeenCalledWith(2028);
    expect(targets.importCommit).toHaveBeenCalledWith('br1', 2028, jasmine.any(File), true);
    expect(api.create).not.toHaveBeenCalled();
    expect(created).toEqual([2028]);
  });

  it('lists the rows to fix and offers the valid KPIs only', () => {
    targets.importPreview.and.returnValue(of(preview(18, 2)));
    fixture.detectChanges();
    choose();
    const rows = page().querySelectorAll('.rows li');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('Dòng 8');
    expect(rows[0].textContent).toContain('Quá 100%');
    expect(submit().textContent).toContain('Chỉ nhập 18 KPI hợp lệ');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(page().querySelector('.rows li')?.textContent).not.toContain('Quá 100%');
  });

  it('refuses a file that is not .xlsx or too large, and shows what the server refuses', () => {
    fixture.detectChanges();
    choose('hoi-so.csv');
    expect(page().querySelector('.error')?.textContent).toContain('.xlsx');
    choose('hoi-so.xlsx', 10 * 1024 * 1024 + 1);
    expect(page().querySelector('.error')?.textContent).toContain('10 MB');
    expect(targets.importPreview).not.toHaveBeenCalled();

    targets.importPreview.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 400, error: { message: 'Sai chi nhánh' } })),
    );
    choose();
    expect(page().querySelector('.error')?.textContent).toContain('Sai chi nhánh');
    expect(submit().textContent?.trim()).toBe('Tạo kế hoạch');
    expect(submit().disabled).toBeTrue();
  });

  it('only imports into a draft year, and needs a file for it', () => {
    fixture.componentRef.setInput('importYear', 2027);
    fixture.detectChanges();
    expect(page().querySelector('select')).toBeNull();
    expect(submit().disabled).toBeTrue();

    choose();
    expect(submit().textContent).toContain('Nhập 20 KPI');
    submit().click();
    expect(targets.importCommit).toHaveBeenCalledWith('br1', 2027, jasmine.any(File), true);
    expect(periods.createYearPeriods).not.toHaveBeenCalled();
  });

  describe('KPIs of the plan that are not in the file', () => {
    const removeOthers = () => page().querySelector('.others input') as HTMLInputElement;
    const notInFile = (...typed: boolean[]): TargetImportPreview => ({
      ...preview(20, 0),
      kpisNotInFile: typed.map((hasTypedNumbers, i) => ({
        kpiCode: `KPI_${i}`,
        kpiName: `KPI ${i}`,
        hasTypedNumbers,
      })),
    });
    function chooseFor(file: TargetImportPreview): void {
      targets.importPreview.and.returnValue(of(file));
      fixture.componentRef.setInput('importYear', 2027);
      fixture.detectChanges();
      choose();
    }

    it('takes them out by default when nobody typed a number for them', () => {
      chooseFor(notInFile(false, false));
      expect(page().querySelector('.others')?.textContent).toContain(
        'Bỏ 2 KPI không được giao khỏi kế hoạch',
      );
      expect(removeOthers().checked).toBeTrue();
      submit().click();
      expect(targets.importCommit).toHaveBeenCalledWith('br1', 2027, jasmine.any(File), true);
    });

    it('keeps them by default when one has typed numbers, until the box is ticked', () => {
      chooseFor(notInFile(false, true));
      expect(removeOthers().checked).toBeFalse();
      submit().click();
      expect(targets.importCommit).toHaveBeenCalledWith('br1', 2027, jasmine.any(File), false);

      removeOthers().click();
      fixture.detectChanges();
      submit().click();
      expect(targets.importCommit.calls.mostRecent().args[3]).toBeTrue();
    });

    it('keeps them by default when a row is refused, as its code may be mistyped', () => {
      chooseFor({ ...preview(18, 2), kpisNotInFile: notInFile(false).kpisNotInFile });
      expect(removeOthers().checked).toBeFalse();
    });

    it('asks nothing when the file has every KPI of the plan', () => {
      chooseFor(preview(20, 0));
      expect(page().querySelector('.others')).toBeNull();
    });
  });

  it('keeps the dialog open with the reason when saving fails', () => {
    targets.importCommit.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409, error: { message: 'Đã phát hành' } })),
    );
    fixture.detectChanges();
    choose();
    submit().click();
    fixture.detectChanges();
    expect(created).toEqual([]);
    expect(page().querySelector('.body > .error')?.textContent).toContain('Đã phát hành');
  });
});
