import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeePlanSummary } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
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
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<EmployeePlanListPageComponent>;
  let page: HTMLElement;

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;

  function create(): void {
    TestBed.configureTestingModule({
      providers: [
        { provide: EmployeePlanService, useValue: api },
        { provide: EmployeeService, useValue: employees },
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

  beforeEach(() => {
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

  it('shows a waiting BM version and opens its re-split', () => {
    api.list.and.returnValue(
      of([
        summary(2026, {
          status: 'SENT',
          revision: {
            versionId: 'v3',
            number: 3,
            name: 'Dời Q4',
            reason: 'Thị trường chậm',
            status: 'WAITING',
          },
        }),
      ]),
    );
    create();
    const banner = page.querySelector('.revision') as HTMLElement;
    expect(banner.textContent).toContain('BM phiên bản #3 "Dời Q4": Thị trường chậm');
    expect(banner.textContent).toContain('Cần chia lại cho nhân viên');
    buttonWith('Chia lại').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'revision']);
  });

  it('lists the years of the DM department with BM and DM status', () => {
    create();
    expect(api.list).toHaveBeenCalledWith('d1');
    const rows = page.querySelectorAll('tbody tr');
    expect(rows.length).toBe(3);
    expect(rows[0].textContent).toContain('Chưa phát hành');
    expect(rows[1].textContent).toContain('BM đổi số');
    expect(rows[2].textContent).toContain('Đã gửi nhân viên');
  });

  it('opens the drawer, continues the year and opens a saved version', () => {
    create();
    (page.querySelectorAll('tbody tr')[1] as HTMLElement).click();
    fixture.detectChanges();
    expect(api.listDrafts).toHaveBeenCalledWith('d1', 2027);
    expect(page.querySelector('.drawer')?.textContent).toContain('Bản A');

    buttonWith('Tiếp tục giao chỉ tiêu').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2027], {});
    buttonWith('Mở').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2027], {
      queryParams: { version: 'v1' },
    });
  });

  it('renames and deletes a version', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    create();
    (page.querySelectorAll('tbody tr')[1] as HTMLElement).click();
    fixture.detectChanges();
    buttonWith('Đổi tên').click();
    fixture.detectChanges();
    const input = page.querySelector('.versions input') as HTMLInputElement;
    input.value = 'Bản mới';
    input.dispatchEvent(new Event('input'));
    input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
    expect(api.updateDraft).toHaveBeenCalledWith('v1', { name: 'Bản mới' });

    fixture.detectChanges();
    buttonWith('Xoá phiên bản').click();
    expect(api.deleteDraft).toHaveBeenCalledWith('v1');
  });

  it('deletes the employee split draft after a confirm, and not for a sent year', () => {
    spyOn(window, 'confirm').and.returnValue(true);
    create();
    (page.querySelectorAll('tbody tr')[1] as HTMLElement).click();
    fixture.detectChanges();
    buttonWith('Xoá nháp giao nhân viên 2027').click();
    fixture.detectChanges();
    expect(api.deleteYear).toHaveBeenCalledWith('d1', 2027);
    expect(page.querySelector('.message')?.textContent).toContain(
      'Đã xoá nháp giao nhân viên năm 2027',
    );

    (page.querySelectorAll('tbody tr')[2] as HTMLElement).click();
    fixture.detectChanges();
    expect(buttonWith('Xoá nháp giao nhân viên')).toBeUndefined();
  });

  it('opens a sent year on its tracking page', () => {
    create();
    (page.querySelectorAll('tbody tr')[2] as HTMLElement).click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'YEAR']);
    expect(page.querySelector('.drawer')).toBeNull();
  });

  it('asks to wait for the BM on an unpublished year', () => {
    create();
    (page.querySelector('tbody tr') as HTMLElement).click();
    fixture.detectChanges();
    expect(page.querySelector('.drawer')?.textContent).toContain('Chờ BM phát hành');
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
});
