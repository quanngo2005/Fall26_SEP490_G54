import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import {
  EmployeeTransfer,
  EmployeeTransferKpi,
  EmployeeTransferPerson,
} from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { EmployeeNumbers } from '../../../core/target-change.models';
import { I18nService } from '../../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeeTransferPageComponent } from './employee-transfer-page.component';
import { TransferHistoryComponent } from './transfer-history.component';
import { TransferPeopleComponent } from './transfer-people.component';
import { TransferToolsComponent } from './transfer-tools.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const person = (
  id: string,
  code: string,
  name: string,
  more: Partial<EmployeeTransferPerson> = {},
): EmployeeTransferPerson => ({
  id,
  code,
  name,
  active: true,
  holds: true,
  joinedMonth: null,
  reasons: ['REASSIGN'],
  ...more,
});

/** 8 a month in the year; `done` in each finished month and `now` in November. */
const numbers = (employeeId: string, done: number, now: number): EmployeeNumbers => ({
  employeeId,
  year: 96,
  quarters: [24, 24, 24, 24],
  months: Array.from({ length: 12 }, () => 8),
  actuals: Array.from({ length: 12 }, (_, i) => (i < 10 ? done : i === 10 ? now : null)),
  quarterActuals: [done * 3, done * 3, done * 3, done + now],
  yearActual: done * 10 + now,
  secondary: [0, 0, 0, 0],
});
const newcomer: EmployeeNumbers = {
  employeeId: 'n',
  year: null,
  quarters: [null, null, null, null],
  months: Array.from({ length: 12 }, () => null),
  actuals: Array.from({ length: 12 }, (_, i) => (i < 11 ? 0 : null)),
  quarterActuals: [0, 0, 0, 0],
  yearActual: 0,
  secondary: [0, 0, 0, 0],
};

const kpi = (more: Partial<EmployeeTransferKpi> = {}): EmployeeTransferKpi => ({
  kpiId: 'k1',
  code: 'KPI_NEW_CUST',
  name: 'Khách hàng mới',
  unit: 'KH',
  groupName: 'Kinh doanh',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  current: [8],
  achieved: [0],
  keeps: [8],
  transfer: [0],
  receivers: ['b', 'c', 'n', 'm'].map((employeeId) => ({
    employeeId,
    current: [employeeId === 'n' || employeeId === 'm' ? 0 : 8],
  })),
  secondary: null,
  secondaryMoves: null,
  secondaryReceivers: ['b', 'c', 'n', 'm'].map((employeeId) => ({ employeeId, current: [0] })),
  people: [numbers('a', 6, 5), numbers('b', 9, 9), numbers('c', 9, 8), newcomer],
  ...more,
});

const transfer = (more: Partial<EmployeeTransfer> = {}): EmployeeTransfer => ({
  departmentId: 'd1',
  year: 2026,
  fromMonth: 12,
  employees: [
    person('a', 'NV1', 'An'),
    person('b', 'NV2', 'Bình'),
    person('c', 'NV3', 'Chi'),
    person('n', 'NV4', 'Yến', { holds: false, joinedMonth: 11 }),
    person('m', 'NV5', 'Minh'),
  ],
  fromEmployeeId: 'a',
  reasonType: 'REASSIGN',
  openMonths: [{ index: 12, code: 'M12', state: 'UPCOMING' }],
  months: [{ index: 12, code: 'M12', state: 'UPCOMING' }],
  quarters: [{ index: 4, code: 'Q4' }],
  kpis: [
    kpi(),
    kpi({ kpiId: 'k2', code: 'KPI_CSAT', name: 'Hài lòng', unit: '%', aggregationType: 'AVG' }),
  ],
  ...more,
});

const leaving = (): EmployeeTransfer =>
  transfer({
    fromMonth: 11,
    reasonType: 'LEAVING',
    employees: transfer().employees.map((e) =>
      e.id === 'a' ? { ...e, active: false, reasons: ['LEAVING'] } : e,
    ),
    openMonths: [
      { index: 11, code: 'M11', state: 'CURRENT' },
      { index: 12, code: 'M12', state: 'UPCOMING' },
    ],
    months: [
      { index: 11, code: 'M11', state: 'CURRENT' },
      { index: 12, code: 'M12', state: 'UPCOMING' },
    ],
    kpis: [
      kpi({ current: [8, 8], achieved: [5, 0], keeps: [5, 0], transfer: [3, 8] }),
      kpi({
        kpiId: 'k3',
        code: 'KPI_FEE',
        current: [8, 8],
        achieved: [5, 0],
        keeps: [5, 0],
        transfer: [3, 8],
        receivers: [],
      }),
    ],
  });

/** HR moves An to another department from December. */
const moving = (): EmployeeTransfer =>
  transfer({
    reasonType: 'DEPARTMENT_CHANGE',
    employees: transfer().employees.map((e) =>
      e.id === 'a'
        ? {
            ...e,
            reasons: ['DEPARTMENT_CHANGE', 'REASSIGN'],
            movesTo: 'PGD Cổ Linh',
            movesOn: '2026-12-01',
          }
        : e,
    ),
    kpis: [kpi({ keeps: [0], transfer: [8] })],
  });

describe('EmployeeTransferPageComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<EmployeeTransferPageComponent>;
  let page: HTMLElement;

  const button = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;
  const field = (label: string): HTMLInputElement =>
    page.querySelector(`input[aria-label="${label}"]`) as HTMLInputElement;
  const press = (element: HTMLElement): void => {
    element.click();
    fixture.detectChanges();
  };
  const type = (label: string, value: string): void => {
    const input = field(label);
    input.value = value;
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  };
  const note = (value: string): void => {
    const input = page.querySelector('.note input') as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };
  const row = (code: string): string =>
    Array.from(page.querySelectorAll('tbody tr'))
      .find((r) => r.textContent?.includes(code))
      ?.textContent?.replace(/\s+/g, ' ') ?? '';

  function create(initial: EmployeeTransfer | Error, from: string | null = 'a'): void {
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'getTransfer',
      'saveTransfer',
      'transfers',
    ]);
    api.getTransfer.and.returnValue(
      initial instanceof Error ? throwError(() => initial) : of(initial),
    );
    const employees = jasmine.createSpyObj<EmployeeService>('EmployeeService', ['me']);
    employees.me.and.returnValue(
      of({ departmentId: 'd1', departmentName: 'PGD Hàng Đậu' } as EmployeeDetail),
    );
    TestBed.configureTestingModule({
      providers: [
        { provide: EmployeePlanService, useValue: api },
        { provide: EmployeeService, useValue: employees },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({ year: '2026' }),
              queryParamMap: convertToParamMap(from ? { from } : {}),
            },
          },
        },
      ],
    }).overrideComponent(EmployeeTransferPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeeTransferPageComponent);
    page = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
  }

  beforeEach(() => {
    jasmine.clock().install();
    jasmine.clock().mockDate(new Date(2026, 10, 20, 10));
  });
  afterEach(() => jasmine.clock().uninstall());

  it('moves what is typed for someone who stays, and shows everybody before and after', () => {
    create(transfer());
    expect(api.getTransfer).toHaveBeenCalledWith('d1', 2026, 'a', null, null);
    expect(page.textContent).toContain('PGD Hàng Đậu');
    expect(row('KPI_CSAT')).toBe('');
    expect(button('Nghỉ việc').disabled).toBeTrue();

    press(field('KPI_NEW_CUST'));
    type('An chuyển đi, Tháng 12', '-4');

    // by speed: 9 a month each, and someone new like the slowest; the manager only by hand
    expect(['Bình', 'Chi', 'Yến', 'Minh'].map((n) => field(`${n} nhận, Tháng 12`).value)).toEqual([
      '2',
      '1',
      '1',
      '0',
    ]);
    expect(row('NV1')).toContain('8 → 4');
    expect(row('NV1')).toContain('96 → 92');
    expect(row('NV4')).toContain('—');
    const cards = fixture.debugElement.query(
      (d) => d.componentInstance instanceof TransferPeopleComponent,
    );
    const people = cards.nativeElement as HTMLElement;
    expect(people.textContent).toContain('Chuyển đi');
    expect(people.textContent).toContain('vào tháng 11');
    expect(people.textContent).not.toContain('Minh');

    expect(button('Xác nhận chuyển').disabled).toBeTrue();
    note('Nhận thêm việc');
    spyOn(window, 'confirm').and.returnValue(true);
    api.saveTransfer.and.returnValue(of(transfer()));
    press(button('Xác nhận chuyển'));

    expect(api.saveTransfer).toHaveBeenCalledOnceWith({
      departmentId: 'd1',
      year: 2026,
      fromEmployeeId: 'a',
      fromMonth: 12,
      reasonType: 'REASSIGN',
      reason: 'Nhận thêm việc',
      secondaryMode: null,
      kpis: [
        {
          kpiId: 'k1',
          moves: [4],
          receivers: [
            { employeeId: 'b', values: [2] },
            { employeeId: 'c', values: [1] },
            { employeeId: 'n', values: [1] },
          ],
          secondary: null,
        },
      ],
    });
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026], {
      state: { notice: 'Đã chuyển chỉ tiêu của An.' },
    });
  });

  it('refuses more than there is, puts the old number back and waits until every number is given', () => {
    create(transfer());
    press(field('KPI_NEW_CUST'));
    type('An chuyển đi, Tháng 12', '9');
    expect(page.querySelector('.message')?.textContent).toContain('tối đa 8');
    expect(field('An chuyển đi, Tháng 12').value).toBe('0');
    type('An chuyển đi, Tháng 12', '4');
    type('Bình nhận, Tháng 12', 'abc');
    expect(page.querySelector('.message')?.textContent).toContain('Số không hợp lệ');
    expect(field('Bình nhận, Tháng 12').value).toBe('2');

    note('Nhận thêm việc');
    type('Bình nhận, Tháng 12', '0');
    expect(row('KPI_NEW_CUST')).toContain('thiếu 2');
    expect(button('Xác nhận chuyển').disabled).toBeTrue();
    expect(page.textContent).toContain('0/1 KPI đã chia xong, chỉ tiêu phòng giữ nguyên');
    press(button('Đã xong'));
    expect(row('KPI_NEW_CUST')).toBe('');
    press(button('Chưa xong'));
    expect(row('KPI_NEW_CUST')).not.toBe('');
    press(button('Tất cả'));
    type('Bình nhận, Tháng 12', '9');
    expect(row('KPI_NEW_CUST')).toContain('vượt 7');
    press(page.querySelector('.is-icon') as HTMLElement);

    press(page.querySelector('.is-icon') as HTMLElement);
    expect(field('Bình nhận, Tháng 12').value).toBe('2');
    press(button('Xoá số đã chia'));
    expect(field('Bình nhận, Tháng 12').value).toBe('0');
    press(button('Chia đều'));
    expect(field('Bình nhận, Tháng 12').value).toBe('2');
    expect(button('Xác nhận chuyển').disabled).toBeFalse();
  });

  it('hands over everything of someone who leaves, and says what nobody can take', () => {
    create(leaving());
    expect(button('Phân công lại công việc').disabled).toBeTrue();
    expect(field('KPI_NEW_CUST').disabled).toBeTrue();
    expect(field('KPI_NEW_CUST').checked).toBeTrue();
    expect(field('KPI_FEE').checked).toBeFalse();
    expect(row('KPI_FEE')).toContain('chưa có người nhận');
    expect(row('NV1')).toContain('8 → 5');
    expect(row('NV1')).toContain('−3');
    expect(field('An chuyển đi, Tháng 11')).toBeNull();
    // the forecast of whoever leaves stops at what is done: 65 of 85
    expect(row('NV1')).toContain('76,4%');
    expect(field('Yến nhận, Tháng 11')).not.toBeNull();
    expect(page.querySelector('app-transfer-people')?.textContent).toContain('Nghỉ việc');

    press(button('Quý 4'));
    expect(row('NV1')).toContain('24 → 13');
  });

  it('says who has gone and who only changes departments', () => {
    const data = moving();
    create({
      ...data,
      employees: data.employees.map((e) =>
        e.id === 'a' ? { ...e, reasons: ['DEPARTMENT_CHANGE'] } : e,
      ),
    });
    expect(page.textContent).toContain('An (chuyển phòng)');
    expect(page.textContent).not.toContain('đã nghỉ');
  });

  it('hands over the months from the day someone changes departments, and says where they go', () => {
    create(moving());
    expect(button('Chuyển phòng').disabled).toBeFalse();
    expect(button('Nghỉ việc').disabled).toBeTrue();
    const people = page.querySelector('app-transfer-people')!;
    expect(people.textContent).toContain('PGD Cổ Linh từ 01/12/2026');
    expect(people.querySelector('.tag app-action-icon')).not.toBeNull();
    const words = () => (page.querySelector('.note input') as HTMLInputElement).value;
    expect(words()).toBe('Chuyển sang PGD Cổ Linh từ 01/12/2026');
    expect(row('NV1')).toContain('8 → 0');
    expect(row('NV1')).toContain('−8');
    // 65 done, 2 more in the last 10 days of November: 67 of 88
    expect(row('NV1')).toContain('76,1%');

    // another reason: the note filled in goes, a typed one stays
    api.getTransfer.and.returnValue(of({ ...moving(), reasonType: 'REASSIGN' }));
    press(button('Phân công lại công việc'));
    expect(words()).toBe('');
    note('Bàn giao khách');
    api.getTransfer.and.returnValue(of(moving()));
    press(button('Chuyển phòng'));
    expect(words()).toBe('Bàn giao khách');
  });

  it('gives the secondary target away with the KPI, or drops it', () => {
    create(transfer({ kpis: [kpi({ secondary: [2], secondaryMoves: [2] })] }));
    press(field('KPI_NEW_CUST'));
    type('An chuyển đi, Tháng 12', '4');
    note('Nhận thêm việc');
    const secondary = (): HTMLElement => page.querySelectorAll<HTMLElement>('app-adjust-sheet')[1];
    expect(secondary().textContent).toContain('Chỉ tiêu phụ');
    expect(secondary().textContent?.replace(/\s+/g, ' ')).toContain('26 → 20');
    type('Bình nhận, Chỉ tiêu phụ', '0');
    expect(button('Xác nhận chuyển').disabled).toBeTrue();

    press(button('Bỏ'));
    expect(button('Xác nhận chuyển').disabled).toBeFalse();
    spyOn(window, 'confirm').and.returnValue(true);
    api.saveTransfer.and.returnValue(of(transfer()));
    press(button('Xác nhận chuyển'));
    const request = api.saveTransfer.calls.mostRecent().args[0];
    expect([request.secondaryMode, request.kpis[0].secondary]).toEqual(['DROP', null]);

    const tools = fixture.debugElement.query(
      (d) => d.componentInstance instanceof TransferToolsComponent,
    );
    press((tools.nativeElement as HTMLElement).querySelector('[aria-pressed]') as HTMLElement);
    expect(page.querySelectorAll('app-adjust-sheet').length).toBe(1);
  });

  it('moves a balance until the end of the year, and what it brings goes with it', () => {
    const level = (employeeId: string, value: number, now: number) => ({
      ...numbers(employeeId, 0, 0),
      year: value,
      quarters: [value, value, value, value],
      months: Array.from({ length: 12 }, () => value),
      actuals: Array.from({ length: 12 }, (_, i) => (i < 11 ? now : null)),
      quarterActuals: [now, now, now, now],
      yearActual: now,
    });
    const loans = kpi({
      aggregationType: 'BALANCE',
      current: [100, 100],
      achieved: [0, 0],
      keeps: [100, 100],
      transfer: [0, 0],
      receivers: ['b', 'c'].map((employeeId) => ({ employeeId, current: [100, 100] })),
      people: [level('a', 100, 80), level('b', 100, 90), level('c', 100, 100)],
    });
    create({
      ...leaving(),
      reasonType: 'REASSIGN',
      employees: transfer().employees,
      kpis: [loans],
    });
    press(field('KPI_NEW_CUST'));
    type('An chuyển đi, Tháng 11', '50');
    // December moves as much, and the last month is the year
    expect(field('An chuyển đi, Tháng 12').value).toBe('−50');
    type('Bình nhận, Tháng 11', '30');
    expect(field('Bình nhận, Tháng 12').value).toBe('30');
    expect(row('KPI_NEW_CUST')).toContain('vượt 6');
    type('Chi nhận, Tháng 11', '20');
    expect(row('NV1')).toContain('100 → 50');
    expect(row('NV2')).toContain('100 → 130');
    // An has 80 of 100: half of it leaves with 40 of the loans, 24 of them to Bình
    expect(row('NV1')).toContain('40');
    expect(row('NV2')).toContain('114');
    note('Bàn giao khách hàng vay');
    expect(button('Xác nhận chuyển').disabled).toBeFalse();
  });

  it('keeps the picks when the numbers changed since, and says why', () => {
    create(leaving());
    note('Nghỉ việc');
    spyOn(window, 'confirm').and.returnValue(true);
    api.saveTransfer.and.returnValue(
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { message: 'số đã đạt vừa thay đổi' } }),
      ),
    );
    press(button('Xác nhận chuyển'));

    expect(page.querySelector('.message')?.textContent).toContain('số đã đạt vừa thay đổi');
    expect(api.getTransfer).toHaveBeenCalledTimes(2);
    expect(api.getTransfer.calls.mostRecent().args).toEqual(['d1', 2026, 'a', 11, 'LEAVING']);
    expect(field('KPI_NEW_CUST').checked).toBeTrue();
    expect(navigate).not.toHaveBeenCalled();
  });

  it('shows one month at a time when many are left, and finds a KPI by a person', () => {
    const months = [10, 11, 12].map((index) => ({ index, code: `M${index}`, state: 'UPCOMING' }));
    create(
      transfer({
        fromMonth: 10,
        months,
        openMonths: months,
        kpis: [kpi({ current: [8, 8, 8], keeps: [8, 8, 8], transfer: [0, 0, 0] })],
      }),
    );
    expect(page.querySelector('thead')?.textContent).toContain('Tháng 10');
    expect(page.querySelector('thead')?.textContent).not.toContain('Tháng 11');

    const search = page.querySelector('input[type=search]') as HTMLInputElement;
    search.value = 'bình';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(row('KPI_NEW_CUST')).not.toBe('');
    search.value = 'zzz';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(page.textContent).toContain('Không có KPI nào khớp bộ lọc.');
  });

  it('says what is missing: nobody picked, no month left, nothing to give, or no answer', () => {
    create(transfer({ fromEmployeeId: null, kpis: [] }), null);
    expect(page.textContent).toContain('Chọn người chuyển đi');

    for (const [data, text] of [
      [
        transfer({ months: [], openMonths: [], reasonType: 'REASSIGN' }),
        'không còn tháng nào chưa bắt đầu',
      ],
      [
        transfer({ months: [], openMonths: [], reasonType: 'DEPARTMENT_CHANGE' }),
        'không còn tháng nào đang mở để chuyển chỉ tiêu',
      ],
      [transfer({ kpis: [kpi({ current: [0] })] }), 'không còn chỉ tiêu cộng dồn nào'],
    ] as const) {
      TestBed.resetTestingModule();
      create(data);
      expect(page.textContent).toContain(text);
    }

    TestBed.resetTestingModule();
    create(new Error('offline'));
    expect(page.querySelector('[role=alert]')).not.toBeNull();
    api.getTransfer.and.returnValue(of(transfer()));
    press(button('Thử lại'));
    expect(row('KPI_NEW_CUST')).not.toBe('');
  });

  it('lists the saved transfers of the year, in the language in use', () => {
    create(transfer());
    api.transfers.and.returnValue(
      of([
        {
          at: '2026-11-20T03:00:00Z',
          by: 'Minh',
          fromEmployeeId: 'a',
          reasonType: 'REASSIGN' as const,
          reason: 'Nhận thêm việc',
          cells: [
            {
              kpiCode: 'K',
              kpiName: 'Khách hàng mới',
              unit: 'KH',
              employeeId: 'a',
              employeeCode: 'NV1',
              employeeName: 'An',
              period: 'M12',
              from: 8,
              to: 4,
            },
            {
              kpiCode: 'K',
              kpiName: 'Khách hàng mới',
              unit: 'KH',
              employeeId: 'b',
              employeeCode: 'NV2',
              employeeName: 'Bình',
              period: 'M12',
              from: 8,
              to: 12,
            },
            {
              kpiCode: 'K',
              kpiName: 'Khách hàng mới',
              unit: 'KH',
              employeeId: 'a',
              employeeCode: 'NV1',
              employeeName: 'An',
              period: 'Q4*',
              from: 2,
              to: 0,
            },
          ],
        },
      ]),
    );
    press(button('Lịch sử chuyển'));
    const drawer = fixture.debugElement.query(
      (d) => d.componentInstance instanceof TransferHistoryComponent,
    ).nativeElement as HTMLElement;
    expect(api.transfers).toHaveBeenCalledOnceWith('d1', 2026);
    expect(drawer.querySelectorAll('li').length).toBe(2);
    expect(drawer.textContent).toContain('Khách hàng mới · Tháng 12');
    expect(drawer.textContent).toContain('Chỉ tiêu phụ, quý 4');
    expect(drawer.textContent).toContain('Người thực hiện: Minh');

    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(drawer.textContent).toContain('Work reassignment');
    expect(button('Confirm transfer')).toBeDefined();
    TestBed.inject(I18nService).setLanguage('vi');
    fixture.detectChanges();

    api.transfers.and.returnValue(throwError(() => new Error('x')));
    press(button('Lịch sử chuyển'));
    expect(page.textContent).toContain('Không tải được lịch sử chuyển.');
  });
});
