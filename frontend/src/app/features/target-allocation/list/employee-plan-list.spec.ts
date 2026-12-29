import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { NotificationService } from '../../../core/notification.service';
import { of, Subject, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeePlanDraftItem, EmployeePlanSummary } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeePlanListPageComponent } from './employee-plan-list-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const summary = (
  year: number,
  overrides: Partial<EmployeePlanSummary> = {},
): EmployeePlanSummary => ({
  year,
  departmentStatus: 'ACTIVE',
  status: 'DRAFT',
  anchorDeptYearId: 'dy1',
  kpiCount: 25,
  yearDone: 5,
  quarterDone: 0,
  versionCount: 1,
  departmentChanged: false,
  updatedAt: '2026-12-08T03:00:00Z',
  ...overrides,
});

describe('EmployeePlanListPageComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let employees: jasmine.SpyObj<EmployeeService>;
  let results: jasmine.SpyObj<TargetPlanService>;
  let navigate: jasmine.Spy;
  let targetChanges: Subject<void>;
  let fixture: ComponentFixture<EmployeePlanListPageComponent>;
  let page: HTMLElement;

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      (b.getAttribute('aria-label') ?? b.textContent)?.includes(text),
    ) as HTMLButtonElement;

  function create(): void {
    targetChanges = new Subject<void>();
    TestBed.configureTestingModule({
      providers: [
        { provide: NotificationService, useValue: { targetChanges } },
        { provide: EmployeePlanService, useValue: api },
        { provide: EmployeeService, useValue: employees },
        { provide: TargetPlanService, useValue: results },
      ],
    }).overrideComponent(EmployeePlanListPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeePlanListPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  /** Rows: 2026 (in effect), 2028, 2027. */
  function openRow(index: number): void {
    (page.querySelectorAll('tbody tr')[index] as HTMLElement).click();
    fixture.detectChanges();
  }

  afterEach(() => jasmine.clock().uninstall());

  beforeEach(() => {
    // 2026 is the year in effect
    jasmine
      .clock()
      .install()
      .mockDate(new Date(2026, 11, 21));
    results = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', ['completion']);
    results.completion.and.returnValue(
      of({
        year: 2026,
        quarter: null,
        startedMonths: 12,
        kpiCount: 25,
        met: 20,
        near: 5,
        low: 0,
        noData: 0,
        groups: [],
        trend: { kpiCount: 0, actual: [], plan: [] },
      }),
    );
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'list',
      'listDrafts',
      'updateDraft',
      'deleteDraft',
      'deleteYear',
    ]);
    api.list.and.returnValue(
      of([
        summary(2028, { departmentStatus: 'DRAFT', status: 'NONE', kpiCount: 0, versionCount: 0 }),
        summary(2027, { departmentChanged: true }),
        summary(2026, { status: 'SENT' }),
      ]),
    );
    api.listDrafts.and.returnValue(
      of([{ id: 'v1', name: 'Bản A', updatedAt: '2026-12-08T03:00:00Z', updatedByName: 'DM' }]),
    );
    api.updateDraft.and.returnValue(
      of({
        id: 'v1',
        name: 'Bản mới',
        updatedAt: '',
        updatedByName: null,
        departmentId: 'd1',
        year: 2027,
        payload: '{}',
      }),
    );
    api.deleteDraft.and.returnValue(of(undefined));
    api.deleteYear.and.returnValue(of(undefined));
    employees = jasmine.createSpyObj<EmployeeService>('EmployeeService', ['me']);
    employees.me.and.returnValue(
      of({ departmentId: 'd1', departmentName: 'Phòng Kinh doanh' } as EmployeeDetail),
    );
  });

  // the language is kept in the browser, also for the next test
  afterEach(() => TestBed.inject(I18nService).setLanguage('vi'));

  it('shows a waiting BM version and opens its re-split', () => {
    api.list.and.returnValue(
      of([
        summary(2026, {
          status: 'SENT',
          revision: {
            versionId: 'v3',
            number: 3,
            name: 'Dời Q4',
            reasonType: 'MARKET',
            reason: 'Thị trường chậm',
            status: 'WAITING',
          },
        }),
      ]),
    );
    create();
    const banner = page.querySelector('.revision') as HTMLElement;
    expect(banner.textContent).toContain(
      'Phiên bản #3 "Dời Q4": Thị trường thay đổi · Thị trường chậm',
    );
    expect(banner.textContent).toContain('Chờ phòng xác nhận');
    buttonWith('Xem và xác nhận').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'revision']);
  });

  it('lists the current year apart, with the BM and the handover status', () => {
    create();
    expect(api.list).toHaveBeenCalledWith('d1');
    const rows = page.querySelectorAll('tbody tr');
    expect(rows.length).toBe(3);
    expect(page.querySelectorAll('table')[0].querySelectorAll('tbody tr').length).toBe(1);
    expect(rows[0].textContent).toContain('2026');
    expect(rows[0].textContent).toContain('Đang áp dụng');
    expect(rows[0].textContent).toContain('Đã gửi');
    expect(rows[1].textContent).toContain('Chưa phát hành');
    expect(rows[2].textContent).toContain('Chi nhánh đổi số');
    expect(rows[2].textContent).toContain('Đã phát hành');
  });

  it('opens the versions, continues the year and opens a saved version', () => {
    create();
    openRow(2);
    expect(api.listDrafts).toHaveBeenCalledWith('d1', 2027);
    expect((page.querySelector('.name-cell') as HTMLInputElement).value).toBe('Bản A');

    buttonWith('Tiếp tục giao').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2027], {});
    buttonWith('Mở').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2027], {
      queryParams: { version: 'v1' },
    });
  });

  it('puts the old name back on Escape, when emptied, and when the server refuses it', () => {
    create();
    openRow(2);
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

  it('renames and deletes a version', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    create();
    openRow(2);
    const input = page.querySelector('.sub-row input') as HTMLInputElement;
    input.value = 'Bản mới';
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new Event('blur'));
    expect(api.updateDraft).toHaveBeenCalledWith('v1', { name: 'Bản mới' });

    fixture.detectChanges();
    buttonWith('Xoá phiên bản').click();
    expect(api.deleteDraft).toHaveBeenCalledWith('v1');
  });

  it('deletes the employee split draft after a confirm, and not for a sent year', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    create();
    openRow(2);
    buttonWith('Xoá nháp').click();
    fixture.detectChanges();
    expect(api.deleteYear).toHaveBeenCalledWith('d1', 2027);
    expect(page.querySelector('.message')?.textContent).toContain(
      'Đã xoá nháp giao nhân viên năm 2027',
    );

    openRow(0);
    expect(buttonWith('Xoá nháp')).toBeUndefined();
  });

  it('opens a sent year on its tracking page, and its adjustment from the sent version', () => {
    create();
    buttonWith('Xem').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'YEAR']);

    openRow(0);
    expect(page.textContent).toContain('Bản đã gửi nhân viên');
    expect(page.querySelector('[aria-label="Mở"]')).toBeNull();
    buttonWith('Điều chỉnh').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026], {});
  });

  it('ignores the saved versions of a year that is no longer open', () => {
    const slow = new Subject<EmployeePlanDraftItem[]>();
    api.listDrafts.and.returnValues(slow, of([]));
    create();
    const toggles = page.querySelectorAll('.year-toggle') as NodeListOf<HTMLButtonElement>;
    toggles[2].click();
    toggles[0].click();
    slow.next([{ id: 'v1', name: 'Bản A', updatedAt: '', updatedByName: null }]);
    fixture.detectChanges();
    expect(page.textContent).not.toContain('Bản A');
  });

  it('asks to wait for the BM on an unpublished year', () => {
    create();
    openRow(1);
    expect(page.querySelector('.summary')?.textContent).toContain('Chờ chi nhánh phát hành');
    expect(page.querySelectorAll('tbody tr')[1].querySelector('.button')).toBeNull();
  });

  it('shows the access error from the API', () => {
    api.list.and.returnValue(throwError(() => new HttpErrorResponse({ status: 403 })));
    create();
    expect(page.textContent).toContain('không có quyền');
  });

  it('switches the text to English', () => {
    create();
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(page.querySelector('h1')?.textContent).toContain('Employee targets');
  });

  it('reloads the years when a live notification tells of new targets', () => {
    create();
    api.list.calls.reset();
    targetChanges.next();
    expect(api.list).toHaveBeenCalledTimes(1);
    expect(page.querySelector('.spinner')).toBeNull();
  });
});
