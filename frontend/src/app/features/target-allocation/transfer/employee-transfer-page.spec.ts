import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { of, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeeTransfer } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeeTransferPageComponent } from './employee-transfer-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const people = [
  { id: 'a', code: 'NV1', name: 'An', active: true },
  { id: 'b', code: 'NV2', name: 'Bình', active: true },
  { id: 'c', code: 'NV3', name: 'Chi', active: true },
];

const transfer = (overrides: Partial<EmployeeTransfer> = {}): EmployeeTransfer => ({
  departmentId: 'd1',
  year: 2026,
  fromMonth: 12,
  employees: people,
  fromEmployeeId: 'a',
  openMonths: [{ index: 12, code: 'M12', state: 'CURRENT' }],
  months: [{ index: 12, code: 'M12', state: 'CURRENT' }],
  quarters: [{ index: 4, code: 'Q4' }],
  kpis: [
    {
      kpiId: 'k1',
      code: 'KPI_ACC',
      name: 'Mở tài khoản',
      unit: 'TK',
      additive: true,
      current: [25],
      achieved: [12],
      keeps: [12],
      transfer: [13],
      receivers: [
        { employeeId: 'b', current: [20] },
        { employeeId: 'c', current: [15] },
      ],
      secondary: [4],
      secondaryReceivers: [
        { employeeId: 'b', current: [0] },
        { employeeId: 'c', current: [0] },
      ],
    },
    {
      kpiId: 'k2',
      code: 'KPI_CSAT',
      name: 'Hài lòng',
      unit: 'điểm',
      additive: false,
      current: [4.5],
      achieved: [4.4],
      keeps: [4.5],
      transfer: [0],
      receivers: [],
      secondary: null,
      secondaryReceivers: [],
    },
  ],
  ...overrides,
});

describe('EmployeeTransferPageComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let navigate: jasmine.Spy;
  let fixture: ComponentFixture<EmployeeTransferPageComponent>;
  let page: HTMLElement;

  const buttonWith = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;
  const checkWith = (text: string): HTMLInputElement =>
    Array.from(page.querySelectorAll('label.check'))
      .find((l) => l.textContent?.includes(text))!
      .querySelector('input') as HTMLInputElement;
  const click = (input: HTMLInputElement): void => {
    input.click();
    fixture.detectChanges();
  };

  function create(initial: EmployeeTransfer | Error, from: string | null = 'a'): void {
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'getTransfer',
      'saveTransfer',
    ]);
    api.getTransfer.and.returnValue(
      initial instanceof Error ? throwError(() => initial) : of(initial),
    );
    const employees = jasmine.createSpyObj<EmployeeService>('EmployeeService', ['me']);
    employees.me.and.returnValue(of({ departmentId: 'd1' } as EmployeeDetail));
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
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  it('loads the picked employee, splits by share and saves with a reason', () => {
    create(transfer());
    expect(api.getTransfer).toHaveBeenCalledWith('d1', 2026, 'a', null);
    expect(checkWith('KPI_ACC').checked).toBeTrue();
    expect(page.textContent).toContain('Không chuyển (KPI trung bình / tỷ lệ): KPI_CSAT');

    click(checkWith('NV2 · Bình'));
    click(checkWith('NV3 · Chi'));
    const inputs = page.querySelectorAll<HTMLInputElement>('td input');
    expect(Array.from(inputs).map((i) => i.value)).toEqual(['7', '6', '2', '2']);
    expect(page.textContent).toContain('đã đạt 12');
    expect(buttonWith('Xác nhận chuyển').disabled).toBeTrue();
    expect(page.textContent).toContain('Cần nhập lý do');

    inputs[0].value = '10';
    inputs[0].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(page.textContent).toContain('1 dòng chưa khớp');
    buttonWith('Chia đều').click();
    fixture.detectChanges();

    const reason = page.querySelector('textarea') as HTMLTextAreaElement;
    reason.value = 'Nghỉ việc';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    spyOn(window, 'confirm').and.returnValue(true);
    api.saveTransfer.and.returnValue(of(transfer()));
    buttonWith('Xác nhận chuyển').click();

    expect(api.saveTransfer).toHaveBeenCalledWith({
      departmentId: 'd1',
      year: 2026,
      fromEmployeeId: 'a',
      fromMonth: 12,
      reason: 'Nghỉ việc',
      secondaryMode: 'MOVE',
      kpis: [
        {
          kpiId: 'k1',
          moves: [13],
          receivers: [
            { employeeId: 'b', values: [7] },
            { employeeId: 'c', values: [6] },
          ],
          secondary: [
            { employeeId: 'b', values: [2] },
            { employeeId: 'c', values: [2] },
          ],
        },
      ],
    });
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026], {
      state: { notice: 'Đã chuyển chỉ tiêu của NV1 · An.' },
    });
  });

  it('keeps typed numbers of other KPIs, rounds decimals and splits money by the money step', () => {
    const money = {
      ...transfer().kpis[0],
      kpiId: 'k3',
      code: 'KPI_CASA',
      unit: 'VND',
      transfer: [30_000_000],
      secondary: null,
    };
    const decimals = {
      ...transfer().kpis[0],
      kpiId: 'k4',
      code: 'KPI_DEC',
      transfer: [2.5],
      secondary: null,
    };
    create(transfer({ kpis: [money, decimals] }));
    click(checkWith('KPI_DEC'));
    click(checkWith('NV2 · Bình'));
    click(checkWith('NV3 · Chi'));
    const inputs = () => Array.from(page.querySelectorAll<HTMLInputElement>('td input'));
    // money: whole 10 triệu steps (20 : 15 share), shown in triệu
    expect(inputs().map((i) => i.value)).toEqual(['20', '10']);

    inputs()[0].value = '15';
    inputs()[0].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    click(checkWith('KPI_DEC'));
    expect(inputs()[0].value).toBe('15');
    // decimals: exact to 4 places in what is sent, adding up to 2.5
    const reason = page.querySelector('textarea') as HTMLTextAreaElement;
    reason.value = 'Nghỉ việc';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    spyOn(window, 'confirm').and.returnValue(true);
    api.saveTransfer.and.returnValue(of(transfer()));
    inputs()[0].value = '20';
    inputs()[0].dispatchEvent(new Event('change'));
    fixture.detectChanges();
    buttonWith('Xác nhận chuyển').click();
    const sent = api.saveTransfer.calls.mostRecent().args[0].kpis.find((k) => k.kpiId === 'k4')!;
    expect(sent.receivers.map((r) => r.values[0])).toEqual([1.4286, 1.0714]);
  });

  it('puts the old number back for a text, and forgets the error once a number is typed', () => {
    create(transfer());
    click(checkWith('NV2 · Bình'));
    const input = page.querySelector<HTMLInputElement>('td input')!;
    const before = input.value;
    const typeIn = (text: string) => {
      input.value = text;
      input.dispatchEvent(new Event('change'));
      fixture.detectChanges();
    };

    typeIn('abc');
    expect(input.value).toBe(before);
    expect(page.querySelector('.message')?.textContent).toContain('Số không hợp lệ.');
    typeIn('1');
    expect(page.querySelector('.message')).toBeNull();
  });

  it('shows rounded money and keeps the full number to edit', () => {
    const money = { ...transfer().kpis[0], unit: 'VND', secondary: null };
    create(
      transfer({
        kpis: [{ ...money, current: [40_600_000], transfer: [30_600_000], achieved: [10_000_000] }],
      }),
    );
    click(checkWith('NV2 · Bình'));
    expect(page.textContent).toContain('Đơn vị: triệu đồng');
    expect(page.textContent).toContain('41');
    expect(page.textContent).not.toContain('40,6');
    expect(page.querySelector<HTMLInputElement>('td input')?.value).toBe('30,6');
  });

  it('marks a leaver who has left, and reloads keeping the picks when the numbers changed', () => {
    create(transfer({ employees: [{ ...people[0], active: false }, people[1], people[2]] }));
    expect(page.querySelector('select')?.textContent).toContain('NV1 · An (đã nghỉ)');
    click(checkWith('NV2 · Bình'));
    const reason = page.querySelector('textarea') as HTMLTextAreaElement;
    reason.value = 'Nghỉ việc';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    spyOn(window, 'confirm').and.returnValue(true);
    api.saveTransfer.and.returnValue(
      throwError(
        () => new HttpErrorResponse({ status: 409, error: { message: 'Số đã đạt vừa thay đổi' } }),
      ),
    );
    const fresh = transfer();
    api.getTransfer.and.returnValue(of({ ...fresh, kpis: [{ ...fresh.kpis[0], transfer: [12] }] }));
    buttonWith('Xác nhận chuyển').click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Số đã đạt vừa thay đổi');
    expect(api.getTransfer).toHaveBeenCalledWith('d1', 2026, 'a', 12);
    expect(checkWith('NV2 · Bình').checked).toBeTrue();
    expect(page.querySelector<HTMLInputElement>('td input')?.value).toBe('12');
  });

  it('drops the secondary, reloads on a new employee and shows server errors', () => {
    create(transfer());
    click(checkWith('NV2 · Bình'));
    click(checkWith('Xoá'));
    expect(page.textContent).not.toContain('Chỉ tiêu phụ (theo quý)');
    const reason = page.querySelector('textarea') as HTMLTextAreaElement;
    reason.value = 'Đổi vị trí';
    reason.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    spyOn(window, 'confirm').and.returnValue(true);
    api.saveTransfer.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409, error: { message: 'Tháng đã khoá' } })),
    );
    buttonWith('Xác nhận chuyển').click();
    fixture.detectChanges();
    expect(api.saveTransfer.calls.mostRecent().args[0].secondaryMode).toBe('DROP');
    expect(api.saveTransfer.calls.mostRecent().args[0].kpis[0].secondary).toBeNull();
    expect(page.textContent).toContain('Không lưu được: Tháng đã khoá');

    api.getTransfer.and.returnValue(of(transfer({ fromEmployeeId: 'b', kpis: [] })));
    const select = page.querySelector('select') as HTMLSelectElement;
    select.value = 'b';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    expect(api.getTransfer).toHaveBeenCalledWith('d1', 2026, 'b', 12);
    expect(page.textContent).toContain('không còn chỉ tiêu cộng dồn');

    buttonWith('Quay lại').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026]);
  });

  it('offers a retry when loading fails and starts without an employee', () => {
    create(new Error('down'), null);
    expect(page.textContent).toContain('Không tải được dữ liệu chuyển chỉ tiêu.');
    api.getTransfer.and.returnValue(of(transfer({ fromEmployeeId: null, kpis: [] })));
    buttonWith('Thử lại').click();
    fixture.detectChanges();
    expect(api.getTransfer).toHaveBeenCalledWith('d1', 2026, null, null);
    expect(page.querySelector('fieldset')).toBeNull();
  });
});
