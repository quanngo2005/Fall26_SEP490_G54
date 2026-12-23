import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, Router } from '@angular/router';
import { BehaviorSubject, of, throwError } from 'rxjs';
import { EmployeeDetail } from '../../../core/employee.models';
import { EmployeeService } from '../../../core/employee.service';
import { EmployeePeriod, EmployeePeriodKpi } from '../../../core/employee-plan.models';
import { EmployeePlanService } from '../../../core/employee-plan.service';
import { I18nService } from '../../../core/i18n/i18n.service';
import { HeaderComponent, SidebarComponent } from '../../../shared/layout';
import { EmployeePeriodChartComponent, PeriodChartModel } from './employee-period-chart.component';
import { EmployeePeriodPageComponent } from './employee-period-page.component';

@Component({ selector: 'app-header', template: '' })
class HeaderStub {}
@Component({ selector: 'app-sidebar', template: '' })
class SidebarStub {}

const acc: EmployeePeriodKpi = {
  kpiId: 'k1',
  code: 'KPI_ACC_OPEN',
  name: 'Mở tài khoản',
  unit: 'TK',
  aggregationType: 'SUM',
  direction: 'HIGHER_BETTER',
  groupName: 'Kinh doanh',
  editable: true,
  target: 12,
  actual: 3,
  expected: 3.5,
  departmentTarget: 12,
  children: [],
  series: [
    { label: '1-7', target: 2.7, actual: 2 },
    { label: '8-14', target: 2.7, actual: 1 },
    { label: '15-21', target: 2.7, actual: 0 },
    { label: '22-28', target: 2.7, actual: 0 },
    { label: '29-31', target: 1.2, actual: 0 },
  ],
  employees: [
    { employeeId: 'e1', target: 6, actual: 0, expected: 1.7, derived: false, series: [] },
    { employeeId: 'e2', target: 6, actual: 3, expected: 1.7, derived: false, series: [] },
  ],
};

const period = (overrides: Partial<EmployeePeriod> = {}): EmployeePeriod => ({
  departmentId: 'd1',
  departmentName: 'Điểm giao dịch Trụ sở',
  year: 2026,
  today: '2026-12-09',
  period: {
    code: 'M12',
    name: 'Tháng 12/2026',
    startDate: '2026-12-01',
    endDate: '2026-12-31',
    state: 'CURRENT',
  },
  children: [],
  editable: true,
  lockedReason: null,
  employees: [
    { id: 'e1', code: 'NV002', name: 'Trần Thị Bình', jobPositionName: 'RM', teamName: 'Team 1' },
    { id: 'e2', code: 'NV003', name: 'Lê Minh Châu', jobPositionName: 'RM', teamName: 'Team 1' },
  ],
  kpis: [acc],
  ...overrides,
});

describe('EmployeePeriodPageComponent', () => {
  let api: jasmine.SpyObj<EmployeePlanService>;
  let navigate: jasmine.Spy;
  let params: BehaviorSubject<ReturnType<typeof convertToParamMap>>;
  let fixture: ComponentFixture<EmployeePeriodPageComponent>;
  let page: HTMLElement;

  const button = (text: string): HTMLButtonElement =>
    Array.from(page.querySelectorAll('button')).find((b) =>
      b.textContent?.includes(text),
    ) as HTMLButtonElement;
  const type = (input: HTMLInputElement, value: string): void => {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  };

  function create(data: EmployeePeriod = period()): void {
    api.getPeriod.and.returnValue(of(data));
    TestBed.configureTestingModule({
      providers: [
        { provide: EmployeePlanService, useValue: api },
        {
          provide: EmployeeService,
          useValue: { me: () => of({ departmentId: 'd1' } as EmployeeDetail) },
        },
        { provide: ActivatedRoute, useValue: { paramMap: params } },
      ],
    }).overrideComponent(EmployeePeriodPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    navigate = spyOn(TestBed.inject(Router), 'navigate').and.resolveTo(true);
    fixture = TestBed.createComponent(EmployeePeriodPageComponent);
    fixture.detectChanges();
    page = fixture.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    api = jasmine.createSpyObj<EmployeePlanService>('EmployeePlanService', [
      'getPeriod',
      'savePeriod',
    ]);
    params = new BehaviorSubject(convertToParamMap({ year: '2026', period: 'm12' }));
  });

  it('loads the period and rates the KPI against the standard progress', () => {
    create();
    expect(api.getPeriod).toHaveBeenCalledWith('d1', 2026, 'M12');
    expect(page.querySelector('h1')?.textContent).toContain('Theo dõi chỉ tiêu tháng 12/2026');
    expect(page.querySelector('.strip')?.textContent).toContain('29% · ngày 9/31');
    expect(page.querySelector('.kpi .badge')?.textContent).toContain('Chậm tiến độ');
    expect(page.querySelector('.glossary')?.textContent).toContain(
      'Tiến độ chuẩn = ngày đã qua ÷ ngày của kỳ',
    );
    const rows = page.querySelectorAll('.people tbody tr');
    expect(rows[0].textContent).toContain('Trần Thị Bình');
    expect(rows[0].textContent).toContain('Nguy cơ không đạt');
    expect(page.querySelector('app-employee-period-chart')).not.toBeNull();
  });

  it('filters the KPIs by status and opens another period', () => {
    create();
    button('Hoàn thành').click();
    fixture.detectChanges();
    expect(page.querySelector('.kpi')).toBeNull();
    button('Quý 4').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'Q4']);

    params.next(convertToParamMap({ year: '2026', period: 'Q4' }));
    fixture.detectChanges();
    expect(page.querySelector('.kpi')).not.toBeNull();
  });

  it('reassigns: totals must match, a reason is required, then saves', () => {
    create();
    api.savePeriod.and.returnValue(of(period()));
    button('Điều chỉnh giao chỉ tiêu').click();
    fixture.detectChanges();
    const cells = page.querySelectorAll<HTMLInputElement>('input.cell');
    type(cells[0], '3');
    button('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(page.querySelector('.field-error')?.textContent).toContain(
      'tổng chỉ tiêu mới phải bằng 12',
    );

    type(cells[1], '9');
    button('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(page.querySelector('.field-error')?.textContent).toContain('Nhập lý do');

    type(page.querySelector<HTMLInputElement>('input.reason')!, 'Bình nghỉ phép');
    button('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(api.savePeriod).toHaveBeenCalledWith('d1', 2026, 'M12', 'Bình nghỉ phép', [
      { kpiId: 'k1', employeeId: 'e1', value: 3 },
      { kpiId: 'k1', employeeId: 'e2', value: 9 },
    ]);
    expect(page.querySelector('.message')?.textContent).toContain('Đã lưu điều chỉnh 2 ô');
  });

  it('marks a cell that is not a number and shows no total until it is right', () => {
    create();
    button('Điều chỉnh giao chỉ tiêu').click();
    fixture.detectChanges();
    const cells = page.querySelectorAll<HTMLInputElement>('input.cell');

    type(cells[0], 'abc');
    fixture.detectChanges();
    expect(cells[0].getAttribute('aria-invalid')).toBe('true');
    expect(cells[1].getAttribute('aria-invalid')).toBeNull();
    expect(page.querySelector('.people')?.textContent).toContain('— / 12');

    type(cells[0], '3');
    type(cells[1], '9');
    fixture.detectChanges();
    expect(cells[0].getAttribute('aria-invalid')).toBeNull();
    expect(page.querySelector('.people')?.textContent).toContain('12 / 12');
  });

  it('shows rounded money with its unit in words and keeps the full number to edit', () => {
    create(
      period({
        kpis: [
          {
            ...acc,
            unit: 'VND',
            target: 12_345_600_000,
            departmentTarget: 12_345_600_000,
            employees: [{ ...acc.employees[0], target: 12_345_600_000 }],
          },
        ],
      }),
    );
    expect(page.querySelector('.kpi')?.textContent).toContain('12.346');
    expect(page.querySelector('.kpi')?.textContent).toContain('triệu đồng');

    button('Điều chỉnh giao chỉ tiêu').click();
    fixture.detectChanges();
    expect(page.querySelector<HTMLInputElement>('input.cell')?.value).toBe('12.345,6');
  });

  it('shows the API error when saving fails', () => {
    create();
    api.savePeriod.and.returnValue(
      throwError(() => new HttpErrorResponse({ status: 409, error: { message: 'Kỳ đã khoá.' } })),
    );
    button('Điều chỉnh giao chỉ tiêu').click();
    fixture.detectChanges();
    const cells = page.querySelectorAll<HTMLInputElement>('input.cell');
    type(cells[0], '5');
    type(cells[1], '7');
    type(page.querySelector<HTMLInputElement>('input.reason')!, 'Lý do');
    button('Lưu điều chỉnh').click();
    fixture.detectChanges();
    expect(page.querySelector('.field-error')?.textContent).toContain('Kỳ đã khoá.');
    button('Huỷ').click();
    fixture.detectChanges();
    expect(page.querySelector('input.cell')).toBeNull();
  });

  it('shows an ended period as results only', () => {
    create(
      period({
        editable: false,
        period: {
          code: 'M10',
          name: 'Tháng 10/2026',
          startDate: '2026-10-01',
          endDate: '2026-10-31',
          state: 'ENDED',
        },
      }),
    );
    expect(page.querySelector('h1')?.textContent).toContain('Kết quả chỉ tiêu tháng 10/2026');
    expect(button('Điều chỉnh giao chỉ tiêu')).toBeUndefined();
    expect(page.querySelector('.kpi .badge')?.textContent).toContain('Không hoàn thành');
    button('Mở kỳ đang thực hiện').click();
    expect(navigate).toHaveBeenCalledWith(['/target-allocation', 2026, 'M12']);
  });

  it('shows the access error and switches to English', () => {
    api.getPeriod.and.returnValue(throwError(() => new HttpErrorResponse({ status: 403 })));
    TestBed.configureTestingModule({
      providers: [
        { provide: EmployeePlanService, useValue: api },
        {
          provide: EmployeeService,
          useValue: { me: () => of({ departmentId: 'd1' } as EmployeeDetail) },
        },
        { provide: ActivatedRoute, useValue: { paramMap: params } },
      ],
    }).overrideComponent(EmployeePeriodPageComponent, {
      remove: { imports: [HeaderComponent, SidebarComponent] },
      add: { imports: [HeaderStub, SidebarStub] },
    });
    TestBed.inject(I18nService).setLanguage('vi');
    fixture = TestBed.createComponent(EmployeePeriodPageComponent);
    fixture.detectChanges();
    expect((fixture.nativeElement as HTMLElement).textContent).toContain('không có quyền');
  });

  it('renders the period in English', () => {
    create();
    TestBed.inject(I18nService).setLanguage('en');
    fixture.detectChanges();
    expect(page.querySelector('h1')?.textContent).toContain('Target tracking month 12/2026');
  });
});

describe('EmployeePeriodChartComponent', () => {
  it('draws plan and actual bars with values and the today mark', () => {
    const fixture = TestBed.createComponent(EmployeePeriodChartComponent);
    const model: PeriodChartModel = {
      title: 'KPI · KH và TH',
      sub: 'Đơn vị: TK',
      hint: 'gợi ý',
      legend: { target: 'KH', actual: 'TH', future: 'Chưa tới' },
      aria: 'biểu đồ',
      today: 1.3,
      todayLabel: 'hôm nay 09/12',
      bars: [
        {
          label: 'A',
          target: 10,
          actual: 8,
          targetText: '10',
          actualText: '8',
          pctText: '80%',
          tone: 'err',
          current: false,
          future: false,
        },
        {
          label: 'B',
          target: 10,
          actual: null,
          targetText: '10',
          actualText: '',
          pctText: '—',
          tone: 'none',
          current: true,
          future: true,
        },
      ],
    };
    fixture.componentRef.setInput('model', model);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('rect.target').length).toBe(2);
    expect(el.querySelectorAll('rect.actual').length).toBe(1);
    expect(el.querySelector('.today-label')?.textContent).toContain('hôm nay 09/12');
    expect(el.textContent).toContain('80%');
  });
});
