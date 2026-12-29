import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import {
  EmployeeRevision,
  EmployeeRevisionEmployee,
  EmployeeRevisionKpi,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AdjustKpi } from '../../../core/target-change.models';
import { TargetChangeService } from '../../../core/target-change.service';
import { adjustment, customers, documents, shownText } from '../../../core/target-change.testing';
import { TargetPlanService } from '../../../core/target-plan.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeeRevisionPageComponent } from './employee-revision-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const person = (
  employeeId: string,
  name: string,
  current: number[],
  suggested: number[],
  year = 96,
): EmployeeRevisionEmployee => ({
  employeeId,
  code: `NV-${employeeId}`,
  name,
  year,
  newYear: year,
  current,
  achieved: current.map(() => null),
  suggested,
  confirmed: null,
});
const quarter = (index: number, oldValue: number, newValue: number) => ({
  periodId: `q${index}`,
  code: `2026-Q${index}`,
  index,
  oldValue,
  newValue,
});

/** The department has 72 customers in quarter 4 and gets 84. */
const more = (overrides: Partial<EmployeeRevisionKpi> = {}): EmployeeRevisionKpi => ({
  kpiId: 'k1',
  code: 'KPI_NEW_CUST',
  name: 'Khách hàng mới',
  unit: 'KH',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  oldYear: 288,
  newYear: 300,
  quarters: [quarter(4, 72, 84)],
  employees: [
    person('a', 'An', [24], [28]),
    person('b', 'Bình', [24], [28]),
    person('c', 'Chi', [24], [28]),
  ],
  groupName: 'Kinh doanh',
  ...overrides,
});
/** 98% of documents becomes 99%; Bình was let off with 95%. */
const level = (): EmployeeRevisionKpi => ({
  kpiId: 'k2',
  code: 'KPI_DOC',
  name: 'Hồ sơ đúng quy trình',
  unit: '%',
  aggregationType: 'AVG',
  direction: 'HIGHER_BETTER',
  oldYear: 98,
  newYear: 98,
  quarters: [quarter(4, 98, 99)],
  employees: [person('a', 'An', [98], [99], 98), person('b', 'Bình', [95], [95], 98)],
  groupName: 'Tuân thủ',
});

const revision = (overrides: Partial<EmployeeRevision> = {}): EmployeeRevision => ({
  versionId: 'v3',
  number: 3,
  name: 'Tăng khách hàng quý 4',
  reasonType: 'MARKET',
  reason: 'Khu công nghiệp mới mở',
  document: null,
  status: 'WAITING',
  confirmedAt: null,
  departmentCount: 2,
  confirmedCount: 0,
  changes: [],
  kpis: [more()],
  ...overrides,
});

describe('EmployeeRevisionPageComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let changes: jasmine.SpyObj<TargetChangeService>;
  let plans: jasmine.SpyObj<TargetPlanService>;
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<EmployeeRevisionPageComponent>;
  let page: HTMLElement;

  beforeEach(() =>
    jasmine
      .clock()
      .install()
      .mockDate(new Date(2026, 10, 20)),
  );
  afterEach(() => jasmine.clock().uninstall());

  const find = (text: string, root: ParentNode = page): HTMLButtonElement =>
    [...root.querySelectorAll('button')].find((b) =>
      (b.getAttribute('aria-label') ?? b.textContent)?.includes(text),
    )!;
  const click = (text: string, root?: ParentNode): void => {
    find(text, root).click();
    fixture.detectChanges();
  };
  const confirm = () => page.querySelector<HTMLButtonElement>('.heading-row .button-primary')!;
  const boxes = () => [...page.querySelectorAll<HTMLInputElement>('td input.number')];
  const type = (i: number, value: string): void => {
    boxes()[i].value = value;
    boxes()[i].dispatchEvent(new Event('change'));
    fixture.detectChanges();
  };
  /** The texts of a row under each heading. */
  const row = (name: string): string[] =>
    [
      ...[...page.querySelectorAll('tbody tr')].find((r) => r.textContent?.includes(name))!
        .children,
    ].map(shownText);

  function create(
    initial: EmployeeRevision | null | Error,
    kpis: AdjustKpi[] = [customers(), documents()],
  ): void {
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'getRevision',
      'confirmRevision',
    ]);
    api.getRevision.and.returnValue(
      initial instanceof Error ? throwError(() => initial) : of(initial),
    );
    changes = jasmine.createSpyObj<TargetChangeService>('TargetChangeService', ['adjustment']);
    changes.adjustment.and.returnValue(of(adjustment({ kpis })));
    plans = jasmine.createSpyObj<TargetPlanService>('TargetPlanService', ['versionDocument']);
    const employees = jasmine.createSpyObj<EmployeeService>('EmployeeService', ['me']);
    employees.me.and.returnValue(
      of({ departmentId: 'd1', departmentName: 'PGD Hàng Đậu' } as EmployeeDetail),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: EmployeePlanService, useValue: api },
        { provide: EmployeeService, useValue: employees },
        { provide: TargetChangeService, useValue: changes },
        { provide: TargetPlanService, useValue: plans },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { paramMap: convertToParamMap({ year: '2026' }) } },
        },
      ],
    }).overrideComponent(EmployeeRevisionPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeeRevisionPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  it('shows why the version is made and gives the new number out by suggestion', () => {
    create(revision());
    expect(api.getRevision).toHaveBeenCalledWith('d1', 2026);
    expect(changes.adjustment).toHaveBeenCalledWith('d1', 2026);
    expect(shownText(page.querySelector('.breadcrumb'))).toContain(
      '2026 / Xác nhận phiên bản #3 PGD Hàng Đậu Chờ phòng xác nhận',
    );
    expect(shownText(page.querySelector('.about'))).toBe(
      'Tăng khách hàng quý 4 Thị trường thay đổi · Khu công nghiệp mới mở',
    );
    expect(shownText(page.querySelector('thead'))).toContain('Quý 4 đang chạy');
    // actual, in effect and new in the quarter, then the year: done, forecast, target
    const department = row('KPI_NEW_CUST');
    expect(department.slice(1, 6)).toEqual(['khách hàng', '47', '72', '84', '272']);
    expect(department[7]).toBe('288 → 300');
    expect(department.at(-1)).toBe('84');
    expect(page.querySelector('app-split-state [role=img]')).not.toBeNull();
    expect(row('An').slice(2, 6)).toEqual(['11', '24', '', '65']);
    expect(row('An')[7]).toBe('96 → 100');
    expect(boxes().map((b) => b.value)).toEqual(['28', '28', '28']);
    expect(boxes()[0].dataset['tone']).toBe('suggested');
    expect(confirm().disabled).toBeFalse();
  });

  it('says what is missing until the numbers add up, and helps to give them out', () => {
    create(revision());
    type(0, '40');
    expect(row('KPI_NEW_CUST').at(-1)).toBe('96 vượt 12');
    expect(confirm().disabled).toBeTrue();
    expect(confirm().title).toContain('chưa khớp');
    expect(page.textContent).toContain('0/1 KPI đã chia xong');

    // the typed number stays, the others share what is left
    click('Gợi ý chia', page.querySelector('tr.actions')!);
    expect(boxes().map((b) => b.value)).toEqual(['40', '22', '22']);
    expect(row('KPI_NEW_CUST').at(-1)).toBe('84');

    click('Xoá số đã chia');
    expect(boxes().map((b) => b.value)).toEqual(['', '', '']);
    expect(row('KPI_NEW_CUST').at(-1)).toBe('0 thiếu 84');
    // nobody has a new number yet: the year stays as it is
    expect(row('An')[7]).toBe('96');

    click('Chia đều');
    expect(boxes().map((b) => b.value)).toEqual(['28', '28', '28']);
    click('Hoàn tác');
    expect(boxes()[0].value).toBe('');

    type(0, 'abc');
    expect(page.textContent).toContain('Số không hợp lệ');
    expect(boxes()[0].value).toBe('');
    click('Gợi ý chia', page.querySelector('.toolbar')!);
    expect(confirm().disabled).toBeFalse();
  });

  it('keeps everyone at the level of the department, except who was let off before', () => {
    create(revision({ kpis: [level()] }));
    expect(row('KPI_DOC').slice(3, 5)).toEqual(['98', '99']);
    expect(row('KPI_DOC')[7]).toBe('98');
    expect(row('KPI_DOC').at(-1)).toBe('2/2 người');
    expect(find('Chia đều')).toBeUndefined();

    type(0, '97');
    expect(row('KPI_DOC').at(-1)).toBe('2/2 người dễ hơn phòng');
    expect(boxes()[0].dataset['tone']).toBe('out');
    expect(confirm().disabled).toBeTrue();
    type(0, '');
    expect(row('KPI_DOC').at(-1)).toBe('1/2 người thiếu 1');

    click('Gợi ý chia', page.querySelector('tr.actions')!);
    expect(boxes().map((b) => b.value)).toEqual(['99', '95']);
    expect(confirm().disabled).toBeFalse();
  });

  it('goes through the quarters of a version; a balance takes the year along with the last one', () => {
    const loans = more({
      kpiId: 'k3',
      code: 'KPI_LOAN_OUTSTANDING',
      name: 'Dư nợ cuối kỳ',
      aggregationType: 'BALANCE',
      oldYear: 500,
      newYear: 540,
      quarters: [quarter(3, 480, 500), quarter(4, 500, 540)],
      employees: [
        person('a', 'An', [280, 300], [290, 320], 300),
        person('b', 'Bình', [200, 200], [210, 220], 200),
      ],
    });
    const numbers = customers({ kpiId: 'k3', aggregationType: 'BALANCE', year: 500 });
    create(revision({ kpis: [loans, more()] }), [numbers, customers()]);
    const tabs = () => [...page.querySelectorAll('.segments[tools] button')].map(shownText);
    expect(tabs()).toEqual(['Quý 3', 'Quý 4']);
    expect(page.textContent).not.toContain('KPI_NEW_CUST');
    type(0, '280');
    expect(tabs()).toEqual(['Quý 3 1', 'Quý 4']);
    expect(row('An')[7]).toBe('300 → 320');

    click('Quý 4');
    expect(page.textContent).toContain('KPI_NEW_CUST');
    type(0, '310');
    expect(row('An')[7]).toBe('300 → 310');
    type(1, '230');
    expect(row('KPI_LOAN_OUTSTANDING').at(-1)).toBe('540');
    // the other quarter is still short
    expect(confirm().disabled).toBeTrue();
  });

  it('finds a KPI by an employee and by what is left to do', () => {
    create(revision({ kpis: [more(), level()] }));
    type(0, '20');
    const kpis = () => [...page.querySelectorAll('tr.kpi b')].map((b) => b.textContent);
    // under a title for each group of KPIs
    expect(page.querySelectorAll('tr.band').length).toBe(2);
    click('Chưa xong');
    expect(kpis()).toEqual(['KPI_NEW_CUST']);
    click('Đã xong');
    expect(kpis()).toEqual(['KPI_DOC']);
    click('Tất cả');
    const search = page.querySelector<HTMLInputElement>('input[type=search]')!;
    search.value = 'chi';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(kpis()).toEqual(['KPI_NEW_CUST']);
    search.value = 'không có';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(page.textContent).toContain('Không có KPI nào khớp bộ lọc.');
  });

  it('confirms, waits for the other departments and may confirm again until the version is in effect', () => {
    create(revision());
    type(0, '30');
    click('Gợi ý chia', page.querySelector('tr.actions')!);
    const [kpi] = revision().kpis;
    const employees = kpi.employees.map((e, i) => ({ ...e, confirmed: [[30, 27, 27][i]] }));
    api.confirmRevision.and.returnValue(
      of(revision({ status: 'CONFIRMED', confirmedCount: 1, kpis: [{ ...kpi, employees }] })),
    );
    confirm().click();
    fixture.detectChanges();
    expect(api.confirmRevision).toHaveBeenCalledWith('d1', 'v3', [
      { kpiId: 'k1', employeeId: 'a', values: [30] },
      { kpiId: 'k1', employeeId: 'b', values: [27] },
      { kpiId: 'k1', employeeId: 'c', values: [27] },
    ]);
    expect(page.textContent).toContain('Số mới có hiệu lực khi mọi phòng bị đổi đã xác nhận');
    expect(page.textContent).toContain('1/2 phòng đã xác nhận');
    expect(boxes()[0].dataset['tone']).toBe('typed');

    api.confirmRevision.and.returnValue(
      of(revision({ status: 'APPLIED', confirmedCount: 2, kpis: [], changes: [] })),
    );
    expect(confirm().textContent).toContain('Xác nhận lại');
    confirm().click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Phiên bản đã có hiệu lực');
    expect(boxes()).toEqual([]);
    expect(confirm()).toBeNull();
    expect(row('An')[4]).toBe('30');
  });

  it('shows the document behind the version and opens its file', () => {
    create(
      revision({
        document: {
          number: '1287/QĐ',
          date: '2026-11-18',
          fileName: 'QD-1287.pdf',
          fileSize: 253_952,
        },
      }),
    );
    expect(page.textContent).toContain('1287/QĐ');
    expect(page.textContent).toContain('18/11/2026');
    expect(page.textContent).toContain('248 KB');
    const open = spyOn(window, 'open');
    plans.versionDocument.and.returnValue(of(new Blob(['x'], { type: 'application/pdf' })));
    page.querySelector<HTMLButtonElement>('[title="Xem file"]')!.click();
    expect(plans.versionDocument).toHaveBeenCalledOnceWith('v3');
    expect(open).toHaveBeenCalled();

    plans.versionDocument.and.returnValue(throwError(() => new Error('down')));
    page.querySelector<HTMLButtonElement>('[title="Xem file"]')!.click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Không mở được file.');
  });

  it('shows the server error, and goes back to the list when nothing waits', () => {
    create(revision());
    api.confirmRevision.and.returnValue(
      throwError(
        () =>
          new HttpErrorResponse({ status: 400, error: { success: false, message: 'Sai tổng' } }),
      ),
    );
    confirm().click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Không lưu được: Sai tổng');

    TestBed.resetTestingModule();
    create(null);
    expect(page.textContent).toContain('Không có phiên bản nào đang chờ phòng xác nhận.');
    page.querySelector<HTMLButtonElement>('.crumb')!.click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation']);
  });

  it('retries, and shows in triệu a changed number that no employee has a part of', () => {
    create(new Error('down'));
    expect(page.textContent).toContain('Không tải được phiên bản.');
    const balance = {
      kpiId: 'k3',
      kpiCode: 'KPI_AVG_BAL',
      kpiName: 'Số dư bình quân',
      groupName: 'Kinh doanh',
      unit: 'VND',
      periodCode: '2026-Q4',
      oldValue: 25_000_000_000,
      newValue: 24_500_000_000,
    };
    api.getRevision.and.returnValue(of(revision({ kpis: [], changes: [balance] })));
    click('Thử lại');
    expect(changes.adjustment).not.toHaveBeenCalled();
    expect(page.textContent).toContain('Không có chỉ tiêu nhân viên nào phải chia lại');
    expect(row('KPI_AVG_BAL').slice(1, 5)).toEqual(['triệu đồng', '', '25.000', '24.500']);
    expect(confirm().disabled).toBeFalse();
  });

  it('marks a KPI the department gets with the version: nobody has a number of it yet', () => {
    const nobody = [person('a', 'An', [0], [3], 0), person('b', 'Bình', [0], [1], 0)];
    create(
      revision({
        kpis: [
          more({
            isNew: true,
            oldYear: 0,
            newYear: 4,
            quarters: [quarter(4, 0, 4)],
            employees: nobody,
          }),
        ],
      }),
    );
    expect(page.textContent).toContain('Chỉ tiêu chính của phòng thay đổi');
    expect(row('KPI_NEW_CUST')[0]).toContain('chỉ tiêu chính mới');
    expect(row('KPI_NEW_CUST').slice(3, 5)).toEqual(['—', '4']);
    expect(row('An')[3]).toBe('—');
    expect(confirm().disabled).toBeFalse();
  });
});
