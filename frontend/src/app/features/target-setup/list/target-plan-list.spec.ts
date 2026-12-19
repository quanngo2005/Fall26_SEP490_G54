import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { of } from 'rxjs';
import { DepartmentSummary } from '../../../core/department.models';
import { DepartmentService } from '../../../core/department.service';
import { EvaluationService } from '../../../core/evaluation.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { YearPlan, YearPlanSummary } from '../../../core/target-plan.models';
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
  ]);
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
  let fixture: ComponentFixture<TargetPlanListPageComponent>;
  let page: HTMLElement;

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;

  beforeEach(() => {
    api = planApi();
    const departments = jasmine.createSpyObj<DepartmentService>('DepartmentService', ['list']);
    departments.list.and.returnValue(
      of({ items: [branch], totalCount: 1, page: 1, pageSize: 100 }),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetPlanService, useValue: api },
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

  it('lists the years of the branch, newest first, without opening a plan', () => {
    expect(api.list).toHaveBeenCalledWith('br1');
    const rows = page.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('2027');
    expect(rows[0].textContent).toContain('Nháp');
    expect(rows[1].textContent).toContain('Đã phát hành');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('drops down the plans of a year and opens one', () => {
    const toggles = page.querySelectorAll('button.expand') as NodeListOf<HTMLButtonElement>;
    toggles[1].click();
    fixture.detectChanges();

    expect(page.querySelector('.drawer')).toBeNull();
    const items = page.querySelector('.plan-items') as HTMLElement;
    expect(items.textContent).toContain('#1 · Ban hành 2026');
    expect(items.textContent).toContain('Đang áp dụng');
    (items.querySelector('button') as HTMLButtonElement).click();
    expect(navigate).toHaveBeenCalledWith(['/target-setup', 2026], {});

    toggles[0].click();
    fixture.detectChanges();
    expect((page.querySelector('.plan-items') as HTMLElement).textContent).toContain(
      'Bản nháp đang soạn',
    );
  });

  it('opens the detail drawer with the saved versions when a row is clicked', () => {
    (page.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();

    expect(api.listDrafts).toHaveBeenCalledWith('br1', 2027);
    const drawer = page.querySelector('.drawer') as HTMLElement;
    expect(drawer.textContent).toContain('Kế hoạch năm 2027');
    expect(drawer.textContent).toContain('10/26');
    expect(drawer.textContent).toContain('Bản 1');
    expect(buttonWith('Xoá nháp năm 2027')).toBeDefined();

    buttonWith('Đóng').click();
    fixture.detectChanges();
    expect(page.querySelector('.drawer')).toBeNull();
  });

  it('continues the plan or opens a saved version from the drawer after a confirm', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    (page.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();

    buttonWith('Tiếp tục chia chỉ tiêu').click();
    expect(navigate).toHaveBeenCalledWith(['/target-setup', 2027], {});

    buttonWith('Mở').click();
    expect(navigate).toHaveBeenCalledWith(['/target-setup', 2027], {
      queryParams: { version: 'v1' },
    });
  });

  it('stays on the list when opening a version is not confirmed', () => {
    spyOn(window, 'confirm').and.returnValue(false);
    (page.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();

    buttonWith('Mở').click();

    expect(navigate).not.toHaveBeenCalled();
  });

  it('deletes the draft year after a confirm and reloads the list', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    (page.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();

    buttonWith('Xoá nháp năm 2027').click();
    fixture.detectChanges();

    expect(api.deleteYear).toHaveBeenCalledWith('br1', 2027);
    expect(api.list).toHaveBeenCalledTimes(2);
    expect(page.querySelector('.message')?.textContent).toContain('Đã xoá nháp năm 2027');
  });

  it('keeps the draft when the delete is not confirmed', () => {
    spyOn(window, 'confirm').and.returnValue(false);
    (page.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();

    buttonWith('Xoá nháp năm 2027').click();

    expect(api.deleteYear).not.toHaveBeenCalled();
  });

  it('offers no year delete for a published year', () => {
    (page.querySelectorAll('tbody tr')[1] as HTMLElement).click();
    fixture.detectChanges();

    expect(buttonWith('Xem kế hoạch')).toBeDefined();
    expect(buttonWith('Xoá nháp năm')).toBeUndefined();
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
    expect(navigate).toHaveBeenCalledWith(['/target-setup', 2028], { queryParams: { wizard: 1 } });
  });
});

describe('PlanCreateDialogComponent', () => {
  let api: jasmine.SpyObj<TargetPlanService>;
  let periods: jasmine.SpyObj<EvaluationService>;
  let fixture: ComponentFixture<PlanCreateDialogComponent>;
  let created: number[];

  const years: YearOption[] = [
    { year: 2027, status: 'DRAFT' },
    { year: 2028, status: null },
    { year: 2029, status: null },
  ];

  beforeEach(() => {
    api = planApi();
    periods = jasmine.createSpyObj<EvaluationService>('EvaluationService', ['createYearPeriods']);
    periods.createYearPeriods.and.returnValue(
      of({ yearPeriodId: 'p2028', year: 2028, createdCount: 5 }),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: TargetPlanService, useValue: api },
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
    fixture.detectChanges();
  });

  it('shows years with a plan as disabled and counts the KPI sets of the picked year', () => {
    const options = fixture.nativeElement.querySelectorAll(
      'option',
    ) as NodeListOf<HTMLOptionElement>;
    expect(options[0].disabled).toBeTrue();
    expect(options[0].textContent).toContain('đã có kế hoạch');
    expect(options[1].selected).toBeTrue();
    expect(api.get).toHaveBeenCalledWith('br1', 2028);
    const cards = fixture.nativeElement.querySelectorAll('.set-card');
    expect(cards[0].textContent).toContain('1 KPI');
    expect(cards[1].textContent).toContain('2 KPI');
  });

  it('reloads the catalogue when another year is picked', () => {
    const select = fixture.nativeElement.querySelector('select') as HTMLSelectElement;
    select.value = '2029';
    select.dispatchEvent(new Event('change'));
    expect(api.get).toHaveBeenCalledWith('br1', 2029);
  });

  it('creates the year periods and the plan with the previous-year KPIs', () => {
    const submit = Array.from(
      fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>,
    ).find((b) => b.textContent?.includes('Tạo và bắt đầu chia'))!;
    submit.click();

    expect(periods.createYearPeriods).toHaveBeenCalledWith(2028);
    expect(api.create).toHaveBeenCalledWith('br1', 2028, ['k1']);
    expect(created).toEqual([2028]);
  });

  it('lists the KPIs by group and creates the plan with the ones ticked', () => {
    const boxes = fixture.nativeElement.querySelectorAll(
      '.kpi-pick input',
    ) as NodeListOf<HTMLInputElement>;
    expect(boxes.length).toBe(2);
    expect(boxes[0].checked).toBeTrue();
    expect(boxes[1].checked).toBeFalse();
    boxes[1].click();
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.kpi-pick').textContent).toContain('Đã chọn 2 KPI');

    const submit = Array.from(
      fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>,
    ).find((b) => b.textContent?.includes('Tạo và bắt đầu chia'))!;
    submit.click();
    expect(api.create.calls.mostRecent().args[2].length).toBe(2);
  });
});
